using Sonstellation.Application.Exploration;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Catalog;
using Sonstellation.Domain.Common;
using Sonstellation.Domain.Exploration;

namespace Sonstellation.Application.Tests;

/// <summary>Design 01 / D-48: the footer counts are counted once per data version, never in parallel.</summary>
public sealed class CatalogStatsReaderTests
{
    [Fact]
    public async Task The_counts_are_counted_once_per_data_version()
    {
        var catalog = new Catalog { Version = "mb-1", Artists = 10, Connections = 30 };
        var reader = new CatalogStatsReader(catalog, catalog);

        var first = await reader.GetAsync(CancellationToken.None);
        var second = await reader.GetAsync(CancellationToken.None);

        Assert.Equal(new CatalogCounts(10, 30, new DataVersion("mb-1")), first);
        Assert.Same(first, second);
        Assert.Equal(1, catalog.Counts);
    }

    [Fact]
    public async Task A_new_data_version_is_counted_again()
    {
        var catalog = new Catalog { Version = "mb-1", Artists = 10, Connections = 30 };
        var reader = new CatalogStatsReader(catalog, catalog);
        await reader.GetAsync(CancellationToken.None);

        catalog.Version = "mb-2";
        catalog.Artists = 11;
        catalog.Connections = 35;
        var after = await reader.GetAsync(CancellationToken.None);

        Assert.Equal(new CatalogCounts(11, 35, new DataVersion("mb-2")), after);
        Assert.Equal(2, catalog.Counts);
    }

    [Fact]
    public async Task Concurrent_requests_wait_for_one_count()
    {
        var release = new TaskCompletionSource();
        var catalog = new Catalog { Version = "mb-1", Artists = 1, Connections = 2, Gate = release.Task };
        var reader = new CatalogStatsReader(catalog, catalog);

        var requests = Enumerable.Range(0, 8).Select(_ => Task.Run(() => reader.GetAsync(CancellationToken.None))).ToArray();
        await Task.Delay(50);
        release.SetResult();
        var results = await Task.WhenAll(requests);

        Assert.Equal(1, catalog.Counts);
        Assert.All(results, r => Assert.Same(results[0], r));
    }

    [Fact]
    public async Task A_cancelled_count_is_not_cached()
    {
        var catalog = new Catalog { Version = "mb-1", Artists = 1, Connections = 2 };
        var reader = new CatalogStatsReader(catalog, catalog);
        catalog.Fail = true;
        await Assert.ThrowsAsync<OperationCanceledException>(() => reader.GetAsync(CancellationToken.None));

        catalog.Fail = false;
        var counts = await reader.GetAsync(CancellationToken.None);

        Assert.Equal(1, counts.Artists);
        Assert.Equal(2, catalog.Counts);
    }

    [Fact]
    public async Task A_request_that_gives_up_does_not_cancel_the_shared_count()
    {
        // Review of 4.0j: aborted anonymous requests must not restart the full scan again and again.
        var release = new TaskCompletionSource();
        var catalog = new Catalog { Version = "mb-1", Artists = 5, Connections = 6, Gate = release.Task };
        var reader = new CatalogStatsReader(catalog, catalog);

        using (var aborted = new CancellationTokenSource())
        {
            var first = reader.GetAsync(aborted.Token);
            await aborted.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        }

        var second = reader.GetAsync(CancellationToken.None);
        release.SetResult();
        var counts = await second;

        Assert.Equal(5, counts.Artists);
        Assert.Equal(1, catalog.Counts);
    }

    private sealed class Catalog : IGraphReadModel, ICatalogStatistics
    {
        private int _counts;

        public required string Version { get; set; }

        public long Artists { get; set; }

        public long Connections { get; set; }

        public Task Gate { get; init; } = Task.CompletedTask;

        public bool Fail { get; set; }

        public int Counts => Volatile.Read(ref _counts);

        public Task<DataVersion> GetDataVersionAsync(CancellationToken cancellationToken) => Task.FromResult(new DataVersion(Version));

        public async Task<CatalogCounts> CountAsync(CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _counts);
            await Gate;
            if (Fail) throw new OperationCanceledException();
            return new CatalogCounts(Artists, Connections, new DataVersion(Version));
        }

        public Task<Artist?> FindArtistAsync(Mbid id, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<NeighborhoodResult> GetNeighborhoodAsync(NeighborhoodQuery query, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<LineupMember>> GetLineupAsync(Mbid group, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
