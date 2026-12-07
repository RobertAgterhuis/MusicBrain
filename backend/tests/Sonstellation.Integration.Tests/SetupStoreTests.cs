using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Ops;
using Sonstellation.Infrastructure.Ingest;
using Sonstellation.Infrastructure.Ops;
using Sonstellation.Infrastructure.Persistence;
using Testcontainers.PostgreSql;

namespace Sonstellation.Integration.Tests;

/// <summary>
/// Slice 4.2 on a fresh PostgreSQL 19 per test (the installation only moves forward, so tests cannot share one): the installation store, the
/// adoption of an installation filled before 4.2 (by the migration itself and at worker start), and the control lane of the job queue.
/// </summary>
[Trait("Category", "Docker")]
public sealed class SetupStoreTests : IAsyncLifetime
{
    private static readonly TimeSpan Lease = TimeSpan.FromSeconds(60);
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:19.0@sha256:4ea94de574c17f0372722806c949757050fbb1cd7648410fe45d6bba275cc00e").Build();
    private ServiceProvider _services = null!;

    private IInstallationStore Installation => _services.GetRequiredService<IInstallationStore>();

    private IJobQueue Queue => _services.GetRequiredService<IJobQueue>();

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IIdGenerator, Sonstellation.Infrastructure.Platform.GuidV7IdGenerator>();
        services.AddSonstellationIngest(_postgres.GetConnectionString());
        _services = services.BuildServiceProvider();
        await using var scope = _services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<CatalogDbContext>().Database.MigrateAsync();
        await scope.ServiceProvider.GetRequiredService<Sonstellation.Infrastructure.Admin.AdminDbContext>().Database.MigrateAsync();
    }

    public async Task DisposeAsync()
    {
        await _services.DisposeAsync();
        await _postgres.DisposeAsync();
    }

    [Fact]
    public async Task A_fresh_installation_moves_forward_and_is_never_adopted_mid_setup()
    {
        await MigrateOpsAsync();
        Assert.Equal(new InstallationState(InstallationPhase.NotStarted, null, false), await Installation.GetAsync(default));
        Assert.False(await Installation.CatalogueImportedAsync(default));
        Assert.False(await Installation.AdoptIfImportedAsync(default));

        await Installation.MarkInProgressAsync(default);
        await InsertImportRunAsync("MusicBrainz", "Completed");
        Assert.True(await Installation.CatalogueImportedAsync(default));
        Assert.False(await Installation.AdoptIfImportedAsync(default)); // setup is running: it finishes it, not adoption
        Assert.Equal(InstallationPhase.InProgress, (await Installation.GetAsync(default)).Phase);

        await Installation.CompleteAsync(default);
        var done = await Installation.GetAsync(default);
        Assert.Equal((InstallationPhase.Completed, false), (done.Phase, done.Adopted));
        Assert.NotNull(done.CompletedAt);
        await Installation.CompleteAsync(default); // idempotent
        await Installation.MarkInProgressAsync(default); // never backwards
        Assert.Equal(done, await Installation.GetAsync(default));
    }

    [Fact]
    public async Task Only_a_completed_musicbrainz_import_counts_as_a_filled_installation()
    {
        await MigrateOpsAsync();
        await InsertImportRunAsync("MusicBrainz", "Failed");
        await InsertImportRunAsync("MusicBrainz", "Processing");
        await InsertImportRunAsync("Discogs", "Completed");
        Assert.False(await Installation.AdoptIfImportedAsync(default));

        await InsertImportRunAsync("MusicBrainz", "Completed");
        Assert.True(await Installation.AdoptIfImportedAsync(default));
        Assert.Equal(new InstallationState(InstallationPhase.Completed, (await Installation.GetAsync(default)).CompletedAt, true), await Installation.GetAsync(default));
        Assert.False(await Installation.AdoptIfImportedAsync(default)); // once
    }

    [Fact]
    public async Task The_migration_adopts_an_installation_filled_before_setup_existed_and_the_marker_is_then_fixed()
    {
        // The user's database on 2026-12-07: catalogue imported by the command line in Phase 1–3, ops schema from 4.1, installation not_started.
        await MigrateOpsAsync("20261207003524_ApiInsertsOnlyQueuedJobs");
        await InsertImportRunAsync("MusicBrainz", "Completed");

        await MigrateOpsAsync();

        var state = await Installation.GetAsync(default);
        Assert.Equal((InstallationPhase.Completed, true), (state.Phase, state.Adopted));
        await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync("UPDATE ops.installation SET adopted = false"));
    }

    [Fact]
    public async Task A_control_job_runs_beside_a_data_chain_one_per_kind_in_its_own_lane_and_its_secret_is_wiped_when_it_ends()
    {
        await MigrateOpsAsync();
        await Queue.EnqueueChainAsync([.. JobChain.Plan([DataSource.Discogs]).Select(p => new NewJob(p, "{}"))], "setup", default);
        Assert.True(await Queue.DataJobsActiveAsync(default));

        var admin = await Queue.EnqueueControlAsync(new NewJob(new JobPlan(0, JobKind.FirstAdmin, null), "{}", [7, 7, 7]), "setup", default);
        Assert.NotNull(admin);
        Assert.Null(await Queue.EnqueueControlAsync(new NewJob(new JobPlan(0, JobKind.FirstAdmin, null), "{}", [8]), "setup", default));
        Assert.NotNull(await Queue.EnqueueControlAsync(new NewJob(new JobPlan(0, JobKind.Probe, null), "{}"), "setup", default));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            Queue.EnqueueControlAsync(new NewJob(new JobPlan(0, JobKind.Download, DataSource.Discogs), "{}"), "setup", default));

        await using (var data = await Queue.ClaimInLaneAsync("w-data", Lease, JobLane.Data, default))
        {
            Assert.Equal(JobKind.Download, data!.Job.Kind);
            await using var control = await Queue.ClaimInLaneAsync("w-control", Lease, JobLane.Control, default);
            Assert.Equal(JobKind.FirstAdmin, control!.Job.Kind); // oldest control job first
            Assert.Equal([7, 7, 7], await control.ReadEncryptedPayloadAsync(default));
            await control.CompleteAsync(JobOutcome.Succeeded, default);
            await Assert.ThrowsAsync<LeaseLostException>(() => control.ReadEncryptedPayloadAsync(default));
        }

        Assert.Equal(0L, await ScalarAsync<long>("SELECT count(*) FROM ops.job WHERE encrypted_payload IS NOT NULL"));
        Assert.Equal(JobState.Succeeded, (await Queue.GetLatestAsync(JobKind.FirstAdmin, default))!.State);
        Assert.Equal(JobKind.Probe, (await Queue.ClaimInLaneAsync("w-control", Lease, JobLane.Control, default))!.Job.Kind);
    }

    private async Task MigrateOpsAsync(string? target = null)
    {
        await using var scope = _services.CreateAsyncScope();
        var ops = scope.ServiceProvider.GetRequiredService<OpsDbContext>();
        await ops.GetService<IMigrator>().MigrateAsync(target);
    }

    private Task InsertImportRunAsync(string source, string state) => ExecuteAsync($"""
        INSERT INTO ingest.import_run (id, source, source_version, pipeline_version, state, requested_at)
        VALUES (gen_random_uuid(), '{source}', 'v', 'p', '{state}', now())
        """);

    private async Task ExecuteAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(_postgres.GetConnectionString());
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    private async Task<T> ScalarAsync<T>(string sql)
    {
        await using var connection = new NpgsqlConnection(_postgres.GetConnectionString());
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        return (T)(await command.ExecuteScalarAsync())!;
    }
}
