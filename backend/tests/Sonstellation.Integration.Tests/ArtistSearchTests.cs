using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Sonstellation.Infrastructure.Catalog;
using Sonstellation.Infrastructure.Ingest.MusicBrainz;

namespace Sonstellation.Integration.Tests;

/// <summary>FR-001 / ADR 0003 on the real fixture: normalisation, disambiguation of duplicate names, prefix and typo tolerance, determinism.</summary>
[Trait("Category", "Docker")]
public sealed class ArtistSearchTests(CatalogDatabase db) : IClassFixture<CatalogDatabase>, IAsyncLifetime
{
    private const string KingsX = "c8f5272e-8a94-4807-9099-70181e92fc46";
    private const string NirvanaUs = "5b11f4ce-a62d-471e-81fc-a69a8278c7da";
    private const string NirvanaUk = "9282c8b4-ca0b-4c6b-b7e3-4f7762dfc4d6";
    private const string DreamTheater = "28503ab7-8bf2-4666-a7bd-2644bfc7cb1d";

    private PostgresArtistSearch Search => new(db.Services.GetRequiredService<NpgsqlDataSource>());

    public async Task InitializeAsync() =>
        await db.Services.GetRequiredService<MusicBrainzPipeline>().RunAsync(FixturePath.MusicBrainz, CancellationToken.None);

    public Task DisposeAsync() => Task.CompletedTask;

    [Theory]
    [InlineData("King's X")]   // ASCII apostrophe; MusicBrainz stores "King’s X" with U+2019
    [InlineData("King’s X")]
    [InlineData("kings x")]
    [InlineData("KINGS X")]
    public async Task Kings_x_is_found_however_it_is_typed(string query)
    {
        var hits = await Search.SearchAsync(query, 5, CancellationToken.None);

        Assert.Equal(KingsX, hits[0].Id.ToString());
    }

    [Fact]
    public async Task A_short_prefix_lists_kings_x_among_other_kings_by_prominence()
    {
        var hits = await Search.SearchAsync("king", 5, CancellationToken.None);

        Assert.Contains(hits, h => h.Id.ToString() == KingsX);
        Assert.Equal(hits.OrderByDescending(h => h.Score).Select(h => h.Id), hits.Select(h => h.Id));
    }

    [Fact]
    public async Task Duplicate_names_come_back_with_disambiguation_and_a_deterministic_order()
    {
        var hits = await Search.SearchAsync("Nirvana", 10, CancellationToken.None);
        var ids = hits.Select(h => h.Id.ToString()).ToList();

        Assert.Contains(NirvanaUs, ids);
        Assert.Contains(NirvanaUk, ids);
        Assert.All(hits.Where(h => h.Name == "Nirvana"), h => Assert.False(string.IsNullOrEmpty(h.Disambiguation)));
        Assert.Equal(ids, (await Search.SearchAsync("Nirvana", 10, CancellationToken.None)).Select(h => h.Id.ToString()));
    }

    [Fact]
    public async Task The_more_prominent_of_two_exact_matches_comes_first()
    {
        var hits = await Search.SearchAsync("Nirvana", 10, CancellationToken.None);

        Assert.True(hits.FindIndex(h => h.Id.ToString() == NirvanaUs) < hits.FindIndex(h => h.Id.ToString() == NirvanaUk),
            "The US grunge band (more release groups and relations) should rank above the UK 60s band.");
    }

    [Theory]
    [InlineData("dream theatre")]   // British spelling: trigram similarity, not prefix
    [InlineData("dream thea")]
    public async Task Typos_and_prefixes_find_dream_theater(string query)
    {
        var hits = await Search.SearchAsync(query, 5, CancellationToken.None);

        Assert.Equal(DreamTheater, hits[0].Id.ToString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("'")]
    public async Task Input_that_normalises_to_nothing_returns_no_hits(string query) =>
        Assert.Empty(await Search.SearchAsync(query, 5, CancellationToken.None));
}

internal static class List
{
    public static int FindIndex<T>(this IReadOnlyList<T> list, Func<T, bool> predicate)
    {
        for (var i = 0; i < list.Count; i++) if (predicate(list[i])) return i;
        return -1;
    }
}

internal static class FixturePath
{
    public static string MusicBrainz { get; } = Path.Combine(RepoRoot(), "ingest", "fixtures", "musicbrainz", "20261202-002233");

    public static string Wikimedia { get; } = Path.Combine(RepoRoot(), "ingest", "fixtures", "wikimedia", "synthetic-v1");

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "global.json"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repository root (global.json) not found.");
    }
}
