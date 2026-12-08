using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Sonstellation.Application.Access;
using Sonstellation.Application.Ops;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Access;
using Sonstellation.Domain.Admin;
using Sonstellation.Domain.Ops;

namespace Sonstellation.Application.Tests;

/// <summary>ADR 0018: how a run ends — succeeded, failed with a code, cancelled by an administrator, released on shutdown, or abandoned after a lost lease.</summary>
public sealed class JobProcessorTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero));

    [Fact]
    public async Task Nothing_to_do_returns_false_after_applying_cancel_requests()
    {
        var queue = new FakeQueue(null);

        Assert.False(await Processor(queue).RunNextAsync("w1", CancellationToken.None));
        Assert.Equal(1, queue.CancelSweeps);
    }

    [Theory]
    [InlineData(JobLane.Data)]
    [InlineData(JobLane.Control)]
    public async Task A_lane_loop_claims_only_its_own_lane(JobLane lane)
    {
        var queue = new FakeQueue(null);

        Assert.False(await Processor(queue).RunNextAsync("w1", lane, CancellationToken.None));

        Assert.Equal([lane], queue.ClaimedLanes);
        Assert.Equal(1, queue.CancelSweeps);
    }

    [Fact]
    public async Task A_run_that_returns_succeeds_and_releases_the_job_lock()
    {
        var lease = new FakeLease(Job(JobKind.Download));
        var queue = new FakeQueue(lease);

        Assert.True(await Processor(queue, new Runner(JobKind.Download, (_, _) => Task.CompletedTask)).RunNextAsync("w1", CancellationToken.None));

        Assert.Equal(JobOutcome.Succeeded, lease.Outcome);
        Assert.True(lease.Disposed);
    }

    [Fact]
    public async Task A_job_failure_ends_failed_with_its_code_and_message_in_the_job_log()
    {
        var lease = new FakeLease(Job(JobKind.Download));
        var runner = new Runner(JobKind.Download, (_, _) => throw new JobFailedException(JobErrorCodes.ChecksumMismatch, "bad hash"));

        await Processor(new FakeQueue(lease), runner).RunNextAsync("w1", CancellationToken.None);

        Assert.Equal(JobOutcome.Failed(JobErrorCodes.ChecksumMismatch), lease.Outcome);
        Assert.Contains((JobLogLevel.Error, "bad hash"), lease.Log);
    }

    [Fact]
    public async Task An_unexpected_exception_ends_failed_without_its_message()
    {
        var lease = new FakeLease(Job(JobKind.Import));
        var runner = new Runner(JobKind.Import, (_, _) => throw new InvalidOperationException("secret path /x"));

        await Processor(new FakeQueue(lease), runner).RunNextAsync("w1", CancellationToken.None);

        Assert.Equal(JobOutcome.Failed(JobErrorCodes.Unexpected), lease.Outcome);
        Assert.DoesNotContain(lease.Log, l => l.Message.Contains("secret", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_kind_without_runner_fails()
    {
        var lease = new FakeLease(Job(JobKind.Maintenance));

        await Processor(new FakeQueue(lease)).RunNextAsync("w1", CancellationToken.None);

        Assert.Equal(JobOutcome.Failed(JobErrorCodes.Unexpected), lease.Outcome);
    }

    [Fact]
    public async Task A_cancel_request_seen_by_the_heartbeat_stops_the_runner_and_ends_cancelled()
    {
        var lease = new FakeLease(Job(JobKind.Download)) { NextHeartbeat = LeaseStatus.CancelRequested };
        var runner = new Runner(JobKind.Download, BlockUntilCancelled);

        var run = Processor(new FakeQueue(lease), runner).RunNextAsync("w1", CancellationToken.None);
        await runner.Started.Task;
        _time.Advance(JobProcessorOptions.Default.HeartbeatInterval);
        await run;

        Assert.Equal(JobOutcome.Cancelled(JobErrorCodes.CancelledByAdmin), lease.Outcome);
        Assert.Equal(1, lease.Heartbeats);
    }

    [Fact]
    public async Task Heartbeats_keep_going_while_the_lease_is_held()
    {
        var lease = new FakeLease(Job(JobKind.Download));
        var runner = new Runner(JobKind.Download, BlockUntilCancelled);
        using var stop = new CancellationTokenSource();

        var run = Processor(new FakeQueue(lease), runner).RunNextAsync("w1", stop.Token);
        await runner.Started.Task;
        for (var i = 1; i <= 3; i++)
        {
            _time.Advance(JobProcessorOptions.Default.HeartbeatInterval);
            await WaitUntil(() => lease.Heartbeats == i);
        }

        await stop.CancelAsync();
        await run;

        Assert.Equal(3, lease.Heartbeats);
        Assert.True(lease.Released);
        Assert.Null(lease.Outcome);
    }

    [Fact]
    public async Task A_lost_lease_stops_the_runner_without_writing_an_outcome()
    {
        var lease = new FakeLease(Job(JobKind.Download)) { NextHeartbeat = LeaseStatus.Lost };
        var runner = new Runner(JobKind.Download, BlockUntilCancelled);

        var run = Processor(new FakeQueue(lease), runner).RunNextAsync("w1", CancellationToken.None);
        await runner.Started.Task;
        _time.Advance(JobProcessorOptions.Default.HeartbeatInterval);
        await run;

        Assert.Null(lease.Outcome);
        Assert.False(lease.Released);
        Assert.True(lease.Disposed);
    }

    [Fact]
    public async Task A_heartbeat_that_fails_once_keeps_the_run_going_and_it_succeeds()
    {
        var lease = new FakeLease(Job(JobKind.Download)) { HeartbeatFailures = 1 };
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runner = new Runner(JobKind.Download, async (_, ct) => await finish.Task.WaitAsync(ct));

        var run = Processor(new FakeQueue(lease), runner).RunNextAsync("w1", CancellationToken.None);
        await runner.Started.Task;
        for (var i = 1; i <= 2; i++)
        {
            _time.Advance(JobProcessorOptions.Default.HeartbeatInterval);
            await WaitUntil(() => lease.Heartbeats == i);
        }

        finish.SetResult();
        await run;

        Assert.Equal(JobOutcome.Succeeded, lease.Outcome);
    }

    [Fact]
    public async Task Heartbeats_that_keep_failing_for_longer_than_the_lease_cancel_the_work_without_an_outcome()
    {
        var lease = new FakeLease(Job(JobKind.Download)) { HeartbeatFailures = int.MaxValue };
        var runner = new Runner(JobKind.Download, BlockUntilCancelled);

        var run = Processor(new FakeQueue(lease), runner).RunNextAsync("w1", CancellationToken.None);
        await runner.Started.Task;
        // The first failure at 20 s; still failing 60 s (one lease) later, at 80 s, the run counts the lease as lost.
        for (var i = 1; i <= 3; i++)
        {
            _time.Advance(JobProcessorOptions.Default.HeartbeatInterval);
            await WaitUntil(() => lease.Heartbeats == i);
        }

        Assert.False(run.IsCompleted);
        _time.Advance(JobProcessorOptions.Default.HeartbeatInterval);
        await run.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(4, lease.Heartbeats);
        Assert.Null(lease.Outcome);
        Assert.False(lease.Released);
        Assert.True(lease.Disposed);
    }

    [Fact]
    public async Task A_runner_that_meets_a_lost_lease_ends_quietly()
    {
        var lease = new FakeLease(Job(JobKind.Download));

        await Processor(new FakeQueue(lease), new Runner(JobKind.Download, (l, _) => throw new LeaseLostException(l.Job.Id)))
            .RunNextAsync("w1", CancellationToken.None);

        Assert.Null(lease.Outcome);
    }

    [Fact]
    public async Task A_failure_whose_write_meets_a_lost_lease_is_not_thrown()
    {
        var lease = new FakeLease(Job(JobKind.Download)) { LoseOnComplete = true };

        await Processor(new FakeQueue(lease), new Runner(JobKind.Download, (_, _) => throw new JobFailedException("x", "y")))
            .RunNextAsync("w1", CancellationToken.None);

        Assert.Null(lease.Outcome);
    }

    [Fact]
    public async Task A_shutdown_releases_the_job_for_the_next_worker()
    {
        var lease = new FakeLease(Job(JobKind.Import));
        var runner = new Runner(JobKind.Import, BlockUntilCancelled);
        using var stop = new CancellationTokenSource();

        var run = Processor(new FakeQueue(lease), runner).RunNextAsync("w1", stop.Token);
        await runner.Started.Task;
        await stop.CancelAsync();
        await run;

        Assert.True(lease.Released);
        Assert.Null(lease.Outcome);
        Assert.Contains(lease.Log, l => l.Level == JobLogLevel.Warning);
    }

    [Fact]
    public async Task Clean_up_runs_while_the_job_is_held_before_success_failure_or_an_admin_cancel_and_never_changes_the_outcome()
    {
        var succeeded = new FakeLease(Job(JobKind.Import));
        var failed = new FakeLease(Job(JobKind.Download));
        var cleanup = new Cleanup { Throw = true };

        await Processor(new FakeQueue(succeeded), [cleanup], new Runner(JobKind.Import, (_, _) => Task.CompletedTask)).RunNextAsync("w", CancellationToken.None);
        await Processor(new FakeQueue(failed), [cleanup], new Runner(JobKind.Download, (_, _) => throw new JobFailedException("x", "y")))
            .RunNextAsync("w", CancellationToken.None);

        Assert.Equal([(succeeded.Job.Id, JobState.Succeeded), (failed.Job.Id, JobState.Failed)], cleanup.Calls);
        Assert.Equal(JobOutcome.Succeeded, succeeded.Outcome);
        Assert.Equal(JobOutcome.Failed("x"), failed.Outcome);
    }

    [Fact]
    public async Task Clean_up_does_not_run_on_a_shutdown_release_or_a_lost_lease()
    {
        var released = new FakeLease(Job(JobKind.Download));
        var lost = new FakeLease(Job(JobKind.Download)) { NextHeartbeat = LeaseStatus.Lost };
        var cleanup = new Cleanup();
        var runner = new Runner(JobKind.Download, BlockUntilCancelled);
        using var stop = new CancellationTokenSource();

        var run = Processor(new FakeQueue(released), [cleanup], runner).RunNextAsync("w", stop.Token);
        await runner.Started.Task;
        await stop.CancelAsync();
        await run;
        var second = new Runner(JobKind.Download, BlockUntilCancelled);
        var lostRun = Processor(new FakeQueue(lost), [cleanup], second).RunNextAsync("w", CancellationToken.None);
        await second.Started.Task;
        _time.Advance(JobProcessorOptions.Default.HeartbeatInterval);
        await lostRun;

        Assert.Empty(cleanup.Calls);
        Assert.True(released.Released);
    }

    [Fact]
    public async Task A_clean_up_that_meets_a_lost_lease_stops_and_the_run_ends_quietly()
    {
        var lease = new FakeLease(Job(JobKind.Download)) { LoseOnComplete = true };
        var cleanup = new Cleanup { LoseLease = true };
        var later = new Cleanup();

        await Processor(new FakeQueue(lease), [cleanup, later], new Runner(JobKind.Download, (_, _) => Task.CompletedTask))
            .RunNextAsync("w", CancellationToken.None);

        Assert.Single(cleanup.Calls);
        Assert.Empty(later.Calls);
        Assert.Null(lease.Outcome);
    }

    [Fact]
    public async Task Housekeeping_prunes_jobs_older_than_ninety_days_at_most_once_a_day()
    {
        var queue = new FakeQueue(null);
        var housekeeping = new JobHousekeeping(queue, _time, NullLogger<JobHousekeeping>.Instance);

        Assert.True(await housekeeping.RunIfDueAsync(CancellationToken.None));
        _time.Advance(TimeSpan.FromHours(23));
        Assert.False(await housekeeping.RunIfDueAsync(CancellationToken.None));
        _time.Advance(TimeSpan.FromHours(1));
        Assert.True(await housekeeping.RunIfDueAsync(CancellationToken.None));

        var start = new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);
        Assert.Equal([start.AddDays(-90), start.AddDays(1).AddDays(-90)], queue.Pruned);
    }

    [Fact]
    public async Task Job_service_requires_an_administrator()
    {
        var queue = new FakeQueue(null);
        var anonymous = Service(queue, new Caller(false, false));
        var user = Service(queue, new Caller(true, false));

        await Assert.ThrowsAsync<AccessDeniedException>(() => anonymous.ListAsync(5, CancellationToken.None));
        await Assert.ThrowsAsync<AccessDeniedException>(() => user.GetAsync(Guid.Empty, CancellationToken.None));
        await Assert.ThrowsAsync<AccessDeniedException>(() => user.CancelAsync(Guid.Empty, CancellationToken.None));
        await Assert.ThrowsAsync<AccessDeniedException>(() => user.EnqueueImportChainAsync([DataSource.Discogs], CancellationToken.None));
        Assert.Empty(queue.Enqueued);
        Assert.Empty(queue.CancelAudits);
    }

    [Fact]
    public async Task Job_service_enqueues_the_chain_in_rule_order_as_the_admin()
    {
        var queue = new FakeQueue(null);
        var service = Service(queue, new Caller(true, true, "maintainer"));

        Assert.NotNull(await service.EnqueueImportChainAsync([DataSource.Discogs, DataSource.MusicBrainz], CancellationToken.None));

        var (jobs, by) = Assert.Single(queue.Enqueued);
        Assert.Equal("maintainer", by);
        Assert.Equal(JobChain.Plan([DataSource.MusicBrainz, DataSource.Discogs]), jobs.Select(j => j.Plan));
        Assert.All(jobs, j => Assert.Equal("{}", j.Payload));
        await Assert.ThrowsAsync<ArgumentException>(() => service.EnqueueImportChainAsync([], CancellationToken.None));
    }

    [Fact]
    public void A_guard_lift_travels_with_the_release_it_is_for_and_a_refusal_records_its_release()
    {
        var payload = new JobPayload(AllowLargeDelete: true, ForVersion: "20261201");
        Assert.Equal("""{"allowLargeDelete":true,"forVersion":"20261201"}""", payload.ToJson());
        Assert.Equal(payload, JobPayload.FromJson(payload.ToJson()));
        Assert.Null(JobPayload.FromJson("""{"allowLargeDelete":true}""").ForVersion);

        Assert.Equal("""{"refusedVersion":"20261201"}""", new ImportRefusal("20261201").ToJson());
        Assert.Equal("20261201", ImportRefusal.FromJson("""{"refusedVersion":"20261201"}""")!.RefusedVersion);
        Assert.Null(ImportRefusal.FromJson(null));
        Assert.Null(ImportRefusal.FromJson(""));
        Assert.Null(ImportRefusal.FromJson("{not json"));
        Assert.Null(ImportRefusal.FromJson("""{"version":"x"}"""));
        Assert.Null(ImportRefusal.FromJson("""{"refusedVersion":""}"""));
    }

    [Fact]
    public async Task A_cancel_request_is_audited_with_who_when_and_the_job_but_no_payload()
    {
        var job = Job(JobKind.Import);
        var queue = new FakeQueue(null) { Stored = job };
        var jobId = job.Id;
        var auditId = Guid.NewGuid();

        await new JobService(queue, TestAccess.Of(new Caller(true, true, "maintainer"), AccessRole.DataManager), new Ids(() => auditId), _time)
            .CancelAsync(jobId, CancellationToken.None);

        var audit = Assert.Single(queue.CancelAudits);
        Assert.Equal(new AuditEntry(auditId, _time.GetUtcNow(), new Actor("subject-1", "maintainer"), AuditAction.JobCancelRequested, $"job:{jobId}", null, null),
            audit.Audit);
        Assert.Equal(jobId, audit.JobId);
    }

    [Fact]
    public async Task Job_service_clamps_the_list_reads_the_detail_and_names_the_subject_without_a_name()
    {
        var job = Job(JobKind.Download);
        var queue = new FakeQueue(null) { Stored = job };
        var service = Service(queue, new Caller(true, true, null));

        await service.ListAsync(500, CancellationToken.None);
        var detail = await service.GetAsync(job.Id, CancellationToken.None);
        await service.EnqueueImportChainAsync([DataSource.Wikimedia], CancellationToken.None);

        Assert.Equal(JobService.MaxChains, queue.ListedChains);
        Assert.Equal(job, detail!.Job);
        Assert.Null(await service.GetAsync(Guid.NewGuid(), CancellationToken.None));
        Assert.Equal(CancelRequest.Requested, await service.CancelAsync(job.Id, CancellationToken.None));
        Assert.Equal("subject-1", queue.Enqueued[0].By);
        Assert.Equal(JobLane.Data, queue.ListedLane);
    }

    /// <summary>Slice 4.9: the control lane holds the setup's and the invitations' jobs — who asked for an account, and when.</summary>
    [Theory]
    [InlineData(JobKind.InviteAccount)]
    [InlineData(JobKind.FirstAdmin)]
    [InlineData(JobKind.Probe)]
    public async Task A_data_manager_neither_sees_nor_cancels_a_job_of_the_control_lane_an_administrator_does(JobKind kind)
    {
        var job = Job(kind);
        var queue = new FakeQueue(null) { Stored = job };
        var manager = new JobService(queue, TestAccess.Of(new Caller(true, true), AccessRole.DataManager), new Ids(Guid.NewGuid), _time);
        var administrator = new JobService(queue, TestAccess.Of(new Caller(true, true), AccessRole.Administrator), new Ids(Guid.NewGuid), _time);

        Assert.Null(await manager.GetAsync(job.Id, CancellationToken.None));
        Assert.Equal(CancelRequest.NotFound, await manager.CancelAsync(job.Id, CancellationToken.None));
        Assert.Empty(queue.CancelAudits);

        Assert.Equal(job, (await administrator.GetAsync(job.Id, CancellationToken.None))!.Job);
        Assert.Equal(CancelRequest.Requested, await administrator.CancelAsync(job.Id, CancellationToken.None));
        await administrator.ListAsync(3, CancellationToken.None);
        Assert.Null(queue.ListedLane);
    }

    [Fact]
    public void Payload_round_trips_without_a_path_by_default()
    {
        Assert.Equal("{}", new JobPayload().ToJson());
        Assert.Equal("musicbrainz/x", JobPayload.FromJson(new JobPayload("musicbrainz/x").ToJson()).Path);
        Assert.Null(JobPayload.FromJson("null").Path);
        Assert.Null(JobPayload.FromJson("{}").AllowLargeDelete);
    }

    private JobProcessor Processor(FakeQueue queue, params IJobRunner[] runners) =>
        new(queue, runners, JobProcessorOptions.Default, _time, NullLogger<JobProcessor>.Instance);

    private JobProcessor Processor(FakeQueue queue, IJobCleanup[] cleanups, params IJobRunner[] runners) =>
        new(queue, runners, JobProcessorOptions.Default, _time, NullLogger<JobProcessor>.Instance, cleanups);

    private JobService Service(FakeQueue queue, Caller caller) =>
        new(queue, TestAccess.Of(caller, caller.IsAdministrator ? AccessRole.DataManager : AccessRole.User), new Ids(Guid.NewGuid), _time);

    private static async Task BlockUntilCancelled(IJobLease lease, CancellationToken cancellationToken) =>
        await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);

    private static async Task WaitUntil(Func<bool> condition)
    {
        for (var i = 0; i < 500 && !condition(); i++) await Task.Delay(10);
        Assert.True(condition());
    }

    private static JobRecord Job(JobKind kind) => new(Guid.NewGuid(), Guid.NewGuid(), 0, kind, kind == JobKind.Maintenance ? null : DataSource.MusicBrainz,
        JobState.Running, null, [], 0, null, 0, 1, null, "maintainer", DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, null, null, null, "{}", null);

    private sealed class Runner(JobKind kind, Func<IJobLease, CancellationToken, Task> run) : IJobRunner
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public JobKind Kind => kind;

        public Task RunAsync(IJobLease lease, CancellationToken cancellationToken)
        {
            Started.TrySetResult();
            return run(lease, cancellationToken);
        }
    }

    private sealed class Cleanup : IJobCleanup
    {
        public bool Throw { get; init; }

        public bool LoseLease { get; init; }

        public List<(Guid Job, JobState State)> Calls { get; } = [];

        public Task BeforeEndAsync(IJobLease lease, JobOutcome outcome, CancellationToken cancellationToken)
        {
            Calls.Add((lease.Job.Id, outcome.State));
            if (LoseLease) throw new LeaseLostException(lease.Job.Id);
            return Throw ? throw new IOException("disk gone") : Task.CompletedTask;
        }
    }

    private sealed class Ids(Func<Guid> next) : IIdGenerator
    {
        public Guid NewId() => next();
    }

    private sealed record Caller(bool IsAuthenticated, bool IsAdministrator, string? Name = "admin") : ICurrentUser
    {
        public string? Subject => "subject-1";

        public string? Issuer => "https://issuer";
    }

    private sealed class FakeLease(JobRecord job) : IJobLease
    {
        public JobRecord Job { get; } = job;

        public LeaseStatus NextHeartbeat { get; init; } = LeaseStatus.Held;

        public bool LoseOnComplete { get; init; }

        public int Heartbeats { get; private set; }

        public JobOutcome? Outcome { get; private set; }

        public bool Released { get; private set; }

        public bool Disposed { get; private set; }

        public List<(JobLogLevel Level, string Message)> Log { get; } = [];

        /// <summary>How many heartbeats throw a transient database error before they work again.</summary>
        public int HeartbeatFailures { get; init; }

        public Task<LeaseStatus> HeartbeatAsync(CancellationToken cancellationToken)
        {
            Heartbeats++;
            return Heartbeats <= HeartbeatFailures
                ? Task.FromException<LeaseStatus>(new TimeoutException("database unreachable"))
                : Task.FromResult(NextHeartbeat);
        }

        public Task ReportAsync(JobProgress progress, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<byte[]?> ReadEncryptedPayloadAsync(CancellationToken cancellationToken) => Task.FromResult<byte[]?>(null);

        public Task StepDoneAsync(string stepName, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task SetResultAsync(string result, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task LogAsync(JobLogLevel level, string message, CancellationToken cancellationToken)
        {
            Log.Add((level, message));
            return Task.CompletedTask;
        }

        public Task CompleteAsync(JobOutcome outcome, CancellationToken cancellationToken)
        {
            if (LoseOnComplete) throw new LeaseLostException(Job.Id);
            Outcome = outcome;
            return Task.CompletedTask;
        }

        public Task ReleaseAsync(CancellationToken cancellationToken)
        {
            Released = true;
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync()
        {
            Disposed = true;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class FakeQueue(IJobLease? lease) : IJobQueue
    {
        public int CancelSweeps { get; private set; }

        public int ListedChains { get; private set; }

        public JobRecord? Stored { get; init; }

        public List<(IReadOnlyList<NewJob> Jobs, string By)> Enqueued { get; } = [];

        public Task<Guid?> EnqueueChainAsync(IReadOnlyList<NewJob> jobs, string requestedBy, CancellationToken cancellationToken)
        {
            Enqueued.Add((jobs, requestedBy));
            return Task.FromResult<Guid?>(Guid.NewGuid());
        }

        public Task<IJobLease?> ClaimAsync(string workerId, TimeSpan lease1, CancellationToken cancellationToken) => Task.FromResult(lease);

        public List<JobLane> ClaimedLanes { get; } = [];

        public Task<IJobLease?> ClaimInLaneAsync(string workerId, TimeSpan lease1, JobLane lane, CancellationToken cancellationToken)
        {
            ClaimedLanes.Add(lane);
            return Task.FromResult(lease);
        }

        public Task<Guid?> EnqueueControlAsync(NewJob job, string requestedBy, AuditEntry? audit, CancellationToken cancellationToken) =>
            Task.FromResult<Guid?>(Guid.NewGuid());

        public Task<int> WipeWaitingSecretsAsync(DateTimeOffset queuedBefore, CancellationToken cancellationToken) => Task.FromResult(0);

        public Task<IReadOnlyList<JobRecord>> ListUnfinishedAsync(JobLane lane, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<JobRecord>>([]);

        public JobLane? ListedLane { get; private set; }

        public Task<IReadOnlyList<JobRecord>> ListRecentInLaneAsync(int chains, JobLane lane, CancellationToken cancellationToken)
        {
            (ListedChains, ListedLane) = (chains, lane);
            return Task.FromResult<IReadOnlyList<JobRecord>>([]);
        }

        public Task<JobRecord?> GetLatestAsync(JobKind kind, CancellationToken cancellationToken) => Task.FromResult<JobRecord?>(null);

        public Task<int> ApplyCancelRequestsAsync(CancellationToken cancellationToken)
        {
            CancelSweeps++;
            return Task.FromResult(0);
        }

        public List<(Guid JobId, AuditEntry Audit)> CancelAudits { get; } = [];

        public List<DateTimeOffset> Pruned { get; } = [];

        public Task<CancelRequest> RequestCancelAsync(Guid jobId, AuditEntry audit, CancellationToken cancellationToken)
        {
            CancelAudits.Add((jobId, audit));
            return Task.FromResult(CancelRequest.Requested);
        }

        public Task<int> PruneFinishedAsync(DateTimeOffset olderThan, CancellationToken cancellationToken)
        {
            Pruned.Add(olderThan);
            return Task.FromResult(0);
        }

        public Task<JobRecord?> GetAsync(Guid jobId, CancellationToken cancellationToken) => Task.FromResult(Stored?.Id == jobId ? Stored : null);

        public Task<IReadOnlyList<JobRecord>> ListRecentAsync(int chains, CancellationToken cancellationToken)
        {
            ListedChains = chains;
            return Task.FromResult<IReadOnlyList<JobRecord>>([]);
        }

        public Task<IReadOnlyList<JobRecord>> GetChainAsync(Guid chainId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<JobRecord>>([]);

        public Task<IReadOnlyList<JobLogLine>> GetLogAsync(Guid jobId, int lines, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<JobLogLine>>([new JobLogLine(1, DateTimeOffset.UnixEpoch, JobLogLevel.Info, "x")]);
    }
}
