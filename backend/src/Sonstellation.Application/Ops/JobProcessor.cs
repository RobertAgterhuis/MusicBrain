using Microsoft.Extensions.Logging;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Ops;

namespace Sonstellation.Application.Ops;

/// <summary>Lease timing (ADR 0018 §2): a 60 s lease renewed every 20 s, so two missed heartbeats still keep the job.</summary>
public sealed record JobProcessorOptions(TimeSpan Lease, TimeSpan HeartbeatInterval)
{
    public static JobProcessorOptions Default { get; } = new(TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(20));
}

/// <summary>
/// D-50 / ADR 0018: claims one job, runs it with a heartbeat, and records how it ended. A cancel request stops the runner and ends the job as
/// cancelled; a lost lease stops it without writing (the new holder owns the job); a shutdown releases the job so the next worker resumes it.
/// </summary>
public sealed partial class JobProcessor(
    IJobQueue queue,
    IEnumerable<IJobRunner> runners,
    JobProcessorOptions options,
    TimeProvider time,
    ILogger<JobProcessor> logger,
    IEnumerable<IJobCleanup>? cleanups = null)
{
    private readonly Dictionary<JobKind, IJobRunner> _runners = runners.ToDictionary(r => r.Kind);
    private readonly IReadOnlyList<IJobCleanup> _cleanups = [.. cleanups ?? []];

    /// <summary>Runs the next ready job; false when there was none.</summary>
    public async Task<bool> RunNextAsync(string workerId, CancellationToken stoppingToken)
    {
        await queue.ApplyCancelRequestsAsync(stoppingToken).ConfigureAwait(false);
        return await RunClaimedAsync(await queue.ClaimAsync(workerId, options.Lease, stoppingToken).ConfigureAwait(false), stoppingToken).ConfigureAwait(false);
    }

    /// <summary>Runs the next ready job of one lane (rule job-lane-v1); false when there was none. The worker runs one loop per lane.</summary>
    public async Task<bool> RunNextAsync(string workerId, JobLane lane, CancellationToken stoppingToken)
    {
        await queue.ApplyCancelRequestsAsync(stoppingToken).ConfigureAwait(false);
        return await RunClaimedAsync(await queue.ClaimInLaneAsync(workerId, options.Lease, lane, stoppingToken).ConfigureAwait(false), stoppingToken)
            .ConfigureAwait(false);
    }

    private async Task<bool> RunClaimedAsync(IJobLease? lease, CancellationToken stoppingToken)
    {
        if (lease is null) return false;
        await using (lease.ConfigureAwait(false))
        {
            await RunAsync(lease, stoppingToken).ConfigureAwait(false);
        }

        return true;
    }

    private async Task RunAsync(IJobLease lease, CancellationToken stoppingToken)
    {
        var job = lease.Job;
        LogStarted(logger, job.Id, job.Kind, job.Source, job.Attempt);
        using var run = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        var stop = new StopReason();
        using var heartbeatStop = new CancellationTokenSource();
        var heartbeat = HeartbeatAsync(lease, run, stop, heartbeatStop.Token);
        try
        {
            if (!_runners.TryGetValue(job.Kind, out var runner))
            {
                throw new JobFailedException(JobErrorCodes.Unexpected, $"This worker has no runner for {job.Kind} jobs.");
            }

            await runner.RunAsync(lease, run.Token).ConfigureAwait(false);
            await CleanUpAsync(lease, JobOutcome.Succeeded).ConfigureAwait(false);
            await lease.CompleteAsync(JobOutcome.Succeeded, CancellationToken.None).ConfigureAwait(false);
            LogFinished(logger, job.Id, JobState.Succeeded, null);
        }
        catch (OperationCanceledException) when (run.IsCancellationRequested)
        {
            await StoppedAsync(lease, stop.Value).ConfigureAwait(false);
        }
        catch (LeaseLostException)
        {
            LogLeaseLost(logger, job.Id);
        }
        catch (JobFailedException failed)
        {
            await EndAsync(lease, JobOutcome.Failed(failed.ErrorCode), JobLogLevel.Error, failed.Message).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // Kit rule 17: every failed run is recorded as failed, whatever the exception; details go to the operator log only.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            LogUnexpected(logger, ex, job.Id);
            await EndAsync(lease, JobOutcome.Failed(JobErrorCodes.Unexpected), JobLogLevel.Error,
                $"Unexpected error ({ex.GetType().Name}); see the worker's log.").ConfigureAwait(false);
        }
        finally
        {
            await heartbeatStop.CancelAsync().ConfigureAwait(false);
            await heartbeat.ConfigureAwait(false);
        }
    }

    /// <summary>The run was cancelled: by an administrator, by a lost lease, or (no reason) by the worker shutting down.</summary>
    private async Task StoppedAsync(IJobLease lease, LeaseStatus? reason)
    {
        switch (reason)
        {
            case LeaseStatus.CancelRequested:
                await EndAsync(lease, JobOutcome.Cancelled(JobErrorCodes.CancelledByAdmin), JobLogLevel.Warning, "Cancelled by an administrator.")
                    .ConfigureAwait(false);
                break;
            case LeaseStatus.Lost:
                LogLeaseLost(logger, lease.Job.Id);
                break;
            default:
                await TryAsync(lease, async () =>
                {
                    await lease.LogAsync(JobLogLevel.Warning, "Worker stopping; the job resumes at its last finished step.", CancellationToken.None)
                        .ConfigureAwait(false);
                    await lease.ReleaseAsync(CancellationToken.None).ConfigureAwait(false);
                }).ConfigureAwait(false);
                LogReleased(logger, lease.Job.Id);
                break;
        }
    }

    private async Task EndAsync(IJobLease lease, JobOutcome outcome, JobLogLevel level, string message)
    {
        await TryAsync(lease, async () =>
        {
            await lease.LogAsync(level, message, CancellationToken.None).ConfigureAwait(false);
            await CleanUpAsync(lease, outcome).ConfigureAwait(false);
            await lease.CompleteAsync(outcome, CancellationToken.None).ConfigureAwait(false);
        }).ConfigureAwait(false);
        LogFinished(logger, lease.Job.Id, outcome.State, outcome.ErrorCode);
    }

    /// <summary>Clean-up never changes how a job ends: its errors go to the operator log only (a lost lease still surfaces at the outcome's write).</summary>
    private async Task CleanUpAsync(IJobLease lease, JobOutcome outcome)
    {
        foreach (var cleanup in _cleanups)
        {
            try
            {
                await cleanup.BeforeEndAsync(lease, outcome, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not LeaseLostException)
            {
                LogCleanupFailed(logger, ex, lease.Job.Id);
            }
            catch (LeaseLostException)
            {
                return;
            }
        }
    }

    private async Task TryAsync(IJobLease lease, Func<Task> write)
    {
        try
        {
            await write().ConfigureAwait(false);
        }
        catch (LeaseLostException)
        {
            LogLeaseLost(logger, lease.Job.Id);
        }
    }

    /// <summary>
    /// Renews the lease until the run ends. A failed renewal (a database blip) is logged and tried again at the next tick; only when renewals
    /// have failed for longer than the lease itself is the lease counted as lost and the work cancelled (another worker may own the job by
    /// then). It never throws: the run's outcome must not depend on how the heartbeat ended (review 4.1, M1).
    /// </summary>
    private async Task HeartbeatAsync(IJobLease lease, CancellationTokenSource run, StopReason stop, CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(options.HeartbeatInterval, time);
        DateTimeOffset? failingSince = null;
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                LeaseStatus status;
                try
                {
                    status = await lease.HeartbeatAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    var now = time.GetUtcNow();
                    failingSince ??= now;
                    LogHeartbeatFailed(logger, ex, lease.Job.Id);
                    if (now - failingSince.Value < options.Lease) continue;
                    status = LeaseStatus.Lost;
                }

                failingSince = null;
                if (status == LeaseStatus.Held) continue;
                stop.Value = status;
                await run.CancelAsync().ConfigureAwait(false);
                return;
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The run ended; the heartbeat stops with it.
        }
    }

    private sealed class StopReason
    {
        public LeaseStatus? Value { get; set; }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Job {JobId} started: {Kind} {Source}, attempt {Attempt}")]
    private static partial void LogStarted(ILogger logger, Guid jobId, JobKind kind, DataSource? source, int attempt);

    [LoggerMessage(Level = LogLevel.Information, Message = "Job {JobId} finished: {State} {ErrorCode}")]
    private static partial void LogFinished(ILogger logger, Guid jobId, JobState state, string? errorCode);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Job {JobId}: lease lost to another worker; this run stops without writing")]
    private static partial void LogLeaseLost(ILogger logger, Guid jobId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Job {JobId}: clean-up of its files failed; the job ends as it would have")]
    private static partial void LogCleanupFailed(ILogger logger, Exception exception, Guid jobId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Job {JobId}: lease renewal failed; retrying at the next heartbeat")]
    private static partial void LogHeartbeatFailed(ILogger logger, Exception exception, Guid jobId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Job {JobId} released for the next worker (shutdown)")]
    private static partial void LogReleased(ILogger logger, Guid jobId);

    [LoggerMessage(Level = LogLevel.Error, Message = "Job {JobId} failed unexpectedly")]
    private static partial void LogUnexpected(ILogger logger, Exception exception, Guid jobId);
}
