using Npgsql;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Catalog;
using Sonstellation.Domain.Common;

namespace Sonstellation.Infrastructure.Catalog;

/// <summary>Artist detail reads. Links pass <see cref="SafeUrl"/> a second time (NFR-05): the catalog is community-sourced.</summary>
public sealed class PostgresArtistDetails(NpgsqlDataSource dataSource, IGraphReadModel graph) : IArtistDetails, IArtistLinks
{
    /// <summary>The link kinds a listening list uses (FR-095, D-05); other kinds are not read.</summary>
    private static readonly string[] StreamingKinds = [nameof(LinkKind.YouTube), nameof(LinkKind.Spotify), nameof(LinkKind.Deezer)];

    /// <summary>FR-095: the streaming links of a map's artists in one statement; each URL passes <see cref="SafeUrl"/> as on the artist page.</summary>
    public async Task<IReadOnlyDictionary<Guid, IReadOnlyList<ExternalLink>>> GetLinksAsync(IReadOnlyList<Guid> artists, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(artists);
        var result = new Dictionary<Guid, IReadOnlyList<ExternalLink>>();
        if (artists.Count == 0) return result;
        var lists = new Dictionary<Guid, List<ExternalLink>>();
        await using var command = dataSource.CreateCommand(
            "SELECT subject_id, kind, url, source FROM catalog.external_link WHERE subject_id = ANY(@ids) AND kind = ANY(@kinds) ORDER BY subject_id, kind, url COLLATE \"C\"");
        command.Parameters.AddWithValue("ids", artists.Distinct().ToArray());
        command.Parameters.AddWithValue("kinds", StreamingKinds);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var id = reader.GetGuid(0);
            // A row this build cannot read (new kind or source) is skipped, not a failed playlist.
            if (!Enum.TryParse<LinkKind>(reader.GetString(1), out var kind) || !Enum.TryParse<SourceId>(reader.GetString(3), out var source)) continue;
            if (!SafeUrl.TryCreate(reader.GetString(2), out var url)) continue;
            if (!lists.TryGetValue(id, out var list)) lists[id] = list = [];
            list.Add(new ExternalLink(new EntityRef(EntityKind.Artist, id), kind, url!, source));
        }

        foreach (var (id, list) in lists) result[id] = list;
        return result;
    }

    public const int MaxGenres = 8;

    /// <summary>
    /// One round trip (slice 4.0l): artist, genres, links, bio and the discography page are five statements of one batch, read in one snapshot;
    /// the data version comes from <see cref="IGraphReadModel.GetDataVersionAsync"/> (kept a few seconds). An unknown artist answers null.
    /// </summary>
    public async Task<ArtistDetail?> GetAsync(Mbid id, string language, CancellationToken cancellationToken)
    {
        var version = await graph.GetDataVersionAsync(cancellationToken).ConfigureAwait(false);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, cancellationToken).ConfigureAwait(false);
        await using var batch = new NpgsqlBatch(connection, transaction);
        batch.BatchCommands.Add(Statement($"SELECT {PostgresGraphReadModel.ArtistColumns} FROM catalog.artist a WHERE a.mbid = $1", id.Value));
        batch.BatchCommands.Add(Statement(
            "SELECT genre, family, votes, license FROM catalog.artist_genre WHERE artist_mbid = $1 ORDER BY votes DESC, genre COLLATE \"C\" LIMIT $2",
            id.Value, MaxGenres));
        batch.BatchCommands.Add(Statement("SELECT kind, url, source FROM catalog.external_link WHERE subject_id = $1 ORDER BY kind, url COLLATE \"C\"", id.Value));
        batch.BatchCommands.Add(Statement(
            "SELECT language, title, revision_id, text, url, retrieved_at FROM catalog.artist_text WHERE artist_mbid = $1 AND language IN ($2, 'en') "
            + "ORDER BY (language = $2) DESC LIMIT 1", id.Value, language));
        batch.BatchCommands.Add(Statement(DiscographySql, id.Value, MaxDiscography));

        Artist? artist = null;
        var genres = new List<GenreVote>();
        var links = new List<ExternalLink>();
        TextSnippet? bio = null;
        var discography = new List<ReleaseGroup>();
        var total = 0;
        await using (var reader = await batch.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false)) artist = CatalogMapping.Artist(reader, 0);
            if (artist is null) return null;

            await reader.NextResultAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                genres.Add(new GenreVote(reader.GetString(0), Enum.Parse<GenreFamily>(reader.GetString(1)), reader.GetInt32(2), CatalogMapping.License(reader.GetString(3))));
            }

            await reader.NextResultAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                if (!Enum.TryParse<LinkKind>(reader.GetString(0), out var kind)) kind = LinkKind.Other;
                if (SafeUrl.TryCreate(reader.GetString(1), out var url))
                {
                    links.Add(new ExternalLink(new EntityRef(EntityKind.Artist, id.Value), kind, url!, Enum.Parse<SourceId>(reader.GetString(2))));
                }
            }

            await reader.NextResultAsync(cancellationToken).ConfigureAwait(false);
            if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false) && SafeUrl.TryCreate(reader.GetString(4), out var bioUrl))
            {
                bio = new TextSnippet(new EntityRef(EntityKind.Artist, id.Value), SourceId.Wikipedia, reader.GetString(0), reader.GetString(1),
                    reader.GetString(2), reader.GetString(3), bioUrl!, reader.GetFieldValue<DateTimeOffset>(5));
            }

            await reader.NextResultAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                total = reader.GetInt32(7);
                discography.Add(new ReleaseGroup(new Mbid(reader.GetGuid(0)), reader.GetString(1), Enum.Parse<ReleaseKind>(reader.GetString(2)),
                    FirstReleased(reader), reader.GetString(6)));
            }
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new ArtistDetail(artist with { Genres = [.. genres.Select(g => new GenreRef(g.Name, g.Family))] }, genres, links, bio, version)
        {
            Discography = discography,
            DiscographyTotal = total,
        };
    }

    private static NpgsqlBatchCommand Statement(string sql, params object[] values)
    {
        var command = new NpgsqlBatchCommand(sql);
        foreach (var value in values) command.Parameters.Add(new NpgsqlParameter { Value = value });
        return command;
    }

    /// <summary>FR-040: discography page size. "Various Artists" has ~300 k release groups; the page shows the first of them in order.</summary>
    public const int MaxDiscography = 100;

    // Order: discography-order-v1, precomputed at ingest as artist_release_group.position (NFR-02). A page is an index range scan on
    // (artist_mbid, position) and the total one probe at the top of that range, so Various Artists costs the same as anyone (NFR-01).
    private const string DiscographySql = """
        SELECT g.mbid, g.title, g.kind, g.first_year, g.first_month, g.first_day, g.artist_credit,
               (SELECT coalesce(max(m.position), 0) FROM catalog.artist_release_group m WHERE m.artist_mbid = $1) AS total
        FROM catalog.artist_release_group a JOIN catalog.release_group g ON g.mbid = a.release_group_mbid
        WHERE a.artist_mbid = $1
        ORDER BY a.position
        LIMIT $2
        """;

    private static PartialDate? FirstReleased(NpgsqlDataReader r)
    {
        if (r.IsDBNull(3)) return null;
        var year = (int)r.GetInt16(3);
        int? month = r.IsDBNull(4) ? null : r.GetInt16(4);
        int? day = month is null || r.IsDBNull(5) ? null : r.GetInt16(5);
        return year is >= 1 and <= 9999 && month is null or (>= 1 and <= 12) && day is null or (>= 1 and <= 31) ? new PartialDate(year, month, day) : null;
    }
}
