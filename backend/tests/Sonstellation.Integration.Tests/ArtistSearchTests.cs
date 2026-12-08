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

    // NFR-02 (slice 4.0l): the normalise statement pins the trigram threshold for its transaction, whatever was set before.
    [Fact]
    public async Task The_normalise_statement_pins_the_trigram_threshold()
    {
        await using var connection = await db.Services.GetRequiredService<NpgsqlDataSource>().OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await using (var skew = new NpgsqlCommand("SET LOCAL pg_trgm.similarity_threshold = 0.9", connection, transaction)) await skew.ExecuteNonQueryAsync();
        await using (var normalise = new NpgsqlCommand(PostgresArtistSearch.NormaliseQuery, connection, transaction))
        {
            normalise.Parameters.AddWithValue("q", "King’s X");
            await using var reader = await normalise.ExecuteReaderAsync();
            await reader.ReadAsync();
            Assert.Equal("kings x", reader.GetString(1));
        }

        await using var show = new NpgsqlCommand("SHOW pg_trgm.similarity_threshold", connection, transaction);
        Assert.Equal("0.3", await show.ExecuteScalarAsync());
    }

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

    [Fact]
    public async Task Notable_flags_mark_the_top_five_percent_by_prominence()
    {
        // search-ranking-v2: notable is derived at ingest from the versioned prominence, so it is part of the data version.
        await using var cmd = db.Services.GetRequiredService<NpgsqlDataSource>().CreateCommand("""
            SELECT count(*) FROM catalog.artist_search_term t JOIN catalog.artist a ON a.mbid = t.artist_mbid
            WHERE t.notable IS DISTINCT FROM (a.prominence >= 0.95)
            """);
        Assert.Equal(0L, (long)(await cmd.ExecuteScalarAsync())!);
    }

    [Fact]
    public async Task An_exact_match_is_never_hidden_by_notable_prefix_matches()
    {
        // search-ranking-v2 takes exact matches from all terms: a non-notable artist typed by its full, unique name comes first even at limit 1.
        await using var cmd = db.Services.GetRequiredService<NpgsqlDataSource>().CreateCommand("""
            SELECT t.term, t.artist_mbid FROM catalog.artist_search_term t
            WHERE NOT t.notable AND t.origin = 'name'
              AND NOT EXISTS (SELECT 1 FROM catalog.artist_search_term o WHERE o.normalised = t.normalised AND o.artist_mbid <> t.artist_mbid)
            ORDER BY t.artist_mbid LIMIT 1
            """);
        await using var reader = await cmd.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        var (term, mbid) = (reader.GetString(0), reader.GetGuid(1));

        var hits = await Search.SearchAsync(term, 1, CancellationToken.None);

        Assert.Equal(mbid, hits[0].Id.Value);
        Assert.Equal(3.0, hits[0].Score);
    }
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

    public static string Discogs { get; } = Path.Combine(RepoRoot(), "ingest", "fixtures", "discogs", "discogs_20261201_releases.xml");

    public static string OpenApi { get; } = Path.Combine(RepoRoot(), "contracts", "openapi.json");

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "global.json"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repository root (global.json) not found.");
    }
}
