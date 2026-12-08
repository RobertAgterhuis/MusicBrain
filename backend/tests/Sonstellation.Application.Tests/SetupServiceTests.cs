using System.Text;
using Microsoft.Extensions.Time.Testing;
using Sonstellation.Application.Ops;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Admin;
using Sonstellation.Domain.Common;
using Sonstellation.Domain.Ops;

namespace Sonstellation.Application.Tests;

/// <summary>
/// Slice 4.2 setup use cases (D-49, D-51): closed after completion, the data chain and its rules, the probe reuse, the Wikimedia contact and the
/// Anthropic key audited as actor setup, the first admin's payload encrypted and never in the clear, and rule setup-finish-v2 (D-56).
/// </summary>
public sealed class SetupServiceTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 7, 9, 0, 0, TimeSpan.Zero));
    private readonly Installation _installation = new();
    private readonly Queue _queue;
    private readonly Settings _settings = new();
    private readonly Credentials _credentials = new();
    private readonly Protector _protector = new();
    private int _ids;

    public SetupServiceTests() => _queue = new Queue(_time, () => _installation.Phase);

    private SetupService Service() => new(_installation, _queue, _settings, _credentials, _protector,
        new Ids(() => new Guid(++_ids, 0, 0, new byte[8])), _time);

    [Fact]
    public async Task Every_use_case_is_closed_once_setup_completed()
    {
        _installation.Phase = InstallationPhase.Completed;
        var s = Service();

        await Assert.ThrowsAsync<SetupClosedException>(() => s.GetProgressAsync(default));
        await Assert.ThrowsAsync<SetupClosedException>(() => s.RequestProbeAsync(default));
        await Assert.ThrowsAsync<SetupClosedException>(() => s.StartAsync([DataSource.MusicBrainz], default));
        await Assert.ThrowsAsync<SetupClosedException>(() => s.SetWikimediaContactAsync("robert@example.org", default));
        await Assert.ThrowsAsync<SetupClosedException>(() => s.SetKeyAsync(CredentialKind.Anthropic, "sk-ant-0123456789abcdefghij", default));
        await Assert.ThrowsAsync<SetupClosedException>(() => s.CreateAdminAsync("robert@example.org", "correct horse battery", "correct horse battery", default));
        await Assert.ThrowsAsync<SetupClosedException>(() => s.FinishAsync(default));
        Assert.Empty(_queue.Jobs);
        Assert.Equal(InstallationPhase.Completed, await s.GetPhaseAsync(default));
    }

    [Fact]
    public async Task Starting_queues_the_chain_as_setup_and_marks_the_installation_in_progress_first()
    {
        var result = await Service().StartAsync([DataSource.Discogs, DataSource.MusicBrainz], default);

        Assert.IsType<SetupStart.Started>(result);
        Assert.Equal(InstallationPhase.InProgress, _installation.Phase);
        Assert.Equal(InstallationPhase.InProgress, _queue.PhaseAtChainEnqueue);
        Assert.Equal([JobKind.Download, JobKind.Import, JobKind.Download, JobKind.Import, JobKind.Maintenance], _queue.Jobs.Select(j => j.Kind));
        Assert.All(_queue.Jobs, j => Assert.Equal("setup", j.RequestedBy));
    }

    [Fact]
    public async Task MusicBrainz_is_required_and_Wikimedia_needs_its_contact_first()
    {
        Assert.Equal(new SetupStart.Invalid("musicbrainz_required"), await Service().StartAsync([DataSource.Discogs], default));
        Assert.Equal(new SetupStart.Invalid("wikimedia_contact_missing"),
            await Service().StartAsync([DataSource.MusicBrainz, DataSource.Wikimedia], default));
        Assert.Empty(_queue.Jobs);
        Assert.Equal(InstallationPhase.NotStarted, _installation.Phase);

        Assert.True(await Service().SetWikimediaContactAsync("robert@example.org", default));
        Assert.IsType<SetupStart.Started>(await Service().StartAsync([DataSource.MusicBrainz, DataSource.Wikimedia], default));
    }

    [Fact]
    public async Task A_second_start_while_the_chain_runs_is_busy()
    {
        await Service().StartAsync([DataSource.MusicBrainz], default);

        Assert.IsType<SetupStart.Busy>(await Service().StartAsync([DataSource.MusicBrainz], default));
    }

    [Fact]
    public async Task The_wikimedia_contact_is_validated_trimmed_and_audited_as_setup()
    {
        Assert.False(await Service().SetWikimediaContactAsync("not a contact", default));
        Assert.False(await Service().SetWikimediaContactAsync(null, default));
        Assert.Equal(0, _settings.Saves);

        Assert.True(await Service().SetWikimediaContactAsync("  robert@example.org ", default));
        Assert.Equal("robert@example.org", _settings.Current!.Settings.WikimediaContact);
        var audit = Assert.Single(_settings.Audit);
        Assert.Equal(("setup", AuditAction.SettingChanged, "wikimediaContact", "robert@example.org"), (audit.Actor.Subject, audit.Action, audit.Target, audit.NewValue));

        // The same value again writes nothing.
        Assert.True(await Service().SetWikimediaContactAsync("robert@example.org", default));
        Assert.Equal(1, _settings.Saves);
    }

    [Fact]
    public async Task A_concurrent_settings_save_is_retried_on_top_of_the_newer_row()
    {
        _settings.LoseSaves = 1;

        Assert.True(await Service().SetWikimediaContactAsync("https://example.org/contact", default));

        Assert.Equal("https://example.org/contact", _settings.Current!.Settings.WikimediaContact);
    }

    [Fact]
    public async Task A_settings_row_that_keeps_changing_fails_loudly()
    {
        _settings.LoseSaves = 3;

        await Assert.ThrowsAsync<InvalidOperationException>(() => Service().SetWikimediaContactAsync("https://example.org/contact", default));
    }

    [Fact]
    public async Task Only_the_anthropic_key_is_taken_write_only_and_audited_without_its_value()
    {
        var s = Service();
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => s.SetKeyAsync(CredentialKind.OpenAiCompatible, "x-0123456789abcdefghij", default));
        Assert.False(await s.SetKeyAsync(CredentialKind.Anthropic, "  ", default));
        Assert.Empty(_credentials.Values);

        Assert.True(await s.SetKeyAsync(CredentialKind.Anthropic, "sk-ant-0123456789abcdefghij", default));
        Assert.False(await s.SetKeyAsync(CredentialKind.Anthropic, "sk-ant-0123456789abcdefghij", default));

        var audit = Assert.Single(_credentials.Audit);
        Assert.Equal(("setup", AuditAction.CredentialSet, null, null), (audit.Actor.Subject, audit.Action, audit.OldValue, audit.NewValue));
    }

    [Fact]
    public async Task The_first_admin_is_queued_encrypted_under_its_purpose_with_the_normalised_address()
    {
        var result = await Service().CreateAdminAsync(" Robert@Example.org ", "correct horse battery", "correct horse battery", default);

        var queued = Assert.IsType<SetupAdminRequest.Queued>(result);
        var job = Assert.Single(_queue.Jobs);
        Assert.Equal((queued.JobId, JobKind.FirstAdmin, "{}"), (job.Id, job.Kind, job.Payload));
        var secret = _queue.Secrets[job.Id]!;
        Assert.DoesNotContain("horse", Encoding.UTF8.GetString(secret), StringComparison.Ordinal);
        var plain = _protector.Unprotect(SetupService.FirstAdminPurpose, secret);
        Assert.Equal(new FirstAdminPayload("robert@example.org", "correct horse battery"), FirstAdminPayload.FromJson(plain));
    }

    [Fact]
    public async Task An_invalid_first_admin_is_refused_before_anything_else()
    {
        _installation.Phase = InstallationPhase.Completed; // validation comes first, so the form shows field errors even then

        var result = await Service().CreateAdminAsync("nope", "short", "other", default);

        Assert.Equal(["email", "password", "passwordConfirmation"], Assert.IsType<SetupAdminRequest.Invalid>(result).Errors.Select(e => e.Field));
        Assert.Empty(_queue.Jobs);
    }

    [Fact]
    public async Task A_first_admin_is_busy_while_one_runs_and_refused_once_one_succeeded_but_may_be_retried_after_a_failure()
    {
        var s = Service();
        await s.CreateAdminAsync("robert@example.org", "correct horse battery", "correct horse battery", default);
        Assert.IsType<SetupAdminRequest.Busy>(await s.CreateAdminAsync("robert@example.org", "correct horse battery", "correct horse battery", default));

        _queue.Finish(_queue.Jobs[^1].Id, JobState.Failed, JobErrorCodes.UserExists);
        Assert.IsType<SetupAdminRequest.Queued>(await s.CreateAdminAsync("other@example.org", "correct horse battery", "correct horse battery", default));

        _queue.Finish(_queue.Jobs[^1].Id, JobState.Succeeded);
        _installation.AdminRecorded = true;
        Assert.IsType<SetupAdminRequest.AlreadyCreated>(await s.CreateAdminAsync("third@example.org", "correct horse battery", "correct horse battery", default));
    }

    [Fact]
    public async Task An_account_on_record_counts_although_its_job_failed_afterwards()
    {
        // C-M1: the account was created and recorded, then giving up the access failed (or the job was cut off): no second account, and
        // setup can be finished.
        var s = Service();
        await s.CreateAdminAsync("robert@example.org", "correct horse battery", "correct horse battery", default);
        _queue.Finish(_queue.Jobs[^1].Id, JobState.Failed, JobErrorCodes.SetupAccessNotRevoked);
        _installation.AdminRecorded = true;
        _installation.Imported = true;

        Assert.IsType<SetupAdminRequest.AlreadyCreated>(await s.CreateAdminAsync("robert@example.org", "correct horse battery", "correct horse battery", default));
        Assert.True((await s.GetProgressAsync(default)).AdminCreated);
        Assert.Empty((await s.GetProgressAsync(default)).Missing);
        Assert.Empty(await s.FinishAsync(default));
        Assert.Equal(InstallationPhase.Completed, _installation.Phase);
    }

    [Fact]
    public async Task A_succeeded_job_without_the_record_does_not_count_as_an_account()
    {
        var s = Service();
        await s.CreateAdminAsync("robert@example.org", "correct horse battery", "correct horse battery", default);
        _queue.Finish(_queue.Jobs[^1].Id, JobState.Succeeded);
        _installation.Imported = true;

        Assert.False((await s.GetProgressAsync(default)).AdminCreated);
        Assert.Equal(["admin"], await s.FinishAsync(default));
    }

    [Fact]
    public async Task The_first_admin_request_and_the_finish_are_audited_as_setup_without_the_address()
    {
        var s = Service();
        await s.CreateAdminAsync("robert@example.org", "correct horse battery", "correct horse battery", default);
        await s.RequestProbeAsync(default);

        var requested = Assert.Single(_queue.Audit);
        Assert.Equal(("setup", AuditAction.FirstAdminRequested, "first-admin", null, null),
            (requested.Actor.Subject, requested.Action, requested.Target, requested.OldValue, requested.NewValue));

        _installation.Imported = true;
        _installation.AdminRecorded = true;
        _queue.Finish(_queue.Jobs[0].Id, JobState.Succeeded);
        await s.FinishAsync(default);
        var finished = Assert.Single(_installation.Audit);
        Assert.Equal(("setup", AuditAction.SetupFinished, "installation", _time.GetUtcNow()), (finished.Actor.Subject, finished.Action, finished.Target, finished.At));
    }

    [Fact]
    public async Task A_finish_that_is_not_ready_leaves_no_audit_row()
    {
        Assert.NotEmpty(await Service().FinishAsync(default));

        Assert.Empty(_installation.Audit);
    }

    [Fact]
    public async Task Every_change_is_made_while_completion_is_held_out_and_none_once_setup_closed_in_between()
    {
        // S-L3: the phase is checked again under the lock a finish needs, so no write lands after completion.
        var s = Service();
        await s.RequestProbeAsync(default);
        await s.SetWikimediaContactAsync("robert@example.org", default);
        await s.SetKeyAsync(CredentialKind.Anthropic, "sk-ant-0123456789abcdefghij", default);
        await s.StartAsync([DataSource.MusicBrainz], default);
        await s.CreateAdminAsync("robert@example.org", "correct horse battery", "correct horse battery", default);
        Assert.Equal(5, _installation.Guarded);

        var jobs = _queue.Jobs.Count;
        _installation.ClosesAtGuard = true; // another tab finishes setup between this request's first check and its write
        await Assert.ThrowsAsync<SetupClosedException>(() => s.RequestProbeAsync(default));
        await Assert.ThrowsAsync<SetupClosedException>(() => s.SetWikimediaContactAsync("other@example.org", default));
        await Assert.ThrowsAsync<SetupClosedException>(() => s.SetKeyAsync(CredentialKind.Anthropic, "sk-ant-another-0123456789abcdef", default));
        await Assert.ThrowsAsync<SetupClosedException>(() => s.StartAsync([DataSource.MusicBrainz, DataSource.Discogs], default));
        await Assert.ThrowsAsync<SetupClosedException>(() => s.CreateAdminAsync("other@example.org", "correct horse battery", "correct horse battery", default));

        Assert.Equal(jobs, _queue.Jobs.Count);
        Assert.Equal("robert@example.org", _settings.Current!.Settings.WikimediaContact);
        Assert.Single(_credentials.Audit);
    }

    [Fact]
    public async Task Reading_the_progress_wipes_first_admin_payloads_that_waited_longer_than_an_hour()
    {
        await Service().GetProgressAsync(default);

        Assert.Equal(_time.GetUtcNow() - FirstAdminRun.PayloadLifetime, _queue.WipedBefore);
    }

    [Fact]
    public async Task A_refused_control_enqueue_is_busy()
    {
        _queue.RefuseControl = true;

        Assert.IsType<SetupAdminRequest.Busy>(await Service().CreateAdminAsync("robert@example.org", "correct horse battery", "correct horse battery", default));
    }

    [Fact]
    public async Task A_probe_is_reused_while_it_runs_or_just_finished_and_run_again_after_half_a_minute_or_when_failed()
    {
        var s = Service();
        var first = await s.RequestProbeAsync(default);
        Assert.Equal(first, await s.RequestProbeAsync(default)); // queued

        _queue.Finish(first, JobState.Succeeded);
        _time.Advance(TimeSpan.FromSeconds(29));
        Assert.Equal(first, await s.RequestProbeAsync(default)); // a double click, or two tabs: the same answer

        // "Measure again" after the operator freed space or enlarged the Docker disk must measure again (found on the isolated stack).
        _time.Advance(TimeSpan.FromSeconds(2));
        var second = await s.RequestProbeAsync(default);
        Assert.NotEqual(first, second);

        _queue.Finish(second, JobState.Failed, JobErrorCodes.SourceUnavailable);
        Assert.NotEqual(second, await s.RequestProbeAsync(default));
        Assert.All(_queue.Jobs, j => Assert.Equal(JobKind.Probe, j.Kind));
    }

    [Fact]
    public async Task Progress_shows_the_probe_estimates_the_chain_with_the_current_jobs_log_the_admin_and_what_is_missing()
    {
        var s = Service();
        var probe = await s.RequestProbeAsync(default);
        _queue.Finish(probe, JobState.Succeeded, result: new ProbeResult(
        [
            new ProbeSource(DataSource.MusicBrainz, "20261205-002220", 100, null),
            new ProbeSource(DataSource.Discogs, "20261201", 40, null),
            new ProbeSource(DataSource.Wikimedia, null, 10, null),
        ], 500, null, true, _time.GetUtcNow()).ToJson());
        await s.StartAsync([DataSource.MusicBrainz], default);
        var download = _queue.Jobs.First(j => j.Kind == JobKind.Download);
        _queue.Update(download.Id, j => j with { State = JobState.Running });
        _queue.Logs[download.Id] = [new JobLogLine(1, _time.GetUtcNow(), JobLogLevel.Info, "Downloading mbdump.tar.bz2.")];
        await s.SetKeyAsync(CredentialKind.Anthropic, "sk-ant-0123456789abcdefghij", default);

        var progress = await s.GetProgressAsync(default);

        Assert.Equal(InstallationPhase.InProgress, progress.Phase);
        Assert.Equal(probe, progress.Probe!.Id);
        Assert.Equal(4, progress.Estimates.Count);
        var all = progress.Estimates.Single(e => e.Sources.Count == 3);
        Assert.Equal(new DiskDemand(250, 375), all.Demand); // files 200 + 10 + 40; growth 250 + 25 + 100
        Assert.Equal((false, 625L, DiskVolume.Shared), (all.Decision.Allowed, all.Decision.Required, all.Decision.Disk));
        Assert.True(progress.Estimates.Single(e => e.Sources.Count == 1).Decision.Allowed);
        Assert.Equal(3, progress.Chain.Count);
        Assert.Equal("Downloading mbdump.tar.bz2.", Assert.Single(progress.Log).Message);
        Assert.Null(progress.Admin);
        Assert.False(progress.WikimediaContactSet);
        Assert.True(progress.AnthropicKeySet);
        Assert.Equal(["catalogue", "admin"], progress.Missing);
    }

    [Fact]
    public async Task Progress_before_anything_ran_is_empty_and_a_failed_probe_has_no_estimates()
    {
        var s = Service();
        var empty = await s.GetProgressAsync(default);
        Assert.Equal((InstallationPhase.NotStarted, 0, 0, 0), (empty.Phase, empty.Estimates.Count, empty.Chain.Count, empty.Log.Count));

        var probe = await s.RequestProbeAsync(default);
        _queue.Finish(probe, JobState.Failed, JobErrorCodes.SourceUnavailable);
        var failed = await s.GetProgressAsync(default);
        Assert.Equal(JobState.Failed, failed.Probe!.State);
        Assert.Null(failed.ProbeResult);
        Assert.Empty(failed.Estimates);
    }

    [Fact]
    public async Task The_log_follows_the_last_finished_job_when_none_runs()
    {
        var s = Service();
        await s.StartAsync([DataSource.MusicBrainz], default);
        var download = _queue.Jobs.First(j => j.Kind == JobKind.Download);
        _queue.Finish(download.Id, JobState.Failed, JobErrorCodes.DiskSpace);
        _queue.Logs[download.Id] = [new JobLogLine(1, _time.GetUtcNow(), JobLogLevel.Error, "Not enough free space.")];

        Assert.Equal("Not enough free space.", Assert.Single((await s.GetProgressAsync(default)).Log).Message);
    }

    [Fact]
    public void Estimates_leave_out_selections_with_a_source_the_probe_could_not_size()
    {
        var probe = new ProbeResult([new ProbeSource(DataSource.MusicBrainz, "v", 100, null), new ProbeSource(DataSource.Discogs, null, null, "source_unavailable")],
            1L << 40, 1L << 40, false, DateTimeOffset.UnixEpoch);

        var estimates = SetupService.Estimates(probe);

        Assert.Equal([[DataSource.MusicBrainz]], estimates.Select(e => e.Sources));
        Assert.Equal(DiskVolume.Database, estimates[0].Decision.Disk);
        Assert.Empty(SetupService.Estimates(probe with { Sources = [new ProbeSource(DataSource.MusicBrainz, null, null, "source_unavailable")] }));
    }

    [Fact]
    public void A_probe_result_round_trips_as_json()
    {
        var probe = new ProbeResult([new ProbeSource(DataSource.Discogs, "20261201", 11_416_941_228, null)], 5, 6, false, DateTimeOffset.UnixEpoch);

        Assert.Equal(probe.Sources, ProbeResult.FromJson(probe.ToJson())!.Sources);
        Assert.Contains("\"discogs\"", probe.ToJson(), StringComparison.OrdinalIgnoreCase);
        Assert.Null(ProbeResult.FromJson(null));
    }

    [Fact]
    public async Task Finish_names_what_is_missing_and_completes_only_when_nothing_is()
    {
        var s = Service();
        Assert.Equal(["catalogue", "admin"], await s.FinishAsync(default));
        Assert.Equal(InstallationPhase.NotStarted, _installation.Phase);

        _installation.Imported = true;
        await s.CreateAdminAsync("robert@example.org", "correct horse battery", "correct horse battery", default);
        _queue.Finish(_queue.Jobs[^1].Id, JobState.Succeeded);
        _installation.AdminRecorded = true;
        Assert.True(await s.SetWikimediaContactAsync("robert@example.org", default));
        Assert.IsType<SetupStart.Started>(await s.StartAsync([DataSource.Discogs, DataSource.MusicBrainz, DataSource.Wikimedia], default));
        // A MusicBrainz job that waits or runs is the catalogue being written: it holds the finish, also when an earlier import completed.
        Assert.Equal(["catalogue"], await s.FinishAsync(default));
        Assert.Equal(["catalogue"], (await s.GetProgressAsync(default)).Missing);
        var chain = _queue.Jobs.Where(j => j.Kind != JobKind.FirstAdmin).ToList();
        _queue.Finish(chain[0].Id, JobState.Succeeded);
        _queue.Update(chain[1].Id, j => j with { State = JobState.Running });
        Assert.Equal(["catalogue"], await s.FinishAsync(default));

        // D-56 (setup-finish-v2): with MusicBrainz in, the Wikimedia download running and Discogs and maintenance waiting, setup finishes —
        // and nothing of the rest of the chain is touched.
        _queue.Finish(chain[1].Id, JobState.Succeeded);
        _queue.Update(chain[2].Id, j => j with { State = JobState.Running });
        var before = _queue.Jobs.ToList();
        Assert.Empty((await s.GetProgressAsync(default)).Missing);
        Assert.Empty(await s.FinishAsync(default));
        Assert.Equal(InstallationPhase.Completed, _installation.Phase);
        Assert.Equal(before, _queue.Jobs);
        Assert.Equal([JobState.Running, JobState.Queued, JobState.Queued, JobState.Queued, JobState.Queued], _queue.Jobs.Skip(3).Select(j => j.State));
    }

    [Fact]
    public async Task A_chain_that_failed_before_the_catalogue_exists_keeps_setup_open()
    {
        var s = Service();
        _installation.AdminRecorded = true;
        await s.StartAsync([DataSource.MusicBrainz, DataSource.Discogs], default);
        _queue.Finish(_queue.Jobs[0].Id, JobState.Failed, JobErrorCodes.SourceUnavailable);
        foreach (var job in _queue.Jobs.Skip(1).ToList()) _queue.Finish(job.Id, JobState.Cancelled, JobErrorCodes.EarlierJobFailed);

        Assert.Equal(["catalogue"], await s.FinishAsync(default));
        Assert.Equal(InstallationPhase.InProgress, _installation.Phase);
    }

    [Fact]
    public async Task A_later_source_that_failed_does_not_keep_setup_open()
    {
        var s = Service();
        _installation.AdminRecorded = true;
        _installation.Imported = true;
        await s.StartAsync([DataSource.MusicBrainz, DataSource.Discogs], default);
        _queue.Finish(_queue.Jobs[0].Id, JobState.Succeeded);
        _queue.Finish(_queue.Jobs[1].Id, JobState.Succeeded);
        _queue.Finish(_queue.Jobs[2].Id, JobState.Failed, JobErrorCodes.ChecksumMismatch);
        foreach (var job in _queue.Jobs.Skip(3).ToList()) _queue.Finish(job.Id, JobState.Cancelled, JobErrorCodes.EarlierJobFailed);

        Assert.Empty(await s.FinishAsync(default));
    }

    [Fact]
    public async Task The_phase_cache_reads_until_completed_and_then_never_again()
    {
        var cache = new InstallationPhaseCache(_installation);
        Assert.Equal(InstallationPhase.NotStarted, await cache.GetAsync(default));
        Assert.Equal(InstallationPhase.NotStarted, await cache.GetAsync(default));
        Assert.Equal(2, _installation.Reads);

        _installation.Phase = InstallationPhase.Completed;
        Assert.Equal(InstallationPhase.Completed, await cache.GetAsync(default));
        Assert.Equal(InstallationPhase.Completed, await cache.GetAsync(default));
        Assert.Equal(3, _installation.Reads);
    }

    [Fact]
    public void The_payload_never_prints_its_password()
    {
        var payload = new FirstAdminPayload("robert@example.org", "correct horse battery");

        Assert.DoesNotContain("horse", payload.ToString(), StringComparison.Ordinal);
        Assert.Throws<JobFailedException>(() => FirstAdminPayload.FromJson("""{"email":"robert@example.org"}"""));
        Assert.Throws<JobFailedException>(() => FirstAdminPayload.FromJson("""{"email":"","password":"x"}"""));
    }

    private sealed class Installation : IInstallationStore
    {
        public InstallationPhase Phase { get; set; }
        public bool Imported { get; set; }
        public bool AdminRecorded { get; set; }
        public int Reads { get; private set; }
        public int Guarded { get; private set; }
        public bool ClosesAtGuard { get; set; }
        public List<AuditEntry> Audit { get; } = [];

        public Task<InstallationState> GetAsync(CancellationToken cancellationToken)
        {
            Reads++;
            return Task.FromResult(new InstallationState(Phase, null, false, AdminRecorded ? DateTimeOffset.UnixEpoch : null));
        }

        public async Task<bool> WhileOpenAsync(Func<CancellationToken, Task> change, CancellationToken cancellationToken)
        {
            if (ClosesAtGuard || Phase == InstallationPhase.Completed) return false;
            Guarded++;
            await change(cancellationToken);
            return true;
        }

        public Task RecordAdminCreatedAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task MarkInProgressAsync(CancellationToken cancellationToken)
        {
            if (Phase == InstallationPhase.NotStarted) Phase = InstallationPhase.InProgress;
            return Task.CompletedTask;
        }

        public async Task<bool> CompleteAsync(Func<CancellationToken, Task<bool>> ready, AuditEntry audit, CancellationToken cancellationToken)
        {
            if (Phase == InstallationPhase.Completed) return true;
            if (!await ready(cancellationToken)) return false;
            Phase = InstallationPhase.Completed;
            Audit.Add(audit);
            return true;
        }

        public Task<bool> AdoptIfImportedAsync(CancellationToken cancellationToken) => Task.FromResult(false);

        public Task<bool> CatalogueImportedAsync(CancellationToken cancellationToken) => Task.FromResult(Imported);
    }

    /// <summary>An in-memory queue with the real rules: one data chain at a time, one control job per kind.</summary>
    private sealed class Queue(TimeProvider time, Func<InstallationPhase> phase) : IJobQueue
    {
        public InstallationPhase? PhaseAtChainEnqueue { get; private set; }

        public List<JobRecord> Jobs { get; } = [];
        public Dictionary<Guid, byte[]?> Secrets { get; } = [];
        public Dictionary<Guid, IReadOnlyList<JobLogLine>> Logs { get; } = [];
        public bool RefuseControl { get; set; }

        public void Finish(Guid id, JobState state, string? code = null, string? result = null) =>
            Update(id, j => j with { State = state, ErrorCode = code, Result = result ?? j.Result, FinishedAt = time.GetUtcNow() });

        public void Update(Guid id, Func<JobRecord, JobRecord> change)
        {
            var index = Jobs.FindIndex(j => j.Id == id);
            Jobs[index] = change(Jobs[index]);
        }

        private Guid Add(Guid chain, NewJob job, string by)
        {
            var id = Guid.NewGuid();
            // Created strictly after the previous job, as the database clock would order them.
            var created = time.GetUtcNow().AddTicks(Jobs.Count);
            Jobs.Add(new JobRecord(id, chain, job.Plan.Order, job.Plan.Kind, job.Plan.Source, JobState.Queued, null, [], 0, null, 0, 0, null, by,
                created, null, null, null, null, job.Payload, null));
            Secrets[id] = job.EncryptedPayload;
            return id;
        }

        public Task<Guid?> EnqueueChainAsync(IReadOnlyList<NewJob> jobs, string requestedBy, CancellationToken cancellationToken)
        {
            if (Jobs.Any(j => JobLanes.Of(j.Kind) == JobLane.Data && j.State is JobState.Queued or JobState.Running)) return Task.FromResult<Guid?>(null);
            PhaseAtChainEnqueue = phase();
            var chain = Guid.NewGuid();
            foreach (var job in jobs) Add(chain, job, requestedBy);
            return Task.FromResult<Guid?>(chain);
        }

        public List<AuditEntry> Audit { get; } = [];
        public DateTimeOffset? WipedBefore { get; private set; }

        public Task<Guid?> EnqueueControlAsync(NewJob job, string requestedBy, AuditEntry? audit, CancellationToken cancellationToken)
        {
            if (RefuseControl || Jobs.Any(j => j.Kind == job.Plan.Kind && j.State is JobState.Queued or JobState.Running)) return Task.FromResult<Guid?>(null);
            var chain = Guid.NewGuid();
            Add(chain, job, requestedBy);
            if (audit is not null) Audit.Add(audit);
            return Task.FromResult<Guid?>(chain);
        }

        public Task<int> WipeWaitingSecretsAsync(DateTimeOffset queuedBefore, CancellationToken cancellationToken)
        {
            WipedBefore = queuedBefore;
            return Task.FromResult(0);
        }

        public Task<IReadOnlyList<JobRecord>> ListUnfinishedAsync(JobLane lane, CancellationToken cancellationToken)
        {
            var chains = Jobs.Where(j => JobLanes.Of(j.Kind) == lane && j.State is JobState.Queued or JobState.Running).Select(j => j.ChainId).ToHashSet();
            return Task.FromResult<IReadOnlyList<JobRecord>>([.. Jobs.Where(j => chains.Contains(j.ChainId)).OrderBy(j => j.CreatedAt)]);
        }

        public Task<IReadOnlyList<JobRecord>> ListRecentInLaneAsync(int chains, JobLane lane, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<JobRecord?> GetLatestAsync(JobKind kind, CancellationToken cancellationToken) =>
            Task.FromResult(Jobs.Where(j => j.Kind == kind).OrderBy(j => j.CreatedAt).LastOrDefault());

        public Task<IReadOnlyList<JobRecord>> GetChainAsync(Guid chainId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<JobRecord>>([.. Jobs.Where(j => j.ChainId == chainId).OrderBy(j => j.ChainOrder)]);

        public Task<IReadOnlyList<JobLogLine>> GetLogAsync(Guid jobId, int lines, CancellationToken cancellationToken) =>
            Task.FromResult(Logs.GetValueOrDefault(jobId) ?? []);

        public Task<IJobLease?> ClaimAsync(string workerId, TimeSpan lease, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IJobLease?> ClaimInLaneAsync(string workerId, TimeSpan lease, JobLane lane, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<int> ApplyCancelRequestsAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<CancelRequest> RequestCancelAsync(Guid jobId, AuditEntry audit, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<int> PruneFinishedAsync(DateTimeOffset olderThan, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<JobRecord?> GetAsync(Guid jobId, CancellationToken cancellationToken) => Task.FromResult(Jobs.FirstOrDefault(j => j.Id == jobId));

        public Task<IReadOnlyList<JobRecord>> ListRecentAsync(int chains, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class Settings : IAdminStore
    {
        public StoredSettings? Current { get; private set; }
        public List<AuditEntry> Audit { get; } = [];
        public int Saves { get; private set; }
        public int LoseSaves { get; set; }

        public Task<StoredSettings?> GetSettingsAsync(CancellationToken cancellationToken) => Task.FromResult(Current);

        public Task<int?> SaveSettingsAsync(
            AdminSettings settings, int expectedVersion, Actor actor, DateTimeOffset at, IReadOnlyList<AuditEntry> audit, CancellationToken cancellationToken)
        {
            if (LoseSaves > 0)
            {
                LoseSaves--;
                return Task.FromResult<int?>(null);
            }

            Saves++;
            Current = new StoredSettings(settings, expectedVersion + 1, actor, at);
            Audit.AddRange(audit);
            return Task.FromResult<int?>(expectedVersion + 1);
        }

        public Task<IReadOnlyList<AuditEntry>> GetAuditAsync(int limit, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<AuditEntry>>(Audit);
    }

    private sealed class Credentials : ICredentialStore
    {
        public Dictionary<CredentialKind, Secret> Values { get; } = [];
        public List<AuditEntry> Audit { get; } = [];

        public Task<Secret?> GetAsync(CredentialKind kind, CancellationToken cancellationToken) => Task.FromResult(Values.GetValueOrDefault(kind));

        public Task<IReadOnlyList<CredentialStatus>> GetStatusAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<CredentialStatus>>([]);

        public Task SetAsync(CredentialKind kind, Secret secret, AuditEntry audit, CancellationToken cancellationToken)
        {
            Values[kind] = secret;
            Audit.Add(audit);
            return Task.CompletedTask;
        }

        public Task ClearAsync(CredentialKind kind, AuditEntry audit, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    /// <summary>A reversible stand-in for Data Protection: the purpose is part of the ciphertext, so the wrong purpose fails.</summary>
    internal sealed class Protector : IJobPayloadProtector
    {
        public byte[] Protect(string purpose, string plaintext) =>
            [.. Encoding.UTF8.GetBytes(purpose + "|"), .. Encoding.UTF8.GetBytes(plaintext).Select(b => (byte)(b ^ 0x5A))];

        public string Unprotect(string purpose, byte[] ciphertext)
        {
            var prefix = Encoding.UTF8.GetBytes(purpose + "|");
            if (!ciphertext.AsSpan().StartsWith(prefix)) throw new System.Security.Cryptography.CryptographicException("wrong purpose");
            return Encoding.UTF8.GetString([.. ciphertext.Skip(prefix.Length).Select(b => (byte)(b ^ 0x5A))]);
        }
    }

    private sealed class Ids(Func<Guid> next) : IIdGenerator
    {
        public Guid NewId() => next();
    }
}
