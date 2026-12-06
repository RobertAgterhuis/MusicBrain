using Sonstellation.Application.Ports;

namespace Sonstellation.Application.Exploration;

/// <summary>
/// Landing footer (design 01, D-48): the catalogue counts, counted once per data version and kept in memory. The data version changes only on
/// ingest, so every other request costs one data-version read. Counts run one at a time: a burst of requests after an import waits for the
/// first count instead of scanning the catalogue in parallel (NFR-05: no unbounded work per anonymous request).
/// </summary>
public sealed class CatalogStatsReader(IGraphReadModel graph, ICatalogStatistics statistics) : IDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private CatalogCounts? _cached;

    public async Task<CatalogCounts> GetAsync(CancellationToken cancellationToken)
    {
        var version = await graph.GetDataVersionAsync(cancellationToken).ConfigureAwait(false);
        if (Volatile.Read(ref _cached) is { } hit && hit.DataVersion == version) return hit;

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // Another request may have counted this version while we waited.
            if (Volatile.Read(ref _cached) is { } counted && counted.DataVersion == version) return counted;
            var fresh = await statistics.CountAsync(cancellationToken).ConfigureAwait(false);
            Volatile.Write(ref _cached, fresh);
            return fresh;
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose() => _gate.Dispose();
}
