using Sonstellation.Application.Ops;

namespace Sonstellation.Ingest;

/// <summary>
/// D-50 / ADR 0018 §1: the worker loop. One job at a time; when the queue is empty it waits <see cref="IdleDelay"/>. On shutdown the running
/// job is released (running → queued), so the next start resumes it at its last finished step.
/// </summary>
internal sealed partial class JobWorkerService(JobProcessor processor, TimeProvider time, ILogger<JobWorkerService> logger) : BackgroundService
{
    private static readonly TimeSpan IdleDelay = TimeSpan.FromSeconds(5);

    /// <summary>Host name and process id: unique per running worker, readable in the job row.</summary>
    private readonly string _workerId = $"{Environment.MachineName}:{Environment.ProcessId}";

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        LogStarted(logger, _workerId);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (await processor.RunNextAsync(_workerId, stoppingToken).ConfigureAwait(false)) continue;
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
}
