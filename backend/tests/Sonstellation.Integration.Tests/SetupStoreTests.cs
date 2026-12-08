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
        Assert.Equal(new InstallationState(InstallationPhase.NotStarted, null, false, null), await Installation.GetAsync(default));
        Assert.False(await Installation.CatalogueImportedAsync(default));
        Assert.False(await Installation.AdoptIfImportedAsync(default));

        await Installation.MarkInProgressAsync(default);
        await InsertImportRunAsync("MusicBrainz", "Completed");
        Assert.True(await Installation.CatalogueImportedAsync(default));
        Assert.False(await Installation.AdoptIfImportedAsync(default)); // setup is running: it finishes it, not adoption
        Assert.Equal(InstallationPhase.InProgress, (await Installation.GetAsync(default)).Phase);

        // Not ready: nothing moves and nothing is audited.
        Assert.False(await Installation.CompleteAsync(_ => Task.FromResult(false), Finished(), default));
        Assert.Equal(InstallationPhase.InProgress, (await Installation.GetAsync(default)).Phase);
        Assert.Equal(0L, await ScalarAsync<long>("SELECT count(*) FROM admin.audit"));

        Assert.True(await Installation.CompleteAsync(_ => Task.FromResult(true), Finished(), default));
        var done = await Installation.GetAsync(default);
        Assert.Equal((InstallationPhase.Completed, false), (done.Phase, done.Adopted));
        Assert.NotNull(done.CompletedAt);
        // Idempotent: a second finish asks nothing, changes nothing and leaves no second audit row.
        Assert.True(await Installation.CompleteAsync(_ => throw new InvalidOperationException("not asked"), Finished(), default));
        await Installation.MarkInProgressAsync(default); // never backwards
        Assert.Equal(done, await Installation.GetAsync(default));
        Assert.Equal("setup|setup|SetupFinished|installation",
            await ScalarAsync<string>("SELECT string_agg(actor_subject || '|' || actor_name || '|' || action || '|' || target, ';') FROM admin.audit"));
    }

    [Fact]
    public async Task Changes_hold_completion_out_until_they_are_done_and_are_refused_once_setup_is_completed()
    {
        // S-L3: a write that started while setup was open is finished before setup can complete; afterwards no write starts.
        await MigrateOpsAsync();
        var inside = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var change = Installation.WhileOpenAsync(async _ =>
        {
            inside.SetResult();
            await release.Task;
        }, default);
        await inside.Task;

        // A second change runs beside the first (the lock is shared among changes).
        Assert.True(await Installation.WhileOpenAsync(_ => Task.CompletedTask, default).WaitAsync(TimeSpan.FromSeconds(10)));
        var finish = Installation.CompleteAsync(_ => Task.FromResult(true), Finished(), default);
        await Assert.ThrowsAsync<TimeoutException>(() => finish.WaitAsync(TimeSpan.FromMilliseconds(500)));
        Assert.Equal(InstallationPhase.NotStarted, (await Installation.GetAsync(default)).Phase);

        release.SetResult();
        Assert.True(await change);
        Assert.True(await finish.WaitAsync(TimeSpan.FromSeconds(10)));

        var ran = false;
        Assert.False(await Installation.WhileOpenAsync(_ =>
        {
            ran = true;
            return Task.CompletedTask;
        }, default));
        Assert.False(ran);
    }

    [Fact]
    public async Task The_first_administrator_is_recorded_once_and_the_record_can_never_be_taken_back()
    {
        // C-M1: the record outlives a failed job and the completion of setup.
        await MigrateOpsAsync();
        await Installation.RecordAdminCreatedAsync(default);
        var recorded = (await Installation.GetAsync(default)).AdminCreatedAt;
        Assert.NotNull(recorded);

        await Installation.RecordAdminCreatedAsync(default);
        Assert.Equal(recorded, (await Installation.GetAsync(default)).AdminCreatedAt);
        await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync("UPDATE ops.installation SET admin_created_at = NULL"));
        await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync("UPDATE ops.installation SET admin_created_at = now() + interval '1 day'"));

        Assert.True(await Installation.CompleteAsync(_ => Task.FromResult(true), Finished(), default));
        Assert.Equal(recorded, (await Installation.GetAsync(default)).AdminCreatedAt);
    }

    private static Sonstellation.Domain.Admin.AuditEntry Finished() => Sonstellation.Domain.Admin.AuditEntry.SetupFinished(
        Guid.NewGuid(), DateTimeOffset.UtcNow, new Sonstellation.Domain.Admin.Actor("setup", "setup"));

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
        Assert.Equal(new InstallationState(InstallationPhase.Completed, (await Installation.GetAsync(default)).CompletedAt, true, null),
            await Installation.GetAsync(default));
        Assert.False(await Installation.AdoptIfImportedAsync(default)); // once
        // S-L4: the adoption is on the audit trail, once.
        Assert.Equal("setup|InstallationAdopted|installation",
            await ScalarAsync<string>("SELECT string_agg(actor_subject || '|' || action || '|' || target, ';') FROM admin.audit"));
    }

    [Fact]
    public async Task Leaving_the_migration_takes_its_control_jobs_along_and_applying_it_again_works()
    {
        // C-L4: Down used to fail on the old kind constraint as soon as one probe had ever run.
        await MigrateOpsAsync();
        await Queue.EnqueueControlAsync(new NewJob(new JobPlan(0, JobKind.Probe, null), "{}"), "setup", null, default);
        await Queue.EnqueueControlAsync(new NewJob(new JobPlan(0, JobKind.FirstAdmin, null), "{}", [1]), "setup", null, default);
        await Queue.EnqueueChainAsync([.. JobChain.Plan([DataSource.Discogs]).Select(p => new NewJob(p, "{}"))], "setup", default);

        await MigrateOpsAsync("20261207031118_UpdatesAndMaintenance");
        Assert.Equal("download,import,maintenance", await ScalarAsync<string>("SELECT string_agg(kind, ',' ORDER BY chain_order) FROM ops.job"));

        await MigrateOpsAsync();
        Assert.Equal(InstallationPhase.NotStarted, (await Installation.GetAsync(default)).Phase);
    }

    [Fact]
    public async Task A_control_job_s_audit_row_lands_with_the_job_or_not_at_all()
    {
        await MigrateOpsAsync();
        var actor = new Sonstellation.Domain.Admin.Actor("setup", "setup");
        var first = Sonstellation.Domain.Admin.AuditEntry.FirstAdminRequested(Guid.NewGuid(), DateTimeOffset.UtcNow, actor);
        var second = Sonstellation.Domain.Admin.AuditEntry.FirstAdminRequested(Guid.NewGuid(), DateTimeOffset.UtcNow, actor);

        Assert.NotNull(await Queue.EnqueueControlAsync(new NewJob(new JobPlan(0, JobKind.FirstAdmin, null), "{}", [7]), "setup", first, default));
        Assert.Null(await Queue.EnqueueControlAsync(new NewJob(new JobPlan(0, JobKind.FirstAdmin, null), "{}", [8]), "setup", second, default));

        Assert.Equal($"{first.Id:D}|setup|FirstAdminRequested|first-admin",
            await ScalarAsync<string>("SELECT string_agg(id::text || '|' || actor_subject || '|' || action || '|' || target, ';') FROM admin.audit"));
    }

    [Fact]
    public async Task A_secret_that_waited_too_long_in_the_queue_is_wiped_and_one_in_time_is_kept()
    {
        // S-L6: the first administrator's password does not lie in the database while no worker comes for it.
        await MigrateOpsAsync();
        await Queue.EnqueueControlAsync(new NewJob(new JobPlan(0, JobKind.FirstAdmin, null), "{}", [7, 7]), "setup", null, default);
        var now = await ScalarAsync<DateTime>("SELECT now()");

        Assert.Equal(0, await Queue.WipeWaitingSecretsAsync(now.AddHours(-1), default));
        Assert.Equal(1L, await ScalarAsync<long>("SELECT count(*) FROM ops.job WHERE encrypted_payload IS NOT NULL"));

        Assert.Equal(1, await Queue.WipeWaitingSecretsAsync(now.AddMinutes(1), default));
        Assert.Equal(0L, await ScalarAsync<long>("SELECT count(*) FROM ops.job WHERE encrypted_payload IS NOT NULL"));
        Assert.Equal(0, await Queue.WipeWaitingSecretsAsync(now.AddMinutes(1), default));
        Assert.Equal(JobState.Queued, (await Queue.GetLatestAsync(JobKind.FirstAdmin, default))!.State); // only the worker changes a job's state
    }

    [Fact]
    public async Task Lists_by_lane_never_let_control_jobs_hide_the_data_chain()
    {
        // C-L1: the setup screen probes often; a window of "the most recent chains" filled up with probes and hid a running download.
        await MigrateOpsAsync();
        var chain = await Queue.EnqueueChainAsync([.. JobChain.Plan([DataSource.Discogs]).Select(p => new NewJob(p, "{}"))], "setup", default);
        for (var i = 0; i < 25; i++)
        {
            await Queue.EnqueueControlAsync(new NewJob(new JobPlan(0, JobKind.Probe, null), "{}"), "setup", null, default);
            await using var probe = await Queue.ClaimInLaneAsync("w", Lease, JobLane.Control, default);
            await probe!.CompleteAsync(JobOutcome.Succeeded, default);
        }

        await Queue.EnqueueControlAsync(new NewJob(new JobPlan(0, JobKind.Probe, null), "{}"), "setup", null, default);

        Assert.DoesNotContain(await Queue.ListRecentAsync(20, default), j => j.ChainId == chain);
        var unfinished = await Queue.ListUnfinishedAsync(JobLane.Data, default);
        Assert.Equal([JobKind.Download, JobKind.Import, JobKind.Maintenance], unfinished.Select(j => j.Kind));
        Assert.All(unfinished, j => Assert.Equal(chain, j.ChainId));
        Assert.Equal(JobKind.Probe, Assert.Single(await Queue.ListUnfinishedAsync(JobLane.Control, default)).Kind);
        Assert.Equal([JobKind.Download, JobKind.Import, JobKind.Maintenance], (await Queue.ListRecentInLaneAsync(1, JobLane.Data, default)).Select(j => j.Kind));
        Assert.Equal(2, (await Queue.ListRecentInLaneAsync(2, JobLane.Control, default)).Count);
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
        Assert.Equal(3, (await Queue.ListUnfinishedAsync(JobLane.Data, default)).Count);

        var admin = await Queue.EnqueueControlAsync(new NewJob(new JobPlan(0, JobKind.FirstAdmin, null), "{}", [7, 7, 7]), "setup", null, default);
        Assert.NotNull(admin);
        Assert.Null(await Queue.EnqueueControlAsync(new NewJob(new JobPlan(0, JobKind.FirstAdmin, null), "{}", [8]), "setup", null, default));
        Assert.NotNull(await Queue.EnqueueControlAsync(new NewJob(new JobPlan(0, JobKind.Probe, null), "{}"), "setup", null, default));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            Queue.EnqueueControlAsync(new NewJob(new JobPlan(0, JobKind.Download, DataSource.Discogs), "{}"), "setup", null, default));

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
