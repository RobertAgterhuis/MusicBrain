using Microsoft.Extensions.Time.Testing;
using Sonstellation.Application.Exploration;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Catalog;

namespace Sonstellation.Application.Tests;

/// <summary>Slice 4.0l: the data version is read at most once per five seconds, by one caller at a time.</summary>
public sealed class CatalogDataVersionTests
{
    [Fact]
    public async Task The_version_is_read_once_while_it_is_fresh()
    {
        var source = new Source { Version = "mb-1" };
        var time = new FakeTimeProvider();
        var versions = new CatalogDataVersion(source, time);

        var first = await versions.GetAsync(CancellationToken.None);
        time.Advance(CatalogDataVersion.MaxAge - TimeSpan.FromMilliseconds(1));
        var second = await versions.GetAsync(CancellationToken.None);

        Assert.Equal(new DataVersion("mb-1"), first);
        Assert.Equal(first, second);
        Assert.Equal(1, source.Reads);
    }

    [Fact]
    public async Task An_expired_version_is_read_again_and_a_new_import_is_seen()
    {
        var source = new Source { Version = "mb-1" };
        var time = new FakeTimeProvider();
        var versions = new CatalogDataVersion(source, time);
        await versions.GetAsync(CancellationToken.None);

        source.Version = "mb-2";
        Assert.Equal(new DataVersion("mb-1"), await versions.GetAsync(CancellationToken.None));
        time.Advance(CatalogDataVersion.MaxAge);
        Assert.Equal(new DataVersion("mb-2"), await versions.GetAsync(CancellationToken.None));
        Assert.Equal(2, source.Reads);
    }

    [Fact]
    public async Task Concurrent_callers_share_one_read()
    {
        var release = new TaskCompletionSource();
        var source = new Source { Version = "mb-1", Gate = release.Task };
        var versions = new CatalogDataVersion(source, new FakeTimeProvider());

        var callers = Enumerable.Range(0, 16).Select(_ => Task.Run(() => versions.GetAsync(CancellationToken.None))).ToArray();
        await Task.Delay(50);
        release.SetResult();
        var results = await Task.WhenAll(callers);

        Assert.Equal(1, source.Reads);
        Assert.All(results, r => Assert.Equal(new DataVersion("mb-1"), r));
    }

    [Fact]
    public async Task A_caller_that_gives_up_does_not_cancel_the_read_for_the_others()
    {
        var release = new TaskCompletionSource();
        var source = new Source { Version = "mb-1", Gate = release.Task };
        var versions = new CatalogDataVersion(source, new FakeTimeProvider());
        using var impatient = new CancellationTokenSource();

        var leaving = versions.GetAsync(impatient.Token);
        var staying = versions.GetAsync(CancellationToken.None);
        await impatient.CancelAsync();
        release.SetResult();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => leaving);
        Assert.Equal(new DataVersion("mb-1"), await staying);
        Assert.Equal(1, source.Reads);
    }

    [Fact]
    public async Task A_failed_read_is_not_kept()
    {
        var source = new Source { Version = "mb-1", Fail = true };
        var versions = new CatalogDataVersion(source, new FakeTimeProvider());

        await Assert.ThrowsAsync<InvalidOperationException>(() => versions.GetAsync(CancellationToken.None));
        source.Fail = false;

        Assert.Equal(new DataVersion("mb-1"), await versions.GetAsync(CancellationToken.None));
        Assert.Equal(2, source.Reads);
    }

    private sealed class Source : IDataVersionSource
    {
        private int _reads;

        public string Version { get; set; } = "";

        public Task Gate { get; init; } = Task.CompletedTask;

        public bool Fail { get; set; }

        public int Reads => Volatile.Read(ref _reads);

        public async Task<DataVersion> ReadDataVersionAsync(CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _reads);
            await Gate.ConfigureAwait(false);
            return Fail ? throw new InvalidOperationException("database down") : new DataVersion(Version);
        }
    }
}
