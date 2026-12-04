using Npgsql;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Catalog;
using Sonstellation.Domain.Common;

namespace Sonstellation.Infrastructure.Catalog;

/// <summary>
/// FR-001 / ADR 0003: typeahead over catalog.artist_search_term. The query is normalised by the same SQL expression as at ingest.
/// Ranking is deterministic: exact match (3) &gt; prefix (2 + similarity) &gt; trigram similarity, then prominence, then MBID.
/// </summary>
public sealed class PostgresArtistSearch(NpgsqlDataSource dataSource) : IArtistSearch
{
    // Kept in one place with the ingest expression in project.sql; a test asserts both normalise the same inputs alike.
    internal const string NormaliseSql =
        "btrim(regexp_replace(regexp_replace(lower(unaccent({0})), '[''’`]', '', 'g'), '[^[:alnum:]]+', ' ', 'g'))";

    private static readonly string Sql = $"""
        WITH q AS (SELECT {NormaliseSql.Replace("{0}", "@q", StringComparison.Ordinal)} AS n),
        cand AS (
            SELECT t.artist_mbid,
                   CASE WHEN t.normalised = q.n THEN 3.0
                        WHEN t.normalised LIKE q.n || '%' THEN 2.0 + similarity(t.normalised, q.n)
                        ELSE similarity(t.normalised, q.n) END AS score
            FROM catalog.artist_search_term t, q
            WHERE q.n <> '' AND (t.normalised LIKE q.n || '%' OR (length(q.n) >= 3 AND t.normalised % q.n))
        ),
        best AS (SELECT artist_mbid, max(score) AS score FROM cand GROUP BY artist_mbid)
        SELECT a.mbid, a.name, a.kind, a.disambiguation, a.country_code, a.begin_year, a.begin_month, a.begin_day,
               a.end_year, a.end_month, a.end_day, a.ended, a.primary_genre_family, b.score
        FROM best b JOIN catalog.artist a ON a.mbid = b.artist_mbid
        ORDER BY b.score DESC, a.prominence DESC, a.mbid
        LIMIT @limit
        """;

    public async Task<IReadOnlyList<ArtistSearchHit>> SearchAsync(string query, int limit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        // Pin the trigram threshold per query so results never depend on server configuration (NFR-02).
        await using (var set = new NpgsqlCommand("SET LOCAL pg_trgm.similarity_threshold = 0.3", connection, transaction))
        {
            await set.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await using var command = new NpgsqlCommand(Sql, connection, transaction);
        command.Parameters.AddWithValue("q", query);
        command.Parameters.AddWithValue("limit", limit);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var hits = new List<ArtistSearchHit>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            hits.Add(new ArtistSearchHit(
                new Mbid(reader.GetGuid(0)),
                reader.GetString(1),
                Enum.Parse<ArtistKind>(reader.GetString(2)),
                reader.IsDBNull(3) ? null : reader.GetString(3),
                reader.IsDBNull(4) ? null : reader.GetString(4),
                Rows.Period(reader, 5),
                reader.IsDBNull(12) ? null : Enum.Parse<GenreFamily>(reader.GetString(12)),
                Convert.ToDouble(reader.GetValue(13), System.Globalization.CultureInfo.InvariantCulture)));
        }

        return hits;
    }
}

internal static class Rows
{
    /// <summary>
    /// Reads begin y/m/d, end y/m/d, ended from seven consecutive columns starting at <paramref name="first"/>. A date outside what
    /// <see cref="PartialDate"/> accepts (e.g. year 0 or BCE in MusicBrainz) is read as unknown rather than failing the whole read.
    /// </summary>
    public static Period Period(NpgsqlDataReader r, int first) => new(Date(r, first), Date(r, first + 3), r.GetBoolean(first + 6));

    private static PartialDate? Date(NpgsqlDataReader r, int i)
    {
        if (r.IsDBNull(i)) return null;
        var year = (int)r.GetInt16(i);
        int? month = r.IsDBNull(i + 1) ? null : r.GetInt16(i + 1);
        int? day = month is null || r.IsDBNull(i + 2) ? null : r.GetInt16(i + 2);
        return year is >= 1 and <= 9999 && month is null or (>= 1 and <= 12) && day is null or (>= 1 and <= 31)
            ? new PartialDate(year, month, day)
            : null;
    }
}
