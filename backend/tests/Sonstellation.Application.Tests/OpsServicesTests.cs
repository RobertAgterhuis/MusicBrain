using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Sonstellation.Application.Access;
using Sonstellation.Application.Ops;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Access;
using Sonstellation.Domain.Admin;
using Sonstellation.Domain.Ops;

namespace Sonstellation.Application.Tests;

/// <summary>Slices 4.3 and 4.4: the data-update and database services (admin only, estimates, refusals, audit) and the worker's schedule.</summary>
public sealed class OpsServicesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 9, 6, 0, 0, TimeSpan.Zero);

    private readonly FakeTimeProvider _time = new(Now);
    private readonly Queue _queue = new();
    private readonly History _history = new();
    private readonly Status _status = new();

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    public async Task Only_administrators_reach_the_services(bool authenticated, bool admin)
    {
        var caller = new Caller(authenticated, admin);
        var updates = Updates(caller);
        var database = Database(caller);

        await Assert.ThrowsAsync<AccessDeniedException>(() => updates.GetAsync(null, CancellationToken.None));
        await Assert.ThrowsAsync<AccessDeniedException>(() => updates.RequestUpdateAsync([DataSource.Discogs], false, CancellationToken.None));
        await Assert.ThrowsAsync<AccessDeniedException>(() => updates.CheckNowAsync(CancellationToken.None));
        await Assert.ThrowsAsync<AccessDeniedException>(() => database.GetAsync(CancellationToken.None));
        await Assert.ThrowsAsync<AccessDeniedException>(() => database.RunNowAsync(CancellationToken.None));
        Assert.Empty(_history.Enqueued);
    }

    [Fact]
    public async Task An_administrator_without_a_subject_is_refused()
    {
        await Assert.ThrowsAsync<AccessDeniedException>(() => Updates(new Caller(true, true, Subject: "")).CheckNowAsync(CancellationToken.None));
    }

    [Fact]
    public async Task The_status_compares_installed_with_published_and_estimates_the_sources_with_an_update()
    {
        _status.Installed.Add(new InstalledRelease(DataSource.MusicBrainz, "2026-12-02 00:22:34.348957+00 (schema 31)", Now.AddDays(-7)));
        _status.Installed.Add(new InstalledRelease(DataSource.Discogs, "20261201", Now.AddDays(-8)));
        _status.Installed.Add(new InstalledRelease(DataSource.Wikimedia, "snapshot", Now.AddDays(-31)));
        _status.Checks.Add(new SourceCheck(DataSource.MusicBrainz, "20261209-001502", 6L << 30, Now, Now, null));
        _status.Checks.Add(new SourceCheck(DataSource.Discogs, "20261201", 11L << 30, Now.AddDays(-1), Now, "source_unavailable"));
        _status.Probe = new DiskProbe(Now.AddMinutes(-1), 400L << 30, 1000L << 30, null, null, true, true);
        _history.Finished.AddRange([
            Job(JobKind.Download, DataSource.MusicBrainz, JobState.Succeeded, TimeSpan.FromMinutes(20)),
            Job(JobKind.Import, DataSource.MusicBrainz, JobState.Succeeded, TimeSpan.FromMinutes(10)),
            Job(JobKind.Download, DataSource.Wikimedia, JobState.Succeeded, TimeSpan.FromMinutes(5)),
            Job(JobKind.Import, DataSource.Wikimedia, JobState.Succeeded, TimeSpan.FromMinutes(1)),
            Job(JobKind.Maintenance, null, JobState.Succeeded, TimeSpan.FromMinutes(4)),
            Job(JobKind.UpdateCheck, null, JobState.Succeeded, TimeSpan.FromSeconds(3)),
        ]);
        _history.Schedule = new ScheduleState(UpdateSchedule.Name, Now.AddHours(20), Now.AddHours(-4));

        var status = await Updates().GetAsync(null, CancellationToken.None);

        var by = status.Sources.ToDictionary(s => s.Source);
        Assert.Equal([DataSource.MusicBrainz, DataSource.Wikimedia, DataSource.Discogs], status.Sources.Select(s => s.Source));
        Assert.Equal(UpdateAdvice.UpdateAvailable, by[DataSource.MusicBrainz].Advice);
        Assert.Equal(UpdateAdvice.UpdateAvailable, by[DataSource.Wikimedia].Advice); // fetched 31 days ago
        Assert.Equal(UpdateAdvice.UpToDate, by[DataSource.Discogs].Advice);
        Assert.Equal("source_unavailable", by[DataSource.Discogs].CheckError);
        Assert.Equal(new DateTimeOffset(2026, 12, 2, 0, 22, 34, TimeSpan.Zero), by[DataSource.MusicBrainz].InstalledReleasedAt);
        Assert.Equal(Now.AddDays(-31), by[DataSource.Wikimedia].InstalledReleasedAt);

        Assert.Equal([DataSource.MusicBrainz, DataSource.Wikimedia], status.Estimate.Sources);
        Assert.Equal((6L << 30) + DiskCheck.WikimediaSnapshotEstimate, status.Estimate.DownloadBytes);
        Assert.Equal(DiskCheck.Sum([DiskCheck.ForSource(DataSource.MusicBrainz, 6L << 30), DiskCheck.ForSource(DataSource.Wikimedia, DiskCheck.WikimediaSnapshotEstimate)]),
            status.Estimate.Demand);
        Assert.True(status.Estimate.Decision!.Allowed);
        Assert.Equal(TimeSpan.FromMinutes(40), status.Estimate.Duration);
        Assert.True(status.DiskFresh);
        Assert.Equal(Now, status.LastCheckAt);
        Assert.Equal(Now.AddHours(20), status.Schedule!.NextRunAt);
        Assert.False(status.ChainRunning);
        Assert.Empty(status.GuardFailures);
    }

    [Fact]
    public async Task Without_a_size_or_a_fresh_probe_or_history_the_estimate_says_what_it_does_not_know()
    {
        _status.Checks.Add(new SourceCheck(DataSource.Discogs, "20261201", 1L << 30, Now, Now, null));
        _status.Probe = new DiskProbe(Now.AddMinutes(-6), 1, 1, null, null, true, false);

        var unknownSize = await Updates().GetAsync([DataSource.MusicBrainz, DataSource.Discogs], CancellationToken.None);
        Assert.Equal((null, null, null), (unknownSize.Estimate.Demand, unknownSize.Estimate.DownloadBytes, unknownSize.Estimate.Decision));

        var stale = await Updates().GetAsync([DataSource.Discogs], CancellationToken.None);
        Assert.False(stale.DiskFresh);
        Assert.NotNull(stale.Estimate.Demand);
        Assert.Null(stale.Estimate.Decision); // a stale probe decides nothing
        Assert.Null(stale.Estimate.Duration); // no history

        _status.Probe = null;
        Assert.False((await Updates().GetAsync([DataSource.Discogs], CancellationToken.None)).DiskFresh);
        Assert.Empty((await Updates().GetAsync([], CancellationToken.None)).Estimate.Sources); // Discogs is not installed: no update to offer
    }

    [Fact]
    public async Task An_update_is_enqueued_as_one_audited_chain_with_maintenance_last()
    {
        _status.Checks.Add(new SourceCheck(DataSource.Discogs, "20261201", 1L << 30, Now, Now, null));
        _status.Probe = new DiskProbe(Now, 400L << 30, 1000L << 30, null, null, true, false);

        var result = await Updates().RequestUpdateAsync([DataSource.Discogs, DataSource.MusicBrainz], false, CancellationToken.None);

        Assert.Equal(UpdateRequestOutcome.Enqueued, result.Outcome);
        var (jobs, by, audit) = Assert.Single(_history.Enqueued);
        Assert.Equal(result.ChainId, _history.LastChain);
        Assert.Equal([(JobKind.Download, (DataSource?)DataSource.MusicBrainz), (JobKind.Import, DataSource.MusicBrainz), (JobKind.Download, DataSource.Discogs),
            (JobKind.Import, DataSource.Discogs), (JobKind.Maintenance, null)], jobs.Select(j => (j.Plan.Kind, j.Plan.Source)));
        Assert.All(jobs, j => Assert.Equal("{}", j.Payload));
        Assert.Equal("Admin", by);
        Assert.Equal((AuditAction.DataUpdateRequested, "sources:musicbrainz,discogs", (string?)null, Now), (audit.Action, audit.Target, audit.NewValue, audit.At));
    }

    [Fact]
    public async Task An_update_is_refused_while_busy_on_a_short_disk_and_for_a_guard_lift_without_a_refused_import()
    {
        _status.Checks.Add(new SourceCheck(DataSource.Discogs, "20261201", 10L << 30, Now, Now, null));
        _status.Probe = new DiskProbe(Now, 1L << 30, 1000L << 30, null, null, true, false);

        var shortDisk = await Updates().RequestUpdateAsync([DataSource.Discogs], false, CancellationToken.None);
        Assert.Equal((UpdateRequestOutcome.DiskShort, 1L << 30), (shortDisk.Outcome, shortDisk.Disk!.Free));

        Assert.Equal(UpdateRequestOutcome.OverrideNotAllowed,
            (await Updates().RequestUpdateAsync([DataSource.Discogs], true, CancellationToken.None)).Outcome);

        _status.Probe = _status.Probe with { DataFreeBytes = 500L << 30 };
        _queue.Recent.Add(Job(JobKind.Download, DataSource.MusicBrainz, JobState.Running, null));
        Assert.Equal(UpdateRequestOutcome.Busy, (await Updates().RequestUpdateAsync([DataSource.Discogs], false, CancellationToken.None)).Outcome);
        Assert.True((await Updates().GetAsync(null, CancellationToken.None)).ChainRunning);

        // Free again, but the queue refuses (another request won the race): busy.
        _queue.Recent.Clear();
        _history.Refuse = true;
        Assert.Equal(UpdateRequestOutcome.Busy, (await Updates().RequestUpdateAsync([DataSource.Discogs], false, CancellationToken.None)).Outcome);
        Assert.Empty(_history.Enqueued);
        await Assert.ThrowsAsync<ArgumentException>(() => Updates().RequestUpdateAsync([], false, CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentNullException>(() => Updates().RequestUpdateAsync(null!, false, CancellationToken.None));
    }

    [Fact]
    public async Task After_a_refused_import_the_guard_is_lifted_for_that_import_and_release_only_and_the_audit_names_both()
    {
        _status.Checks.Add(new SourceCheck(DataSource.Discogs, "20270101", 1L << 30, Now, Now, null));
        _status.Probe = new DiskProbe(Now, 400L << 30, 1000L << 30, null, null, true, false);
        _history.Finished.Add(Job(JobKind.Import, DataSource.Discogs, JobState.Failed, TimeSpan.FromMinutes(1)) with
        {
            ErrorCode = JobErrorCodes.DeleteGuard,
            Result = new ImportRefusal("20261201").ToJson(),
        });
        _history.Finished.Add(Job(JobKind.Import, DataSource.MusicBrainz, JobState.Failed, TimeSpan.FromMinutes(1)) with { ErrorCode = "import_failed" });

        var status = await Updates().GetAsync(null, CancellationToken.None);
        Assert.Equal([new RefusedImport(DataSource.Discogs, "20261201")], status.GuardFailures);
        Assert.Equal(("delete_guard", "import_failed"), (status.Sources.Single(s => s.Source == DataSource.Discogs).LastImportError,
            status.Sources.Single(s => s.Source == DataSource.MusicBrainz).LastImportError));
        Assert.Null(status.Sources.Single(s => s.Source == DataSource.Wikimedia).LastImportError);

        var result = await Updates().RequestUpdateAsync([DataSource.Discogs, DataSource.Wikimedia], true, CancellationToken.None);

        Assert.Equal(UpdateRequestOutcome.Enqueued, result.Outcome);
        var (jobs, _, audit) = Assert.Single(_history.Enqueued);
        // Bound to the refused release (20261201), not to the newest published one (20270101).
        Assert.Equal(["{}", "{}", "{}", """{"allowLargeDelete":true,"forVersion":"20261201"}""", "{}"], jobs.Select(j => j.Payload));
        Assert.Equal(JobKind.Import, jobs[3].Plan.Kind);
        Assert.Equal(DataSource.Discogs, jobs[3].Plan.Source);
        Assert.Equal(("sources:wikimedia,discogs", "allow-large-delete:discogs@20261201"), (audit.Target, audit.NewValue));
    }

    [Fact]
    public async Task A_refused_import_that_recorded_no_release_cannot_have_its_guard_lifted()
    {
        _status.Checks.Add(new SourceCheck(DataSource.Discogs, "20261201", 1L << 30, Now, Now, null));
        _status.Probe = new DiskProbe(Now, 400L << 30, 1000L << 30, null, null, true, false);
        _history.Finished.Add(Job(JobKind.Import, DataSource.Discogs, JobState.Failed, TimeSpan.FromMinutes(1)) with { ErrorCode = JobErrorCodes.DeleteGuard });

        Assert.Empty((await Updates().GetAsync(null, CancellationToken.None)).GuardFailures);
        Assert.Equal(UpdateRequestOutcome.OverrideNotAllowed,
            (await Updates().RequestUpdateAsync([DataSource.Discogs], true, CancellationToken.None)).Outcome);
    }

    [Fact]
    public async Task An_installed_release_this_rule_cannot_date_is_unknown_and_never_offered_as_a_first_install()
    {
        _status.Installed.Add(new InstalledRelease(DataSource.MusicBrainz, "a dump name nobody knows", Now.AddDays(-3)));
        _status.Checks.Add(new SourceCheck(DataSource.MusicBrainz, "20261205-002220", 6L << 30, Now, Now, null));

        var status = await Updates().GetAsync(null, CancellationToken.None);

        var musicBrainz = status.Sources.Single(s => s.Source == DataSource.MusicBrainz);
        Assert.Equal((UpdateAdvice.Unknown, "a dump name nobody knows", (DateTimeOffset?)null), (musicBrainz.Advice, musicBrainz.InstalledVersion, musicBrainz.InstalledReleasedAt));
        Assert.Equal(UpdateAdvice.NotInstalled, status.Sources.Single(s => s.Source == DataSource.Discogs).Advice);
    }

    [Fact]
    public async Task Check_now_and_maintenance_now_enqueue_one_audited_job_and_report_a_refusal_as_null()
    {
        Assert.NotNull(await Updates().CheckNowAsync(CancellationToken.None));
        Assert.NotNull(await Database().RunNowAsync(CancellationToken.None));
        Assert.Equal([(JobKind.UpdateCheck, AuditAction.UpdateCheckRequested, "update-check"), (JobKind.Maintenance, AuditAction.MaintenanceRequested, "maintenance")],
            _history.Enqueued.Select(e => (Assert.Single(e.Jobs).Plan.Kind, e.Audit.Action, e.Audit.Target)));

        _history.Refuse = true;
        Assert.Null(await Updates().CheckNowAsync(CancellationToken.None));
        Assert.Null(await Database().RunNowAsync(CancellationToken.None));
    }

    [Fact]
    public async Task The_database_card_shows_size_disk_and_the_last_maintenance_with_its_report()
    {
        _status.DatabaseBytes = 15L << 30;
        _status.Probe = new DiskProbe(Now.AddMinutes(-2), 10, 20, 30, 40, false, true);
        var report = new MaintenanceReport(MaintenanceRules.Version, 30, 64L << 20, [], 12, 40, [], [], 1234, null, null);
        _history.Finished.Add(Job(JobKind.Maintenance, null, JobState.Succeeded, TimeSpan.FromSeconds(1)) with { Result = report.ToJson() });
        _queue.Recent.Add(Job(JobKind.UpdateCheck, null, JobState.Queued, null));

        var status = await Database().GetAsync(CancellationToken.None);

        Assert.Equal((15L << 30, true, true), (status.DatabaseBytes, status.DiskFresh, status.ChainRunning));
        Assert.Equal(report.ToJson(), status.Report!.ToJson());
        Assert.Equal(JobKind.Maintenance, status.LastMaintenance!.Kind);

        _history.Finished.Clear();
        _status.Probe = null;
        var empty = await Database().GetAsync(CancellationToken.None);
        Assert.Equal((null, null, false), (empty.LastMaintenance, empty.Report, empty.DiskFresh));
    }

    [Fact]
    public async Task The_schedule_probes_once_a_minute_and_after_a_job_and_enqueues_with_jitter_within_the_hour()
    {
        var disks = new Disks();
        var schedule = new WorkerSchedule(_history, _status, disks, new FixedRandom(1800), _time, NullLogger<WorkerSchedule>.Instance);

        _history.Outcome = ScheduledEnqueue.Enqueued;
        await schedule.RunDueAsync("w1", CancellationToken.None);
        _history.Outcome = ScheduledEnqueue.Busy;
        await schedule.RunDueAsync("w1", CancellationToken.None);
        Assert.Equal(1, disks.Calls); // a minute has not passed
        await schedule.ProbeIfDueAsync("w1", CancellationToken.None, force: true);
        Assert.Equal(2, disks.Calls);
        _time.Advance(TimeSpan.FromMinutes(1));
        _history.Outcome = ScheduledEnqueue.NotDue;
        await schedule.RunDueAsync("w1", CancellationToken.None);
        Assert.Equal(3, disks.Calls);
        Assert.Equal(("w1", Now.AddMinutes(1)), (_status.ProbeWorker, _status.Probe!.ProbedAt));

        Assert.All(_history.DueCalls, c => Assert.Equal((UpdateSchedule.Name, WorkerSchedule.ScheduledBy, TimeSpan.FromHours(24.5), UpdateSchedule.RetryWhenBusy,
            JobKind.UpdateCheck), (c.Schedule, c.RequestedBy, c.Interval, c.Retry, c.Job.Plan.Kind)));
        Assert.Equal(3, _history.DueCalls.Count);
    }

    [Fact]
    public void A_maintenance_report_round_trips_and_unreadable_input_is_null()
    {
        var report = new MaintenanceReport(MaintenanceRules.Version, 30, 64L << 20, ["catalog.ix_ccnew"], 3, 7,
            [new RebuiltIndex("catalog.ix", 100, 40, 60)], [new SkippedIndex("catalog.iy", 100, 70, "disk_space")], 9, 1, 2)
        {
            Warnings = [new MaintenanceWarning(MaintenanceWarningCodes.SuspectIndexName, "catalog.iz_ccnew")],
        };

        Assert.Equal(report.ToJson(), MaintenanceReport.FromJson(report.ToJson())!.ToJson());
        Assert.Null(MaintenanceReport.FromJson(null));
        Assert.Null(MaintenanceReport.FromJson(""));
        Assert.Null(MaintenanceReport.FromJson("{not json"));
        Assert.Null(MaintenanceReport.FromJson("""{"downloaded":true}"""));
        // A report stored before warnings existed reads with none.
        Assert.Empty(MaintenanceReport.FromJson("""{"rule":"maintenance-v1","droppedLeftovers":[],"rebuilt":[],"skipped":[]}""")!.Warnings);
        Assert.Equal(("suspect_index_name", "database_disk_unknown"), (MaintenanceWarningCodes.SuspectIndexName, MaintenanceWarningCodes.DatabaseDiskUnknown));
    }

    // "Administrator" in these tests is whoever holds the two rights of this card: the Data manager role (rule rights-matrix-v1).
    private DataUpdateService Updates(Caller? caller = null) =>
        new(_queue, _history, _status, Access(caller ?? new Caller(true, true)), new Ids(), _time);

    private DatabaseStatusService Database(Caller? caller = null) =>
        new(_queue, _history, _status, Access(caller ?? new Caller(true, true)), new Ids(), _time);

    private static TestAccess Access(Caller caller) => TestAccess.Of(caller, caller.IsAdministrator ? AccessRole.DataManager : AccessRole.User);

    private static JobRecord Job(JobKind kind, DataSource? source, JobState state, TimeSpan? took) => new(
        Guid.NewGuid(), Guid.NewGuid(), 0, kind, source, state, null, [], 0, null, 0, 1, null, "t", Now.AddHours(-1),
        took is null ? null : Now - took, took is null ? null : Now, null, null, "{}", null);

    private sealed record Caller(bool IsAuthenticated, bool IsAdministrator, string? Subject = "subject-1") : ICurrentUser
    {
        public string? Name => "Admin";

        public string? Issuer => "https://issuer";
    }

    private sealed class Ids : IIdGenerator
    {
        public Guid NewId() => Guid.NewGuid();
    }

    private sealed class FixedRandom(int value) : IRandomSource, IRandom
    {
        public IRandom Create(long seed) => this;

        public int NextIndex(int maxExclusive) => value;
    }

    private sealed class Disks : IWorkerDiskProbe
    {
        public int Calls { get; private set; }

        public DiskProbe Probe(DateTimeOffset at)
        {
            Calls++;
            return new DiskProbe(at, 1, 2, null, null, true, false);
        }
    }

    private sealed class Status : IOpsStatusStore
    {
        public List<SourceCheck> Checks { get; } = [];

        public List<InstalledRelease> Installed { get; } = [];

        public DiskProbe? Probe { get; set; }

        public string? ProbeWorker { get; private set; }

        public long DatabaseBytes { get; set; }

        public Task SaveSourceCheckAsync(SourceCheck check, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<SourceCheck>> GetSourceChecksAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<SourceCheck>>(Checks);

        public Task<IReadOnlyList<InstalledRelease>> GetInstalledAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<InstalledRelease>>(Installed);

        public Task SaveDiskProbeAsync(DiskProbe probe, string workerId, CancellationToken cancellationToken)
        {
            (Probe, ProbeWorker) = (probe, workerId);
            return Task.CompletedTask;
        }

        public Task<DiskProbe?> GetDiskProbeAsync(CancellationToken cancellationToken) => Task.FromResult(Probe);

        public Task<long> GetDatabaseBytesAsync(CancellationToken cancellationToken) => Task.FromResult(DatabaseBytes);
    }

    private sealed class History : IJobHistory
    {
        public List<(IReadOnlyList<NewJob> Jobs, string RequestedBy, AuditEntry Audit)> Enqueued { get; } = [];

        public List<(string Schedule, NewJob Job, string RequestedBy, TimeSpan Interval, TimeSpan Retry)> DueCalls { get; } = [];

        public List<JobRecord> Finished { get; } = [];

        public ScheduleState? Schedule { get; set; }

        public bool Refuse { get; set; }

        public ScheduledEnqueue Outcome { get; set; }

        public Guid? LastChain { get; private set; }

        public Task<Guid?> EnqueueAuditedChainAsync(IReadOnlyList<NewJob> jobs, string requestedBy, AuditEntry audit, CancellationToken cancellationToken)
        {
            if (Refuse) return Task.FromResult<Guid?>(null);
            Enqueued.Add((jobs, requestedBy, audit));
            LastChain = Guid.NewGuid();
            return Task.FromResult(LastChain);
        }

        public Task<ScheduledEnqueue> EnqueueIfDueAsync(string schedule, NewJob job, string requestedBy, TimeSpan interval, TimeSpan retry,
            CancellationToken cancellationToken)
        {
            DueCalls.Add((schedule, job, requestedBy, interval, retry));
            return Task.FromResult(Outcome);
        }

        public Task<ScheduleState?> GetScheduleAsync(string schedule, CancellationToken cancellationToken) => Task.FromResult(Schedule);

        public Task<IReadOnlyList<JobRecord>> LatestFinishedAsync(bool succeededOnly, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<JobRecord>>([.. Finished.Where(j => !succeededOnly || j.State == JobState.Succeeded)]);
    }

    private sealed class Queue : IJobQueue
    {
        public List<JobRecord> Recent { get; } = [];

        // C-L1: the admin cards ask for the data lane's latest chain; a window over every chain let the setup screen's probes hide it.
        public Task<IReadOnlyList<JobRecord>> ListRecentAsync(int chains, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<JobRecord>> ListRecentInLaneAsync(int chains, JobLane lane, CancellationToken cancellationToken)
        {
            Assert.Equal((1, JobLane.Data), (chains, lane));
            return Task.FromResult<IReadOnlyList<JobRecord>>(Recent);
        }

        public Task<IReadOnlyList<JobRecord>> ListUnfinishedAsync(JobLane lane, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<int> WipeWaitingSecretsAsync(DateTimeOffset queuedBefore, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Guid?> EnqueueChainAsync(IReadOnlyList<NewJob> jobs, string requestedBy, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IJobLease?> ClaimAsync(string workerId, TimeSpan lease, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IJobLease?> ClaimInLaneAsync(string workerId, TimeSpan lease, JobLane lane, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<Guid?> EnqueueControlAsync(NewJob job, string requestedBy, AuditEntry? audit, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<JobRecord?> GetLatestAsync(JobKind kind, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<int> ApplyCancelRequestsAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<CancelRequest> RequestCancelAsync(Guid jobId, AuditEntry audit, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<int> PruneFinishedAsync(DateTimeOffset olderThan, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<JobRecord?> GetAsync(Guid jobId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<JobRecord>> GetChainAsync(Guid chainId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<JobLogLine>> GetLogAsync(Guid jobId, int lines, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
