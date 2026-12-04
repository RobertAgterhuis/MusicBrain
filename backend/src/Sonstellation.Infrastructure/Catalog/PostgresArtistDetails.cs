using Npgsql;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Catalog;
using Sonstellation.Domain.Common;

namespace Sonstellation.Infrastructure.Catalog;

/// <summary>Artist detail reads. Links pass <see cref="SafeUrl"/> a second time (NFR-05): the catalog is community-sourced.</summary>
public sealed class PostgresArtistDetails(NpgsqlDataSource dataSource, IGraphReadModel graph) : IArtistDetails
{
    public const int MaxGenres = 8;

    public async Task<ArtistDetail?> GetAsync(Mbid id, string language, CancellationToken cancellationToken)
    {
        var artist = await graph.FindArtistAsync(id, cancellationToken).ConfigureAwait(false);
        if (artist is null) return null;
        var version = await graph.GetDataVersionAsync(cancellationToken).ConfigureAwait(false);

        var genres = new List<GenreVote>();
        await using (var command = dataSource.CreateCommand(
            "SELECT genre, family, votes, license FROM catalog.artist_genre WHERE artist_mbid = @id ORDER BY votes DESC, genre COLLATE \"C\" LIMIT @max"))
        {
            command.Parameters.AddWithValue("id", id.Value);
            command.Parameters.AddWithValue("max", MaxGenres);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                genres.Add(new GenreVote(reader.GetString(0), Enum.Parse<GenreFamily>(reader.GetString(1)), reader.GetInt32(2), CatalogMapping.License(reader.GetString(3))));
            }
        }

        var links = new List<ExternalLink>();
        await using (var command = dataSource.CreateCommand(
            "SELECT kind, url, source FROM catalog.external_link WHERE subject_id = @id ORDER BY kind, url COLLATE \"C\""))
        {
            command.Parameters.AddWithValue("id", id.Value);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                if (!Enum.TryParse<LinkKind>(reader.GetString(0), out var kind)) kind = LinkKind.Other;
                if (SafeUrl.TryCreate(reader.GetString(1), out var url))
                {
                    links.Add(new ExternalLink(new EntityRef(EntityKind.Artist, id.Value), kind, url!, Enum.Parse<SourceId>(reader.GetString(2))));
                }
            }
        }

        TextSnippet? bio = null;
        await using (var command = dataSource.CreateCommand(
            "SELECT language, title, revision_id, text, url, retrieved_at FROM catalog.artist_text WHERE artist_mbid = @id AND language IN (@lang, 'en') "
            + "ORDER BY (language = @lang) DESC LIMIT 1"))
        {
            command.Parameters.AddWithValue("id", id.Value);
            command.Parameters.AddWithValue("lang", language);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false) && SafeUrl.TryCreate(reader.GetString(4), out var url))
            {
                bio = new TextSnippet(new EntityRef(EntityKind.Artist, id.Value), SourceId.Wikipedia, reader.GetString(0), reader.GetString(1),
                    reader.GetString(2), reader.GetString(3), url!, reader.GetFieldValue<DateTimeOffset>(5));
            }
        }

        return new ArtistDetail(artist with { Genres = [.. genres.Select(g => new GenreRef(g.Name, g.Family))] }, genres, links, bio, version);
    }
}
