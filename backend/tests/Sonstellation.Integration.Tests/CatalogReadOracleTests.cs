using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Sonstellation.Domain.Catalog;
using Sonstellation.Domain.Common;
using Sonstellation.Domain.Exploration;
using Sonstellation.Infrastructure.Catalog;
using Sonstellation.Integration.Tests.Oracles;

namespace Sonstellation.Integration.Tests;

/// <summary>
/// Slice 4.0l: the round-trip trims change no answer. Each optimised read is compared, serialised in full, with the read it replaced (kept in
/// <see cref="Oracles"/>) on the fixture with MusicBrainz, Wikimedia and Discogs imported.
/// </summary>
[Trait("Category", "Docker")]
public sealed class CatalogReadOracleTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static readonly JsonSerializerOptions Json = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private NpgsqlDataSource DataSource => factory.Database.Services.GetRequiredService<NpgsqlDataSource>();

    [Fact]
    public async Task The_batched_artist_detail_equals_the_sequential_one_for_every_fixture_artist()
    {
        var graph = new PostgresGraphReadModel(DataSource);
        var batched = new PostgresArtistDetails(DataSource, graph);
        var legacy = new LegacyArtistDetails(DataSource, graph);
        var artists = await ArtistIdsAsync();
        Assert.True(artists.Count > 50, $"fixture has {artists.Count} artists");

        var withBio = 0;
        var withDiscography = 0;
        foreach (var id in artists.Append(Guid.NewGuid()))
        {
            foreach (var language in new[] { "en", "nl" })
            {
                var expected = await legacy.GetAsync(new Mbid(id), language, CancellationToken.None);
                var actual = await batched.GetAsync(new Mbid(id), language, CancellationToken.None);
                var json = JsonSerializer.Serialize(actual, Json);
                Assert.Equal(JsonSerializer.Serialize(expected, Json), json);
                if (actual is not null) Assert.Contains(actual.Artist.Name, json, StringComparison.Ordinal);
                if (actual?.Bio is not null) withBio++;
                if (actual?.Discography.Count > 0) withDiscography++;
            }
        }

        // The comparison must have covered the interesting branches, not only bare artists.
        Assert.True(withBio > 0);
        Assert.True(withDiscography > 0);
    }

    public static TheoryData<int, int?, int> NeighborhoodShapes() => new()
    {
        { 1, null, NeighborhoodQuery.DefaultLimit },
        { 1, 1990, NeighborhoodQuery.DefaultLimit },
        { 1, null, 3 },
        { 2, null, NeighborhoodQuery.DefaultLimit },
        { 2, 1985, 5 },
        { 2, null, 2 },
    };

    // Every lens and every type, with and without each neighbour filter, over the best-connected fixture artists (hubs, so the caps and
    // clusters are exercised) plus artists picked by id order; the full result is compared, version and order included (NFR-02).
    [Theory]
    [MemberData(nameof(NeighborhoodShapes))]
    public async Task The_neighbourhood_read_equals_the_four_statement_one(int depth, int? at, int limit)
    {
        var graph = new PostgresGraphReadModel(DataSource);
        var legacy = new LegacyNeighborhood(DataSource, graph);
        var centres = await NeighborhoodCentresAsync();
        IReadOnlySet<RelationType>[] typeSets =
        [
            Lenses.DefaultTypes(Lens.People),
            Lenses.DefaultTypes(Lens.Sound),
            Lenses.DefaultTypes(Lens.Credits),
            Enum.GetValues<RelationType>().ToHashSet(),
        ];
        NeighbourFilter[] filters =
        [
            NeighbourFilter.None,
            new(new HashSet<GenreFamily> { GenreFamily.Rock, GenreFamily.Metal }, new HashSet<string>(StringComparer.Ordinal), null),
            new(new HashSet<GenreFamily>(), new HashSet<string>(["US", "GB"], StringComparer.Ordinal), null),
            new(new HashSet<GenreFamily>(), new HashSet<string>(StringComparer.Ordinal), new Era(1960, 1979)),
        ];

        var compared = 0;
        var withClusters = 0;
        foreach (var centre in centres)
        {
            foreach (var types in typeSets)
            {
                foreach (var filter in filters)
                {
                    var query = new NeighborhoodQuery(new Mbid(centre), depth, types, at, limit, Lens.People, filter);
                    var expected = await legacy.GetNeighborhoodAsync(query, CancellationToken.None);
                    var actual = await graph.GetNeighborhoodAsync(query, CancellationToken.None);
                    Assert.Equal(JsonSerializer.Serialize(expected, Json), JsonSerializer.Serialize(actual, Json));
                    compared++;
                    if (actual.Clusters.Count > 0) withClusters++;
                }
            }
        }

        Assert.True(compared >= 100, $"compared {compared}");
        Assert.True(withClusters > 0);
    }

    [Fact]
    public async Task An_unknown_centre_is_not_found_in_both_reads()
    {
        var graph = new PostgresGraphReadModel(DataSource);
        var query = new NeighborhoodQuery(new Mbid(Guid.NewGuid()), 1, Lenses.DefaultTypes(Lens.People), null, 10, Lens.People);

        await Assert.ThrowsAsync<KeyNotFoundException>(() => new LegacyNeighborhood(DataSource, graph).GetNeighborhoodAsync(query, CancellationToken.None));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => graph.GetNeighborhoodAsync(query, CancellationToken.None));
    }

    private async Task<List<Guid>> NeighborhoodCentresAsync()
    {
        await using var command = DataSource.CreateCommand("""
            (SELECT x.id FROM (SELECT from_id AS id FROM catalog.relation UNION ALL SELECT to_id FROM catalog.relation) x
             JOIN catalog.artist a ON a.mbid = x.id GROUP BY x.id ORDER BY count(*) DESC, x.id LIMIT 6)
            UNION
            (SELECT mbid FROM catalog.artist ORDER BY mbid LIMIT 3)
            """);
        await using var reader = await command.ExecuteReaderAsync();
        var ids = new List<Guid>();
        while (await reader.ReadAsync()) ids.Add(reader.GetGuid(0));
        return [.. ids.Order()];
    }

    private async Task<List<Guid>> ArtistIdsAsync()
    {
        await using var command = DataSource.CreateCommand("SELECT mbid FROM catalog.artist ORDER BY mbid");
        await using var reader = await command.ExecuteReaderAsync();
        var ids = new List<Guid>();
        while (await reader.ReadAsync()) ids.Add(reader.GetGuid(0));
        return ids;
    }
}
