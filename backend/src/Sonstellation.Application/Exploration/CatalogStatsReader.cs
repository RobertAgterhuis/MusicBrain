using Sonstellation.Application.Ports;

namespace Sonstellation.Application.Exploration;

/// <summary>
/// Landing footer (design 01, D-48): the catalogue counts, counted once per data version and kept in memory. The data version changes only on
/// ingest, so every other request costs one data-version read. One count runs at a time and is shared: requests only wait for it with their
/// own token, so a request that gives up never cancels the count, and a burst of aborted requests cannot restart the scan (NFR-05).
/// </summary>
public sealed class CatalogStatsReader(IGraphReadModel graph, ICatalogStatistics statistics)
{
    private readonly Lock _lock = new();
    private CatalogCounts? _cached;
    private Task<CatalogCounts>? _counting;

    public async Task<CatalogCounts> GetAsync(CancellationToken cancellationToken)
    {
        var version = await graph.GetDataVersionAsync(cancellationToken).ConfigureAwait(false);
        if (Volatile.Read(ref _cached) is { } hit && hit.DataVersion == version) return hit;

        Task<CatalogCounts> counting;
        lock (_lock)
        {
            if (_cached is { } counted && counted.DataVersion == version) return counted;
            _counting ??= Task.Run(CountAsync, CancellationToken.None);
            counting = _counting;
        }
        return await counting.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The shared count on the thread pool (so it is published before it can finish): not tied to any request; a failure lets the next request start again.</summary>
    private async Task<CatalogCounts> CountAsync()
    {
        try
        {
            var fresh = await statistics.CountAsync(CancellationToken.None).ConfigureAwait(false);
            Volatile.Write(ref _cached, fresh);
            return fresh;
        }
        finally
        {
            lock (_lock) _counting = null;
        }
    }
}
