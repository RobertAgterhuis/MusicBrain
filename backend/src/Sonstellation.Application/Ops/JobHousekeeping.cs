using Microsoft.Extensions.Logging;
using Sonstellation.Application.Ports;

namespace Sonstellation.Application.Ops;

/// <summary>
/// The worker's daily housekeeping (processing register, ADR 0018): finished chains older than <see cref="Retention"/> are deleted with their
/// log lines, and with them who requested them (<c>ops.job.requested_by</c>). Runs at the worker's start and then once per <see cref="Interval"/>.
/// </summary>
public sealed partial class JobHousekeeping(IJobQueue queue, TimeProvider time, ILogger<JobHousekeeping> logger)
{
    public static readonly TimeSpan Retention = TimeSpan.FromDays(90);

    public static readonly TimeSpan Interval = TimeSpan.FromDays(1);

    private DateTimeOffset? _lastRun;

    /// <summary>Prunes when a day has passed since the last run (or on the first call); returns whether it ran.</summary>
    public async Task<bool> RunIfDueAsync(CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        if (_lastRun is { } last && now - last < Interval) return false;
        var pruned = await queue.PruneFinishedAsync(now - Retention, cancellationToken).ConfigureAwait(false);
        _lastRun = now;
        LogPruned(logger, pruned, Retention.Days);
        return true;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Housekeeping: {Count} finished jobs older than {Days} days deleted")]
    private static partial void LogPruned(ILogger logger, int count, int days);
}
