using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Sonstellation.Application.Admin;
using Sonstellation.Application.Ops;
using Sonstellation.Application.Ports;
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
    public async Task Job_service_requires_an_administrator()
    {
        var queue = new FakeQueue(null);
        var anonymous = new JobService(queue, new Caller(false, false));
        var user = new JobService(queue, new Caller(true, false));

        await Assert.ThrowsAsync<AdminAccessDeniedException>(() => anonymous.ListAsync(5, CancellationToken.None));
        await Assert.ThrowsAsync<AdminAccessDeniedException>(() => user.GetAsync(Guid.Empty, CancellationToken.None));
        await Assert.ThrowsAsync<AdminAccessDeniedException>(() => user.CancelAsync(Guid.Empty, CancellationToken.None));
        await Assert.ThrowsAsync<AdminAccessDeniedException>(() => user.EnqueueImportChainAsync([DataSource.Discogs], CancellationToken.None));
        Assert.Empty(queue.Enqueued);
    }

    [Fact]
    public async Task Job_service_enqueues_the_chain_in_rule_order_as_the_admin()
    {
        var queue = new FakeQueue(null);
        var service = new JobService(queue, new Caller(true, true, "robert"));

        Assert.NotNull(await service.EnqueueImportChainAsync([DataSource.Discogs, DataSource.MusicBrainz], CancellationToken.None));

        var (jobs, by) = Assert.Single(queue.Enqueued);
        Assert.Equal("robert", by);
        Assert.Equal(JobChain.Plan([DataSource.MusicBrainz, DataSource.Discogs]), jobs.Select(j => j.Plan));
        Assert.All(jobs, j => Assert.Equal("{}", j.Payload));
        await Assert.ThrowsAsync<ArgumentException>(() => service.EnqueueImportChainAsync([], CancellationToken.None));
    }

    [Fact]
    public async Task Job_service_clamps_the_list_reads_the_detail_and_names_the_subject_without_a_name()
    {
        var job = Job(JobKind.Download);
        var queue = new FakeQueue(null) { Stored = job };
        var service = new JobService(queue, new Caller(true, true, null));

        await service.ListAsync(500, CancellationToken.None);
        var detail = await service.GetAsync(job.Id, CancellationToken.None);
        await service.EnqueueImportChainAsync([DataSource.Wikimedia], CancellationToken.None);

        Assert.Equal(JobService.MaxChains, queue.ListedChains);
        Assert.Equal(job, detail!.Job);
        Assert.Null(await service.GetAsync(Guid.NewGuid(), CancellationToken.None));
        Assert.Equal(CancelRequest.Requested, await service.CancelAsync(job.Id, CancellationToken.None));
        Assert.Equal("subject-1", queue.Enqueued[0].By);
    }

    [Fact]
    public void Payload_round_trips_without_a_path_by_default()
    {
        Assert.Equal("{}", new JobPayload().ToJson());
        Assert.Equal("musicbrainz/x", JobPayload.FromJson(new JobPayload("musicbrainz/x").ToJson()).Path);
        Assert.Null(JobPayload.FromJson("null").Path);
    }

    private JobProcessor Processor(FakeQueue queue, params IJobRunner[] runners) =>
        new(queue, runners, JobProcessorOptions.Default, _time, NullLogger<JobProcessor>.Instance);

    private static async Task BlockUntilCancelled(IJobLease lease, CancellationToken cancellationToken) =>
        await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);

    private static async Task WaitUntil(Func<bool> condition)
    {
        for (var i = 0; i < 500 && !condition(); i++) await Task.Delay(10);
        Assert.True(condition());
    }

    private static JobRecord Job(JobKind kind) => new(Guid.NewGuid(), Guid.NewGuid(), 0, kind, kind == JobKind.Maintenance ? null : DataSource.MusicBrainz,
        JobState.Running, null, [], 0, null, 0, 1, null, "robert", DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, null, null, null, "{}", null);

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

        public Task<LeaseStatus> HeartbeatAsync(CancellationToken cancellationToken)
        {
            Heartbeats++;
            return Task.FromResult(NextHeartbeat);
        }

        public Task ReportAsync(JobProgress progress, CancellationToken cancellationToken) => Task.CompletedTask;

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

        public Task<int> ApplyCancelRequestsAsync(CancellationToken cancellationToken)
        {
            CancelSweeps++;
            return Task.FromResult(0);
        }

        public Task<CancelRequest> RequestCancelAsync(Guid jobId, CancellationToken cancellationToken) => Task.FromResult(CancelRequest.Requested);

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
