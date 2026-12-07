using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Sonstellation.Application.Ops;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Ops;
using Sonstellation.Infrastructure.Ingest.Jobs;
using Sonstellation.Infrastructure.Ops;
using Xunit.Abstractions;

namespace Sonstellation.Integration.Tests;

/// <summary>
/// Slice 4.4 (D-54, rule maintenance-v1) on a throwaway PostgreSQL 19: bloat is created on purpose (insert, delete most rows), the
/// statistics-based estimate sees it, the maintenance job rebuilds the index and the estimate falls; a leftover of a failed concurrent rebuild
/// is dropped; a full disk skips the rebuild; nothing outside the catalogue is touched. Measures what the estimate costs next to pgstatindex.
/// </summary>
[Trait("Category", "Docker")]
public sealed class DatabaseMaintenanceTests(CatalogDatabase db, ITestOutputHelper output) : IClassFixture<CatalogDatabase>, IAsyncLifetime
{
    /// <summary>The test indexes hold a few MiB; the default 64 MiB minimum would take minutes of inserts to reach.</summary>
    private static readonly ReindexThreshold Small = new(30, 512 * 1024);

    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "sonstellation-maintenance-tests", Guid.NewGuid().ToString("N"));

    private IJobQueue Queue => db.Services.GetRequiredService<IJobQueue>();

    private NpgsqlDataSource Data => db.Services.GetRequiredService<NpgsqlDataSource>();

    public async Task InitializeAsync()
    {
        await using (var scope = db.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<OpsDbContext>().Database.MigrateAsync();
            await scope.ServiceProvider.GetRequiredService<Sonstellation.Infrastructure.Admin.AdminDbContext>().Database.MigrateAsync();
        }

        Directory.CreateDirectory(_dataRoot);
        await ExecuteAsync("""
            DELETE FROM ops.job;
            DROP TABLE IF EXISTS catalog.bloat_probe;
            DROP SCHEMA IF EXISTS scratch_other CASCADE;
            CREATE TABLE catalog.bloat_probe (id bigint PRIMARY KEY, label text NOT NULL);
            INSERT INTO catalog.bloat_probe SELECT g, 'label-' || g FROM generate_series(1, 200000) g;
            CREATE INDEX bloat_probe_label ON catalog.bloat_probe (label);
            """);
    }

    public async Task DisposeAsync()
    {
        await ExecuteAsync("DROP TABLE IF EXISTS catalog.bloat_probe; DROP SCHEMA IF EXISTS scratch_other CASCADE;");
        if (Directory.Exists(_dataRoot)) Directory.Delete(_dataRoot, recursive: true);
    }

    [Fact]
    public async Task Deleting_most_rows_raises_the_estimate_above_the_threshold_and_maintenance_brings_it_down()
    {
        var maintenance = Maintenance();
        await ExecuteAsync("VACUUM (ANALYZE) catalog.bloat_probe");
        var fresh = Estimate(await maintenance.EstimateBloatAsync(CancellationToken.None), "bloat_probe_pkey");
        Assert.False(MaintenanceRules.NeedsReindex(fresh.Bytes, fresh.BloatBytes, Small), $"fresh index: {fresh}");

        await CreateBloatAsync();
        var bloated = Estimate(await maintenance.EstimateBloatAsync(CancellationToken.None), "bloat_probe_pkey");
        Assert.True(bloated.BloatBytes * 100 >= bloated.Bytes * 70, $"after deleting 90 % of the rows: {bloated}");
        Assert.True(MaintenanceRules.NeedsReindex(bloated.Bytes, bloated.BloatBytes, Small));

        var job = await RunMaintenanceAsync(maintenance);

        Assert.Equal(JobState.Succeeded, job.State);
        var report = MaintenanceReport.FromJson(job.Result)!;
        Assert.Equal("maintenance-v1", report.Rule);
        Assert.True(report.TablesVacuumed > 1);
        var rebuilt = Assert.Single(report.Rebuilt, r => r.Index == "catalog.bloat_probe_pkey");
        Assert.True(rebuilt.BytesAfter * 4 < rebuilt.BytesBefore, $"{rebuilt}");
        // Parity: the estimate predicted the rebuilt size (what it called waste is what the rebuild gave back) within a quarter.
        var predicted = rebuilt.BytesBefore - rebuilt.EstimatedBloatBytes;
        Assert.InRange(rebuilt.BytesAfter, predicted * 3 / 4, predicted * 5 / 4);
        Assert.Contains(report.Rebuilt, r => r.Index == "catalog.bloat_probe_label");
        Assert.True(report.DurationMilliseconds >= 0);
        Assert.NotNull(report.DatabaseBytesAfter);

        var after = Estimate(await maintenance.EstimateBloatAsync(CancellationToken.None), "bloat_probe_pkey");
        Assert.False(MaintenanceRules.NeedsReindex(after.Bytes, after.BloatBytes, Small), $"after the rebuild: {after}");
        Assert.Equal(["leftovers", "vacuum"], job.CompletedSteps);
        Assert.Contains(await Queue.GetLogAsync(job.Id, 50, CancellationToken.None),
            l => l.Message.StartsWith("catalog.bloat_probe_pkey rebuilt:", StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_index_without_statistics_or_never_vacuumed_gets_no_estimate()
    {
        await ExecuteAsync("CREATE TABLE catalog.bloat_unanalysed (id bigint PRIMARY KEY); INSERT INTO catalog.bloat_unanalysed SELECT generate_series(1, 1000);");
        try
        {
            Assert.DoesNotContain(await Maintenance().EstimateBloatAsync(CancellationToken.None), e => e.Name == "bloat_unanalysed_pkey");
        }
        finally
        {
            await ExecuteAsync("DROP TABLE catalog.bloat_unanalysed");
        }
    }

    [Fact]
    public async Task A_leftover_of_a_failed_concurrent_rebuild_is_dropped_and_a_valid_index_of_that_name_kept()
    {
        await ExecuteAsync("INSERT INTO catalog.bloat_probe VALUES (900001, 'label-1')");
        // A failed CREATE/REINDEX … CONCURRENTLY leaves an invalid index behind: here a unique index on duplicate values.
        await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync("CREATE UNIQUE INDEX CONCURRENTLY bloat_probe_label_ccnew ON catalog.bloat_probe (label)"));
        await ExecuteAsync("CREATE INDEX bloat_probe_id_ccold1 ON catalog.bloat_probe (id)");
        Assert.False(await ScalarAsync<bool>("SELECT indisvalid FROM pg_index WHERE indexrelid = 'catalog.bloat_probe_label_ccnew'::regclass"));

        var job = await RunMaintenanceAsync(Maintenance());

        Assert.Equal(JobState.Succeeded, job.State);
        Assert.Equal(["catalog.bloat_probe_label_ccnew"], MaintenanceReport.FromJson(job.Result)!.DroppedLeftovers);
        Assert.Equal(0L, await ScalarAsync<long>("SELECT count(*) FROM pg_class WHERE relname = 'bloat_probe_label_ccnew'"));
        Assert.Equal(1L, await ScalarAsync<long>("SELECT count(*) FROM pg_class WHERE relname = 'bloat_probe_id_ccold1'"));
    }

    [Fact]
    public async Task A_rebuild_that_does_not_fit_on_the_database_disk_is_skipped_and_named()
    {
        await CreateBloatAsync();
        var before = await ScalarAsync<long>("SELECT pg_relation_size('catalog.bloat_probe_pkey')");

        var job = await RunMaintenanceAsync(Maintenance(new FakeDisk(1024)));

        Assert.Equal(JobState.Succeeded, job.State);
        var report = MaintenanceReport.FromJson(job.Result)!;
        Assert.Empty(report.Rebuilt);
        Assert.Contains(report.Skipped, s => s.Index == "catalog.bloat_probe_pkey" && s.Reason == JobErrorCodes.DiskSpace);
        Assert.Equal(before, await ScalarAsync<long>("SELECT pg_relation_size('catalog.bloat_probe_pkey')"));
        Assert.Contains(await Queue.GetLogAsync(job.Id, 50, CancellationToken.None),
            l => l.Level == JobLogLevel.Warning && l.Message.StartsWith("catalog.bloat_probe_pkey not rebuilt:", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Nothing_outside_the_catalogue_is_vacuumed_or_rebuilt()
    {
        await ExecuteAsync("""
            CREATE SCHEMA scratch_other;
            CREATE TABLE scratch_other.t (id bigint PRIMARY KEY);
            INSERT INTO scratch_other.t SELECT generate_series(1, 200000);
            DELETE FROM scratch_other.t WHERE id % 10 <> 0;
            """);
        var before = await ScalarAsync<long>("SELECT pg_relation_size('scratch_other.t_pkey')");

        var job = await RunMaintenanceAsync(Maintenance());

        var report = MaintenanceReport.FromJson(job.Result)!;
        Assert.DoesNotContain(report.Rebuilt, r => r.Index.StartsWith("scratch_other.", StringComparison.Ordinal));
        Assert.Equal(before, await ScalarAsync<long>("SELECT pg_relation_size('scratch_other.t_pkey')"));
        Assert.Null(await ScalarAsync<object>("SELECT last_vacuum FROM pg_stat_user_tables WHERE schemaname = 'scratch_other' AND relname = 't'") as DateTime?);
    }

    [Fact]
    public async Task The_estimate_reads_the_statistics_only_and_is_measured_next_to_pgstatindex()
    {
        await CreateBloatAsync();
        var maintenance = Maintenance();
        await maintenance.EstimateBloatAsync(CancellationToken.None);
        var clock = Stopwatch.StartNew();
        var estimates = await maintenance.EstimateBloatAsync(CancellationToken.None);
        var estimateMs = clock.Elapsed.TotalMilliseconds;

        await ExecuteAsync("CREATE EXTENSION IF NOT EXISTS pgstattuple");
        clock.Restart();
        foreach (var e in estimates) await ScalarAsync<object>($"SELECT avg_leaf_density FROM pgstatindex('{e.Qualified}')");
        var exactMs = clock.Elapsed.TotalMilliseconds;
        var pages = await ScalarAsync<long>(
            "SELECT sum(relpages)::bigint FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace WHERE n.nspname = 'catalog' AND c.relkind = 'i'");
        output.WriteLine($"Estimate of {estimates.Count} catalogue indexes: {estimateMs:0.0} ms; pgstatindex over the same ({pages} pages): {exactMs:0.0} ms.");
        Assert.NotEmpty(estimates);
    }

    private PostgresDatabaseMaintenance Maintenance(IDiskSpace? disk = null) =>
        new(Data, new WorkerOptions { DataRoot = _dataRoot }, disk ?? new FakeDisk(long.MaxValue / 4), Small);

    private async Task<JobRecord> RunMaintenanceAsync(PostgresDatabaseMaintenance maintenance)
    {
        await ExecuteAsync("DELETE FROM ops.job");
        var chain = await Queue.EnqueueChainAsync([new NewJob(JobChain.Alone(JobKind.Maintenance)[0], "{}")], "test", CancellationToken.None);
        var processor = new JobProcessor(Queue, [new MaintenanceJobRunner(maintenance)], JobProcessorOptions.Default, TimeProvider.System,
            NullLogger<JobProcessor>.Instance);
        Assert.True(await processor.RunNextAsync("w", CancellationToken.None));
        return (await Queue.GetChainAsync(chain!.Value, CancellationToken.None)).Single();
    }

    private async Task CreateBloatAsync()
    {
        await ExecuteAsync("DELETE FROM catalog.bloat_probe WHERE id % 10 <> 0");
        await ExecuteAsync("VACUUM (ANALYZE) catalog.bloat_probe");
    }

    private static BloatEstimate Estimate(IReadOnlyList<BloatEstimate> estimates, string name) => estimates.Single(e => e.Name == name);

    private async Task ExecuteAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    private async Task<T> ScalarAsync<T>(string sql)
    {
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        var value = await command.ExecuteScalarAsync();
        return value is DBNull ? default! : (T)value!;
    }

    private sealed class FakeDisk(long free) : IDiskSpace
    {
        public long FreeBytes(string path) => free;

        public string? FileSystemId(string path) => "one-disk";
    }
}
