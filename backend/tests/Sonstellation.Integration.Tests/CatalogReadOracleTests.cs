using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Sonstellation.Domain.Common;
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

    private async Task<List<Guid>> ArtistIdsAsync()
    {
        await using var command = DataSource.CreateCommand("SELECT mbid FROM catalog.artist ORDER BY mbid");
        await using var reader = await command.ExecuteReaderAsync();
        var ids = new List<Guid>();
        while (await reader.ReadAsync()) ids.Add(reader.GetGuid(0));
        return ids;
    }
}
