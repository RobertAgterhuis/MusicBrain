using Microsoft.Extensions.Logging;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Ops;

namespace Sonstellation.Application.Ops;

/// <summary>
/// The worker's time-based work (slices 4.3, 4.4), run from its loop between jobs instead of by Quartz.NET (kit rule 17; deviation recorded in
/// ADR 0018, "Slices 4.3 and 4.4"):
/// <list type="bullet">
/// <item>once a minute it measures its disks for the admin screen (the API cannot see them);</item>
/// <item>when the daily update check is due (rule update-check-schedule-v1, a row in <c>ops.schedule</c> locked by the queue's own
/// transaction), it enqueues an <c>update-check</c> job like any other chain, so leases, logs, retention and fencing are the queue's.</item>
/// </list>
/// Failures are logged and retried at the next loop: a schedule must never stop the worker.
/// </summary>
public sealed partial class WorkerSchedule(
    IJobHistory history, IOpsStatusStore status, IWorkerDiskProbe disks, IRandomSource random, TimeProvider time, ILogger<WorkerSchedule> logger)
{
    public const string ScheduledBy = "Sonstellation (daily check)";

    public static readonly TimeSpan ProbeInterval = TimeSpan.FromMinutes(1);

    private DateTimeOffset? _lastProbe;

    public async Task RunDueAsync(string workerId, CancellationToken cancellationToken)
    {
        await ProbeIfDueAsync(workerId, cancellationToken).ConfigureAwait(false);
        var jitter = random.Create(time.GetUtcNow().UtcTicks).NextIndex(3600) / 3600d;
        var outcome = await history.EnqueueIfDueAsync(UpdateSchedule.Name, new NewJob(JobChain.Alone(JobKind.UpdateCheck)[0], "{}"), ScheduledBy,
            UpdateSchedule.NextAfter(jitter), UpdateSchedule.RetryWhenBusy, cancellationToken).ConfigureAwait(false);
        if (outcome == ScheduledEnqueue.Enqueued) LogEnqueued(logger);
        else if (outcome == ScheduledEnqueue.Busy) LogBusy(logger, (int)UpdateSchedule.RetryWhenBusy.TotalMinutes);
    }

    /// <summary>Measures the disks when a minute has passed since the last time (or on the first call), and once more right after a job.</summary>
    public async Task ProbeIfDueAsync(string workerId, CancellationToken cancellationToken, bool force = false)
    {
        var now = time.GetUtcNow();
        if (!force && _lastProbe is { } last && now - last < ProbeInterval) return;
        _lastProbe = now;
        await status.SaveDiskProbeAsync(disks.Probe(now), workerId, cancellationToken).ConfigureAwait(false);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Daily update check enqueued")]
    private static partial void LogEnqueued(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "Daily update check postponed {Minutes} minutes: another chain is unfinished")]
    private static partial void LogBusy(ILogger logger, int minutes);
}
