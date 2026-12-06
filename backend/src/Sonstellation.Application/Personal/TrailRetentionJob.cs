using Sonstellation.Application.Ports;
using Sonstellation.Domain.Personal;

namespace Sonstellation.Application.Personal;

/// <summary>NFR-06 / D-38, rule trail-retention-v1: delete trails not kept as a map 90 days after their last step. Idempotent; time injected.</summary>
public sealed class TrailRetentionJob(IPersonalMapStore store, TimeProvider time)
{
    public Task<int> RunAsync(CancellationToken cancellationToken) =>
        store.DeleteExpiredTrailsAsync(TrailRetention.CutoffAt(time.GetUtcNow()), cancellationToken);
}
