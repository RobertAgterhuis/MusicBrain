using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Sonstellation.Api.Caching;
using Sonstellation.Api.Contracts;
using Sonstellation.Api.Endpoints;
using Sonstellation.Domain.Catalog;

namespace Sonstellation.Integration.Tests;

/// <summary>Slice 4.0l: the result cache of the deterministic catalogue reads (hit/miss, data version, size bound, single-flight, predicates).</summary>
public sealed class ResultCacheTests
{
    private static readonly DataVersion V1 = new("mb-1");
    private static readonly DataVersion V2 = new("mb-2");

    private sealed record Answer(string Text);

    [Fact]
    public async Task A_second_ask_is_a_hit_and_another_query_a_miss()
    {
        using var cache = new ResultCache(new ResultCacheOptions());
        var computed = 0;
        Task<Answer?> Compute(CancellationToken _) => Task.FromResult<Answer?>(new Answer($"answer {Interlocked.Increment(ref computed)}"));

        var first = await cache.GetOrComputeAsync("e", V1, "q1", Compute, _ => true, default);
        var second = await cache.GetOrComputeAsync("e", V1, "q1", Compute, _ => true, default);
        var other = await cache.GetOrComputeAsync("e", V1, "q2", Compute, _ => true, default);
        var otherEndpoint = await cache.GetOrComputeAsync("f", V1, "q1", Compute, _ => true, default);

        Assert.Same(first, second);
        Assert.Equal("answer 2", other!.Text);
        Assert.Equal("answer 3", otherEndpoint!.Text);
        Assert.Equal(3, computed);
    }

    [Fact]
    public async Task A_new_data_version_does_not_see_the_old_entries()
    {
        using var cache = new ResultCache(new ResultCacheOptions());
        await cache.GetOrComputeAsync("e", V1, "q", _ => Task.FromResult<Answer?>(new Answer("old")), _ => true, default);

        var fresh = await cache.GetOrComputeAsync("e", V2, "q", _ => Task.FromResult<Answer?>(new Answer("new")), _ => true, default);

        Assert.Equal("new", fresh!.Text);
    }

    [Fact]
    public async Task An_answer_the_predicate_refuses_or_a_null_answer_is_computed_again()
    {
        using var cache = new ResultCache(new ResultCacheOptions());
        var computed = 0;
        Task<Answer?> Timed(CancellationToken _) => Task.FromResult<Answer?>(new Answer("budget_exceeded " + Interlocked.Increment(ref computed)));
        Task<Answer?> Missing(CancellationToken _)
        {
            Interlocked.Increment(ref computed);
            return Task.FromResult<Answer?>(null);
        }

        await cache.GetOrComputeAsync("e", V1, "timed", Timed, a => !a.Text.StartsWith("budget_exceeded", StringComparison.Ordinal), default);
        var again = await cache.GetOrComputeAsync("e", V1, "timed", Timed, a => !a.Text.StartsWith("budget_exceeded", StringComparison.Ordinal), default);
        Assert.Null(await cache.GetOrComputeAsync("e", V1, "missing", Missing, _ => true, default));
        Assert.Null(await cache.GetOrComputeAsync("e", V1, "missing", Missing, _ => true, default));

        Assert.Equal("budget_exceeded 2", again!.Text);
        Assert.Equal(4, computed);
        Assert.Equal(0, cache.EstimatedSize);
    }

    [Fact]
    public async Task The_cache_stays_within_its_size_limit()
    {
        using var cache = new ResultCache(new ResultCacheOptions(SizeLimitMegabytes: 1));
        var payload = new string('x', 100_000); // ≈ 200 KB estimated per entry, so at most five fit in 1 MB

        for (var i = 0; i < 40; i++)
        {
            await cache.GetOrComputeAsync("e", V1, $"q{i}", _ => Task.FromResult<Answer?>(new Answer(payload)), _ => true, default);
            Assert.InRange(cache.EstimatedSize, 0, 1024 * 1024);
        }

        Assert.True(cache.EstimatedSize > 0);
    }

    [Fact]
    public async Task Concurrent_misses_share_one_computation()
    {
        using var cache = new ResultCache(new ResultCacheOptions());
        var release = new TaskCompletionSource();
        var computed = 0;
        async Task<Answer?> Slow(CancellationToken _)
        {
            Interlocked.Increment(ref computed);
            await release.Task;
            return new Answer("shared");
        }

        var callers = Enumerable.Range(0, 32).Select(_ => Task.Run(() => cache.GetOrComputeAsync("e", V1, "q", Slow, _ => true, default))).ToArray();
        await Task.Delay(100);
        release.SetResult();
        var answers = await Task.WhenAll(callers);

        Assert.Equal(1, computed);
        Assert.All(answers, a => Assert.Same(answers[0], a));
    }

    [Fact]
    public async Task When_the_first_caller_gives_up_the_others_still_get_an_answer()
    {
        using var cache = new ResultCache(new ResultCacheOptions());
        using var impatient = new CancellationTokenSource();
        var started = new TaskCompletionSource();
        var computed = 0;
        async Task<Answer?> Compute(CancellationToken ct)
        {
            Interlocked.Increment(ref computed);
            started.TrySetResult();
            await Task.Delay(Timeout.Infinite, ct);
            return new Answer("never");
        }

        async Task<Answer?> Quick(CancellationToken _)
        {
            Interlocked.Increment(ref computed);
            return await Task.FromResult(new Answer("second try"));
        }

        var leaving = cache.GetOrComputeAsync("e", V1, "q", Compute, _ => true, impatient.Token);
        await started.Task;
        var staying = cache.GetOrComputeAsync("e", V1, "q", Quick, _ => true, default);
        await impatient.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => leaving);
        Assert.Equal("second try", (await staying)!.Text);
        Assert.Equal(2, computed);
    }

    [Fact]
    public async Task A_disabled_cache_always_computes()
    {
        using var cache = new ResultCache(new ResultCacheOptions(Enabled: false));
        var computed = 0;
        for (var i = 0; i < 3; i++)
        {
            await cache.GetOrComputeAsync("e", V1, "q", _ => Task.FromResult<Answer?>(new Answer($"{Interlocked.Increment(ref computed)}")), _ => true, default);
        }

        Assert.Equal(3, computed);
    }

    [Theory]
    [InlineData("found", "mb-1", true)]
    [InlineData("no_path", "mb-1", true)]
    [InlineData("budget_exceeded", "mb-1", false)]
    [InlineData("found", "mb-2", false)]
    public void Only_data_deterministic_paths_of_the_asked_version_are_stored(string outcome, string version, bool stored)
    {
        var response = new PathResponse("p", outcome, Guid.Empty, Guid.Empty, [], [], 0, "path-rule-v2", version, [], "path-alternatives-v1");

        Assert.Equal(stored, DiscoveryEndpoints.Cacheable(new DiscoveryEndpoints.PathLookup(response, null, null), V1));
        Assert.False(DiscoveryEndpoints.Cacheable(new DiscoveryEndpoints.PathLookup(null, "from", Guid.Empty), V1));
    }

    [Theory]
    [InlineData("found", "mb-1", true)]
    [InlineData("isolated", "mb-1", true)]
    [InlineData("budget_exceeded", "mb-1", false)]
    [InlineData("found", "mb-2", false)]
    public void Only_data_deterministic_surprises_of_the_asked_version_are_stored(string outcome, string version, bool stored) =>
        Assert.Equal(stored, DiscoveryEndpoints.Cacheable(new SurpriseResponse(Guid.Empty, 1, outcome, null, null, 0, "surprise-v1", version), V1));

    [Fact]
    public void A_neighbourhood_key_is_the_same_for_the_same_query_in_any_order()
    {
        var a = CatalogEndpoints.NeighborhoodKey(Guid.Empty, 1, ["member_of", "collaboration"], Domain.Exploration.Lens.People, null, 40,
            new(new HashSet<GenreFamily> { GenreFamily.Rock, GenreFamily.Metal }, new HashSet<string>(["US", "GB"], StringComparer.Ordinal), null));
        var b = CatalogEndpoints.NeighborhoodKey(Guid.Empty, 1, ["member_of", "collaboration"], Domain.Exploration.Lens.People, null, 40,
            new(new HashSet<GenreFamily> { GenreFamily.Metal, GenreFamily.Rock }, new HashSet<string>(["GB", "US"], StringComparer.Ordinal), null));
        var c = CatalogEndpoints.NeighborhoodKey(Guid.Empty, 1, ["member_of", "collaboration"], Domain.Exploration.Lens.People, 1990, 40,
            Domain.Exploration.NeighbourFilter.None);

        Assert.Equal(a, b);
        Assert.NotEqual(a, c);
    }
}

/// <summary>Slice 4.0l: cached and uncached answers of the catalogue endpoints are the same bytes; with the cache on, repeats hit it.</summary>
[Trait("Category", "Docker")]
public sealed class ResultCacheApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string KingsX = "c8f5272e-8a94-4807-9099-70181e92fc46";

    [Theory]
    [InlineData("/api/v1/artists/" + KingsX + "?lang=nl")]
    [InlineData("/api/v1/artists/" + KingsX + "/neighborhood?depth=2&limit=5")]
    [InlineData("/api/v1/artists/" + KingsX + "/neighborhood?lens=sound&genre=rock,metal")]
    [InlineData("/api/v1/surprise?from=" + KingsX + "&seed=1979")]
    public async Task Cached_answers_equal_uncached_ones(string path)
    {
        using var uncached = factory.WithWebHostBuilder(b => b.UseSetting("Caching:Enabled", "false"));
        var client = factory.CreateReader();
        var uri = new Uri(path, UriKind.Relative);

        var expected = await uncached.CreateReader().GetStringAsync(uri);
        var first = await client.GetStringAsync(uri);
        var size = factory.Services.GetRequiredService<ResultCache>().EstimatedSize;
        var second = await client.GetStringAsync(uri);

        Assert.Equal(expected, first);
        Assert.Equal(expected, second);
        Assert.True(size > 0);
        Assert.Equal(size, factory.Services.GetRequiredService<ResultCache>().EstimatedSize);
    }

    [Fact]
    public async Task An_unknown_artist_is_still_404_and_not_stored()
    {
        var client = factory.CreateReader();
        var unknown = Guid.NewGuid();

        foreach (var path in new[] { $"/api/v1/artists/{unknown}", $"/api/v1/artists/{unknown}/neighborhood", $"/api/v1/paths?from={KingsX}&to={unknown}" })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(new Uri(path, UriKind.Relative))).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(new Uri(path, UriKind.Relative))).StatusCode);
        }
    }
}
