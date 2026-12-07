using Sonstellation.Application.Admin;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Admin;
using Sonstellation.Domain.Ops;

namespace Sonstellation.Application.Ops;

/// <summary>Everything the admin screen's "Database" card shows (slice 4.4, D-54).</summary>
public sealed record DatabaseStatus(
    long DatabaseBytes,
    DiskProbe? Disk,
    bool DiskFresh,
    JobRecord? LastMaintenance,
    MaintenanceReport? Report,
    bool ChainRunning);

/// <summary>
/// Slice 4.4 (D-54: automatic after every import, plus an admin card): the database's size, the worker's disks, the last maintenance run and
/// what it did, and "Run maintenance now" — a chain of one maintenance job, refused while another chain runs, audited in the same transaction.
/// </summary>
public sealed class DatabaseStatusService(IJobQueue queue, IJobHistory history, IOpsStatusStore status, ICurrentUser user, IIdGenerator ids, TimeProvider time)
{
    public async Task<DatabaseStatus> GetAsync(CancellationToken cancellationToken)
    {
        RequireAdmin();
        var size = await status.GetDatabaseBytesAsync(cancellationToken).ConfigureAwait(false);
        var disk = await status.GetDiskProbeAsync(cancellationToken).ConfigureAwait(false);
        var last = (await history.LatestFinishedAsync(succeededOnly: false, cancellationToken).ConfigureAwait(false))
            .FirstOrDefault(j => j.Kind == JobKind.Maintenance);
        // The data lane only: a probe or first-admin job (control lane) is neither a running chain nor may it hide one.
        var recent = await queue.ListRecentInLaneAsync(1, JobLane.Data, cancellationToken).ConfigureAwait(false);
        return new DatabaseStatus(size, disk, disk is not null && time.GetUtcNow() - disk.ProbedAt <= DataUpdateService.ProbeFreshFor, last,
            MaintenanceReport.FromJson(last?.Result), recent.Any(j => j.State is JobState.Queued or JobState.Running));
    }

    /// <summary>Enqueues maintenance now; null while another chain is unfinished.</summary>
    public Task<Guid?> RunNowAsync(CancellationToken cancellationToken)
    {
        var actor = RequireAdmin();
        return history.EnqueueAuditedChainAsync([new NewJob(JobChain.Alone(JobKind.Maintenance)[0], "{}")], actor.Display,
            AuditEntry.MaintenanceRequested(ids.NewId(), time.GetUtcNow(), actor), cancellationToken);
    }

    private Actor RequireAdmin()
    {
        if (!user.IsAuthenticated || !user.IsAdministrator || string.IsNullOrEmpty(user.Subject)) throw new AdminAccessDeniedException();
        return new Actor(user.Subject, user.Name);
    }
}
