using Sonstellation.Application.Ops;
using Sonstellation.Domain.Ops;
using Sonstellation.Infrastructure.Ingest.Jobs;

namespace Sonstellation.Ingest;

/// <summary>
/// D-50 / ADR 0018 §1: the worker loops, one per lane (rule job-lane-v1): one data job and one control job at a time; an idle loop waits. On shutdown the running
/// job is released (running → queued), so the next start resumes it at its last finished step. At start it removes partial files no
/// unfinished job resumes; once a day it prunes finished jobs older than 90 days (processing register). Between data jobs it measures its
/// disks and enqueues the daily update check when it is due (<see cref="WorkerSchedule"/>, slices 4.3 and 4.4).
/// </summary>
internal sealed partial class JobWorkerService(
    JobProcessor processor, DataFolderCleanup cleanup, JobHousekeeping housekeeping, WorkerSchedule schedule, TimeProvider time,
    ILogger<JobWorkerService> logger)
    : BackgroundService
{
    private static readonly TimeSpan IdleDelay = TimeSpan.FromSeconds(5);

    /// <summary>The setup screen waits on control jobs (probe, first administrator): look for them more often.</summary>
    private static readonly TimeSpan ControlIdleDelay = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Host name, process id and a short random part: unique per worker run even when two containers share a host name and a process id (both
    /// are often 1 in a container), and readable in the job row.
    /// </summary>
    private readonly string _workerId = $"{Environment.MachineName}:{Environment.ProcessId}:{Guid.NewGuid().ToString("N")[..8]}";

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        LogStarted(logger, _workerId);
        try
        {
            await cleanup.RemoveOrphanPartsAsync(stoppingToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            return;
        }
#pragma warning disable CA1031 // Clean-up is best effort; the worker starts without it (the operator log has the reason).
        catch (Exception ex)
#pragma warning restore CA1031
        {
            LogCleanupFailed(logger, ex);
        }

        // Rule job-lane-v1 (slice 4.2): one loop per lane, so a probe or the first administrator never waits behind an hours-long download.
        await Task.WhenAll(LoopAsync(JobLane.Data, stoppingToken), LoopAsync(JobLane.Control, stoppingToken)).ConfigureAwait(false);
        LogStopped(logger, _workerId);
    }

    private async Task LoopAsync(JobLane lane, CancellationToken stoppingToken)
    {
        var workerId = $"{_workerId}:{lane.ToString().ToLowerInvariant()}";
        while (!stoppingToken.IsCancellationRequested)
        {
            if (lane == JobLane.Data)
            {
                try
                {
                    // Slices 4.3, 4.4: disk probe and the daily update check. Their failure never keeps a queued job from running.
                    await schedule.RunDueAsync(workerId, stoppingToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
#pragma warning disable CA1031 // The schedule is retried at the next loop; the operator log has the reason.
                catch (Exception ex)
#pragma warning restore CA1031
                {
                    LogScheduleFailed(logger, ex);
                }
            }

            try
            {
                if (lane == JobLane.Data) await housekeeping.RunIfDueAsync(stoppingToken).ConfigureAwait(false);
                if (await processor.RunNextAsync(workerId, lane, stoppingToken).ConfigureAwait(false))
                {
                    // A data job changes the disks a lot (downloads, imports, rebuilt indexes): the admin screen sees it at once.
                    if (lane == JobLane.Data) await schedule.ProbeIfDueAsync(workerId, stoppingToken, force: true).ConfigureAwait(false);
                    continue;
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
#pragma warning disable CA1031 // The loop must survive a database outage; it retries after the idle delay.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                LogLoopFailed(logger, ex, lane);
            }

            try
            {
                await Task.Delay(lane == JobLane.Control ? ControlIdleDelay : IdleDelay, time, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Worker {WorkerId} started")]
    private static partial void LogStarted(ILogger logger, string workerId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Worker {WorkerId} stopped")]
    private static partial void LogStopped(ILogger logger, string workerId);

    [LoggerMessage(Level = LogLevel.Error, Message = "Worker loop {Lane} failed; retrying")]
    private static partial void LogLoopFailed(ILogger logger, Exception exception, JobLane lane);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Worker schedule (disk probe, daily update check) failed; retrying at the next loop")]
    private static partial void LogScheduleFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Worker start: removing partial files failed; continuing without")]
    private static partial void LogCleanupFailed(ILogger logger, Exception exception);
}
