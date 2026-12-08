using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using Sonstellation.Application.Ops;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Admin;
using Sonstellation.Domain.Ops;
using Sonstellation.Infrastructure.Ingest.Jobs;
using Sonstellation.Infrastructure.Ops;

namespace Sonstellation.Integration.Tests;

/// <summary>
/// Slice 4.3 (D-53) on a throwaway PostgreSQL 19 with a local HTTP stub for the sources: the daily schedule (rule update-check-schedule-v1) in
/// the queue's own transaction, the audited enqueue, the update-check job (newest releases and sizes, a failed check keeps the last good
/// answer), the status store and the newest finished jobs.
/// </summary>
[Trait("Category", "Docker")]
#pragma warning disable CA1001 // The stub is disposed in IAsyncLifetime.DisposeAsync.
public sealed class UpdateCheckTests(CatalogDatabase db) : IClassFixture<CatalogDatabase>, IAsyncLifetime
{
    private const string MbVersion = "20261209-001502";
    private static readonly byte[] Core = [1, 2, 3, 4, 5];
    private static readonly byte[] Derived = [6, 7, 8];
    private static readonly byte[] Releases = [9, 9, 9, 9];

    private readonly SourceStub _stub = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 9, 6, 0, 0, TimeSpan.Zero));

    private IJobQueue Queue => db.Services.GetRequiredService<IJobQueue>();

    private IJobHistory History => db.Services.GetRequiredService<IJobHistory>();

    private IOpsStatusStore Status => db.Services.GetRequiredService<IOpsStatusStore>();

    public async Task InitializeAsync()
    {
        await _stub.StartAsync();
        await using (var scope = db.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<OpsDbContext>().Database.MigrateAsync();
            await scope.ServiceProvider.GetRequiredService<Sonstellation.Infrastructure.Admin.AdminDbContext>().Database.MigrateAsync();
        }

        await ExecuteAsync("""
            DELETE FROM ops.job; DELETE FROM ops.source_status; DELETE FROM ops.disk_probe;
            UPDATE ops.schedule SET next_run_at = 'epoch', last_run_at = NULL;
            """);
    }

    public async Task DisposeAsync()
    {
        try
        {
            await _stub.DisposeAsync();
        }
        catch (ObjectDisposedException)
        {
            // One test stops the stub itself.
        }
    }

    [Fact]
    public async Task The_daily_check_waits_for_setup_then_runs_once_a_day_and_steps_aside_for_a_running_chain()
    {
        await ExecuteAsync("UPDATE ops.installation SET phase = 'in_progress', updated_at = now() WHERE phase = 'not_started'");
        if (await ScalarAsync<string>("SELECT phase FROM ops.installation") != "completed")
        {
            Assert.Equal(ScheduledEnqueue.SetupIncomplete, await EnqueueDueAsync());
            Assert.Equal(0L, await ScalarAsync<long>("SELECT count(*) FROM ops.job"));
            await ExecuteAsync("UPDATE ops.installation SET phase = 'completed', completed_at = now(), updated_at = now()");
        }

        Assert.Equal(ScheduledEnqueue.Enqueued, await EnqueueDueAsync());
        var job = Assert.Single(await Queue.ListRecentAsync(5, CancellationToken.None));
        Assert.Equal((JobKind.UpdateCheck, (DataSource?)null, JobState.Queued, WorkerSchedule.ScheduledBy), (job.Kind, job.Source, job.State, job.RequestedBy));
        var schedule = (await History.GetScheduleAsync(UpdateSchedule.Name, CancellationToken.None))!;
        Assert.NotNull(schedule.LastRunAt);
        Assert.InRange(schedule.NextRunAt - schedule.LastRunAt!.Value, TimeSpan.FromHours(24), TimeSpan.FromHours(24.01));

        // Not due again for a day.
        Assert.Equal(ScheduledEnqueue.NotDue, await EnqueueDueAsync());

        // Due while that job is still queued: the schedule moves 15 minutes on and nothing is added.
        await ExecuteAsync("UPDATE ops.schedule SET next_run_at = now() - interval '1 second'");
        Assert.Equal(ScheduledEnqueue.Busy, await EnqueueDueAsync());
        Assert.Single(await Queue.ListRecentAsync(5, CancellationToken.None));
        var retry = (await History.GetScheduleAsync(UpdateSchedule.Name, CancellationToken.None))!;
        Assert.Equal(schedule.LastRunAt, retry.LastRunAt);
        Assert.InRange(retry.NextRunAt - await ScalarAsync<DateTime>("SELECT now()"), TimeSpan.FromMinutes(14.9), TimeSpan.FromMinutes(15.1));

        // Two workers at once on a due schedule: exactly one enqueues.
        await ExecuteAsync("DELETE FROM ops.job; UPDATE ops.schedule SET next_run_at = now() - interval '1 second'");
        var outcomes = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => EnqueueDueAsync()));
        Assert.Equal(1, outcomes.Count(o => o == ScheduledEnqueue.Enqueued));
        Assert.Single(await Queue.ListRecentAsync(5, CancellationToken.None));
    }

    [Fact]
    public async Task An_audited_chain_writes_its_audit_row_with_the_jobs_and_neither_while_busy()
    {
        var audit = new AuditEntry(Guid.NewGuid(), DateTimeOffset.UtcNow, new Actor("sub-1", "Admin"), AuditAction.JobCancelRequested, "chain:test", null,
            "musicbrainz");

        var chain = await History.EnqueueAuditedChainAsync([new NewJob(JobChain.Alone(JobKind.Maintenance)[0], "{}")], "Admin", audit, CancellationToken.None);

        Assert.NotNull(chain);
        Assert.Equal(1L, await ScalarAsync<long>($"SELECT count(*) FROM admin.audit WHERE id = '{audit.Id}' AND new_value = 'musicbrainz'"));
        var second = audit with { Id = Guid.NewGuid() };
        Assert.Null(await History.EnqueueAuditedChainAsync([new NewJob(JobChain.Alone(JobKind.Maintenance)[0], "{}")], "Admin", second,
            CancellationToken.None));
        Assert.Equal(0L, await ScalarAsync<long>($"SELECT count(*) FROM admin.audit WHERE id = '{second.Id}'"));
    }

    [Fact]
    public async Task The_check_stores_the_newest_releases_and_their_sizes_and_downloads_nothing()
    {
        ServeSources();

        var job = await RunCheckAsync();

        Assert.Equal(JobState.Succeeded, job.State);
        var checks = (await Status.GetSourceChecksAsync(CancellationToken.None)).ToDictionary(c => c.Source);
        Assert.Equal((MbVersion, (long?)(Core.Length + Derived.Length), (string?)null),
            (checks[DataSource.MusicBrainz].AvailableVersion, checks[DataSource.MusicBrainz].AvailableBytes, checks[DataSource.MusicBrainz].ErrorCode));
        // The January dump lists no checksum file yet: December is the newest complete month.
        Assert.Equal(("20261201", (long?)Releases.Length), (checks[DataSource.Discogs].AvailableVersion, checks[DataSource.Discogs].AvailableBytes));
        Assert.Equal(_time.GetUtcNow(), checks[DataSource.Discogs].AvailableSeenAt);
        Assert.DoesNotContain(_stub.Requests, r => r.StartsWith("GET", StringComparison.Ordinal) && r.Contains(".bz2", StringComparison.Ordinal));
        Assert.DoesNotContain(_stub.Requests, r => r.StartsWith("GET", StringComparison.Ordinal) && r.Contains("releases.xml.gz", StringComparison.Ordinal));
        Assert.Equal("done", job.Step);
    }

    [Fact]
    public async Task A_failed_check_keeps_the_last_good_answer_with_an_error_code_and_the_job_still_succeeds()
    {
        ServeSources();
        await RunCheckAsync();
        _time.Advance(TimeSpan.FromDays(1));
        _stub.Text("/mb/LATEST", "<html>maintenance</html>");
        _stub.Text(Key("prefix", "data/2026/"), "<html>nothing listed</html>");

        var job = await RunCheckAsync();

        Assert.Equal(JobState.Succeeded, job.State);
        var checks = (await Status.GetSourceChecksAsync(CancellationToken.None)).ToDictionary(c => c.Source);
        foreach (var source in new[] { DataSource.MusicBrainz, DataSource.Discogs })
        {
            Assert.Equal(JobErrorCodes.SourceUnavailable, checks[source].ErrorCode);
            Assert.Equal(_time.GetUtcNow(), checks[source].CheckedAt);
            Assert.Equal(_time.GetUtcNow().AddDays(-1), checks[source].AvailableSeenAt);
        }

        Assert.Equal(MbVersion, checks[DataSource.MusicBrainz].AvailableVersion);
        Assert.Equal("20261201", checks[DataSource.Discogs].AvailableVersion);
        Assert.Contains(await Queue.GetLogAsync(job.Id, 50, CancellationToken.None),
            l => l.Level == JobLogLevel.Warning && l.Message == "Discogs: the check failed (source_unavailable); the last good answer is kept.");
    }

    // Review 4.3, L4: whatever one source's check throws, the next source is still checked and the job succeeds.
    [Fact]
    public async Task An_unexpected_error_in_one_source_is_check_failed_and_the_next_source_is_still_checked()
    {
        ServeSources();
        await RunCheckAsync();
        _time.Advance(TimeSpan.FromDays(1));
        var release = new DownloadResult("20270101", [new DumpFile("discogs_20270101_releases.xml.gz", new Uri("https://example.invalid/x"), new string('a', 64), 42)]);

        var job = await RunCheckAsync(new UpdateCheckJobRunner(
            [(DataSource.MusicBrainz, _ => throw new InvalidOperationException("a parser nobody expected to fail")), (DataSource.Discogs, _ => Task.FromResult(release))],
            Status, _time, NullLogger<UpdateCheckJobRunner>.Instance));

        Assert.Equal(JobState.Succeeded, job.State);
        var checks = (await Status.GetSourceChecksAsync(CancellationToken.None)).ToDictionary(c => c.Source);
        Assert.Equal(("check_failed", MbVersion, _time.GetUtcNow()),
            (checks[DataSource.MusicBrainz].ErrorCode, checks[DataSource.MusicBrainz].AvailableVersion, checks[DataSource.MusicBrainz].CheckedAt));
        Assert.Equal(((string?)null, "20270101", (long?)42), (checks[DataSource.Discogs].ErrorCode, checks[DataSource.Discogs].AvailableVersion,
            checks[DataSource.Discogs].AvailableBytes));
        var log = await Queue.GetLogAsync(job.Id, 50, CancellationToken.None);
        Assert.Contains(log, l => l.Level == JobLogLevel.Warning && l.Message == "MusicBrainz: the check failed (check_failed); the last good answer is kept.");
        Assert.DoesNotContain(log, l => l.Message.Contains("nobody expected", StringComparison.Ordinal)); // no exception text in the job log
    }

    [Fact]
    public async Task A_check_cancelled_through_the_jobs_own_token_stops_and_stores_nothing()
    {
        using var cancel = new CancellationTokenSource();
        var runner = new UpdateCheckJobRunner(
            [(DataSource.MusicBrainz, async token =>
            {
                await cancel.CancelAsync();
                token.ThrowIfCancellationRequested();
                throw new InvalidOperationException("unreachable");
            }), (DataSource.Discogs, _ => throw new InvalidOperationException("never asked"))],
            Status, _time, NullLogger<UpdateCheckJobRunner>.Instance);
        await ExecuteAsync("DELETE FROM ops.job");
        await Queue.EnqueueChainAsync([new NewJob(JobChain.Alone(JobKind.UpdateCheck)[0], "{}")], "test", CancellationToken.None);
        await using var lease = (await Queue.ClaimAsync("w", JobProcessorOptions.Default.Lease, CancellationToken.None))!;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => runner.RunAsync(lease, cancel.Token));

        Assert.Empty(await Status.GetSourceChecksAsync(CancellationToken.None));
    }

    // Review 4.3: undoing this migration must leave the worker the INSERT on ops.job that InitialOps gave it.
    [Fact]
    public async Task Rolling_the_migration_back_keeps_the_grants_of_the_one_before()
    {
        await using var scope = db.Services.CreateAsyncScope();
        var migrator = scope.ServiceProvider.GetRequiredService<OpsDbContext>().GetService<IMigrator>();
        try
        {
            await migrator.MigrateAsync("InitialOps");
            Assert.True(await ScalarAsync<bool>("SELECT has_table_privilege('sonstellation_ops_worker', 'ops.job', 'INSERT')"));
            Assert.Equal(0L, await ScalarAsync<long>("SELECT count(*) FROM information_schema.tables WHERE table_schema = 'ops' AND table_name = 'schedule'"));
        }
        finally
        {
            await migrator.MigrateAsync();
        }

        Assert.True(await ScalarAsync<bool>("SELECT has_column_privilege('sonstellation_ops_worker', 'ops.job', 'kind', 'INSERT')"));
        Assert.Equal(1L, await ScalarAsync<long>("SELECT count(*) FROM ops.schedule WHERE name = 'update-check'"));
    }

    [Fact]
    public async Task An_unreachable_source_is_source_unavailable_not_a_failed_job()
    {
        ServeSources();
        await RunCheckAsync();
        await _stub.DisposeAsync(); // the port now refuses connections

        var job = await RunCheckAsync();

        Assert.Equal(JobState.Succeeded, job.State);
        Assert.All(await Status.GetSourceChecksAsync(CancellationToken.None), c =>
            Assert.Equal((JobErrorCodes.SourceUnavailable, true), (c.ErrorCode, c.AvailableVersion is not null)));
    }

    [Fact]
    public async Task Installed_releases_come_from_the_newest_completed_import_per_source()
    {
        await ExecuteAsync("""
            DELETE FROM ingest.import_run WHERE pipeline_version = 'test-4.3';
            INSERT INTO ingest.import_run (id, source, source_version, pipeline_version, state, requested_at, finished_at) VALUES
              (gen_random_uuid(), 'MusicBrainz', '2026-11-28 00:15:02.1+00 (schema 31)', 'test-4.3', 'Completed', now(), '2026-11-28 01:00+00'),
              (gen_random_uuid(), 'MusicBrainz', '2026-12-02 00:22:34.348957+00 (schema 31)', 'test-4.3', 'Completed', now(), '2026-12-02 01:00+00'),
              (gen_random_uuid(), 'MusicBrainz', '2026-12-05 00:22:34+00 (schema 31)', 'test-4.3', 'Failed', now(), '2026-12-05 01:00+00'),
              (gen_random_uuid(), 'Discogs', '20261101', 'test-4.3', 'Completed', now(), '2026-11-05 01:00+00'),
              (gen_random_uuid(), 'SomethingElse', 'x', 'test-4.3', 'Completed', now(), '2026-12-06 01:00+00');
            """);
        try
        {
            var installed = (await Status.GetInstalledAsync(CancellationToken.None)).ToDictionary(i => i.Source);
            Assert.Equal("2026-12-02 00:22:34.348957+00 (schema 31)", installed[DataSource.MusicBrainz].SourceVersion);
            Assert.Equal("20261101", installed[DataSource.Discogs].SourceVersion);
            Assert.False(installed.ContainsKey(DataSource.Wikimedia));
            Assert.Equal(2, installed.Count);
        }
        finally
        {
            await ExecuteAsync("DELETE FROM ingest.import_run WHERE pipeline_version = 'test-4.3'");
        }
    }

    [Fact]
    public async Task The_disk_probe_is_one_row_that_the_newest_probe_replaces_and_the_database_size_is_read()
    {
        Assert.Null(await Status.GetDiskProbeAsync(CancellationToken.None));
        var first = new DiskProbe(_time.GetUtcNow(), 100, 1000, null, null, true, true);
        await Status.SaveDiskProbeAsync(first, "worker-a", CancellationToken.None);
        var second = new DiskProbe(_time.GetUtcNow().AddMinutes(1), 90, 1000, 50, 500, false, false);
        await Status.SaveDiskProbeAsync(second, new string('w', 150), CancellationToken.None);

        Assert.Equal(second, await Status.GetDiskProbeAsync(CancellationToken.None));
        Assert.Equal(1L, await ScalarAsync<long>("SELECT count(*) FROM ops.disk_probe"));
        Assert.True(await Status.GetDatabaseBytesAsync(CancellationToken.None) > 1_000_000);
        await Assert.ThrowsAsync<ArgumentException>(() => Status.SaveSourceCheckAsync(
            new SourceCheck(DataSource.Wikimedia, null, null, null, _time.GetUtcNow(), null), CancellationToken.None));
    }

    [Fact]
    public async Task The_newest_finished_job_per_kind_and_source_is_found_and_succeeded_only_when_asked()
    {
        await ExecuteAsync("""
            INSERT INTO ops.job (id, chain_id, chain_order, kind, source, state, completed_steps, bytes_done, rows, attempt, requested_by, created_at, payload)
            VALUES (gen_random_uuid(), gen_random_uuid(), 0, 'import', 'musicbrainz', 'queued', '{}', 0, 0, 0, 't', now(), '{}'),
                   (gen_random_uuid(), gen_random_uuid(), 0, 'import', 'musicbrainz', 'queued', '{}', 0, 0, 0, 't', now(), '{}'),
                   (gen_random_uuid(), gen_random_uuid(), 0, 'maintenance', NULL, 'queued', '{}', 0, 0, 0, 't', now(), '{}');
            WITH o AS (SELECT id, row_number() OVER (ORDER BY kind = 'maintenance', id) AS n FROM ops.job)
            UPDATE ops.job j SET state = CASE o.n WHEN 1 THEN 'succeeded' WHEN 2 THEN 'failed' ELSE 'succeeded' END,
                   error_code = CASE o.n WHEN 2 THEN 'delete_guard' END,
                   started_at = now(), finished_at = now() - (3 - o.n) * interval '1 hour'
            FROM o WHERE o.id = j.id;
            """);

        var all = await History.LatestFinishedAsync(succeededOnly: false, CancellationToken.None);
        var succeeded = await History.LatestFinishedAsync(succeededOnly: true, CancellationToken.None);

        Assert.Equal(2, all.Count);
        Assert.Equal((JobState.Failed, "delete_guard"), all.Where(j => j.Kind == JobKind.Import).Select(j => (j.State, j.ErrorCode)).Single());
        Assert.Equal(JobState.Succeeded, succeeded.Single(j => j.Kind == JobKind.Import).State);
        Assert.Single(succeeded, j => j.Kind == JobKind.Maintenance);
    }

    private Task<ScheduledEnqueue> EnqueueDueAsync() => History.EnqueueIfDueAsync(UpdateSchedule.Name,
        new NewJob(JobChain.Alone(JobKind.UpdateCheck)[0], "{}"), WorkerSchedule.ScheduledBy, UpdateSchedule.NextAfter(0), UpdateSchedule.RetryWhenBusy,
        CancellationToken.None);

    private async Task<JobRecord> RunCheckAsync(UpdateCheckJobRunner? custom = null)
    {
        await ExecuteAsync("DELETE FROM ops.job");
        var chain = await Queue.EnqueueChainAsync([new NewJob(JobChain.Alone(JobKind.UpdateCheck)[0], "{}")], "test", CancellationToken.None);
        var options = new WorkerOptions
        {
            DataRoot = Path.GetTempPath(),
            AllowedHosts = ["127.0.0.1"],
            AllowLoopbackHttp = true,
            MusicBrainzBaseUri = new Uri(_stub.BaseUri, "mb/"),
            DiscogsBaseUri = new Uri(_stub.BaseUri, "discogs/"),
        };
        var downloader = new SourceDownloader(new HttpClient(SourceDownloader.CreateHandler()), options);
        var runner = custom ?? new UpdateCheckJobRunner(new DumpSources(downloader, options, _time), Status, _time, NullLogger<UpdateCheckJobRunner>.Instance);
        var processor = new JobProcessor(Queue, [runner], JobProcessorOptions.Default, TimeProvider.System, NullLogger<JobProcessor>.Instance);
        Assert.True(await processor.RunNextAsync("w", CancellationToken.None));
        return (await Queue.GetChainAsync(chain!.Value, CancellationToken.None)).Single();
    }

    private void ServeSources()
    {
        _stub.Text("/mb/LATEST", MbVersion + "\n");
        _stub.Text($"/mb/{MbVersion}/SHA256SUMS", $"{Sha(Core)} *mbdump.tar.bz2\n{Sha(Derived)} *mbdump-derived.tar.bz2\n");
        _stub.File($"/mb/{MbVersion}/mbdump.tar.bz2", Core);
        _stub.File($"/mb/{MbVersion}/mbdump-derived.tar.bz2", Derived);
        _stub.Text(Key("prefix", "data/2026/"),
            """<a href="?download=data%2F2026%2Fdiscogs_20261201_releases.xml.gz">r</a><a href="?download=data%2F2026%2Fdiscogs_20261201_CHECKSUM.txt">c</a><a href="?download=data%2F2026%2Fdiscogs_20261231_releases.xml.gz">r</a>""");
        _stub.Text(Key("download", "data/2026/discogs_20261201_CHECKSUM.txt"), $"{Sha(Releases)} discogs_20261201_releases.xml.gz\n");
        _stub.File(Key("download", "data/2026/discogs_20261201_releases.xml.gz"), Releases);
    }

    private static string Key(string parameter, string key) => $"/discogs/?{parameter}={Uri.EscapeDataString(key)}";

    private static string Sha(byte[] data) => Convert.ToHexStringLower(SHA256.HashData(data));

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
        return (T)(await command.ExecuteScalarAsync())!;
    }
}
#pragma warning restore CA1001
