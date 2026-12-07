using Sonstellation.Application.Ops;
using Sonstellation.Infrastructure.Ingest.Jobs;

namespace Sonstellation.Ingest;

/// <summary>
/// D-50 / ADR 0018 §1: the worker loop. One job at a time; when the queue is empty it waits <see cref="IdleDelay"/>. On shutdown the running
/// job is released (running → queued), so the next start resumes it at its last finished step. At start it removes partial files no
/// unfinished job resumes; once a day it prunes finished jobs older than 90 days (processing register). Between jobs it measures its disks and
/// enqueues the daily update check when it is due (<see cref="WorkerSchedule"/>, slices 4.3 and 4.4).
/// </summary>
internal sealed partial class JobWorkerService(
    JobProcessor processor, DataFolderCleanup cleanup, JobHousekeeping housekeeping, WorkerSchedule schedule, TimeProvider time,
    ILogger<JobWorkerService> logger)
    : BackgroundService
{
    private static readonly TimeSpan IdleDelay = TimeSpan.FromSeconds(5);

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

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                // Slices 4.3, 4.4: disk probe and the daily update check. Their failure never keeps a queued job from running.
                await schedule.RunDueAsync(_workerId, stoppingToken).ConfigureAwait(false);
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

            try
            {
                await housekeeping.RunIfDueAsync(stoppingToken).ConfigureAwait(false);
                if (await processor.RunNextAsync(_workerId, stoppingToken).ConfigureAwait(false))
                {
                    // A job changes the disks a lot (downloads, imports, rebuilt indexes): the admin screen sees it at once.
                    await schedule.ProbeIfDueAsync(_workerId, stoppingToken, force: true).ConfigureAwait(false);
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
                LogLoopFailed(logger, ex);
            }

            try
            {
                await Task.Delay(IdleDelay, time, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }

        LogStopped(logger, _workerId);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Worker {WorkerId} started")]
    private static partial void LogStarted(ILogger logger, string workerId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Worker {WorkerId} stopped")]
    private static partial void LogStopped(ILogger logger, string workerId);

    [LoggerMessage(Level = LogLevel.Error, Message = "Worker loop failed; retrying")]
    private static partial void LogLoopFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Worker schedule (disk probe, daily update check) failed; retrying at the next loop")]
    private static partial void LogScheduleFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Worker start: removing partial files failed; continuing without")]
    private static partial void LogCleanupFailed(ILogger logger, Exception exception);
}
