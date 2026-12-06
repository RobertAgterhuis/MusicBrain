using Npgsql;
using NpgsqlTypes;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Catalog;
using Sonstellation.Domain.Exploration;
using Sonstellation.Infrastructure.Catalog;

namespace Sonstellation.Integration.Tests.Oracles;

/// <summary>
/// Slice 4.0l oracle: the neighbourhood read as it was before the node set was computed once (the nodes CTE evaluated in four statements of
/// one batch), kept verbatim so the new read can be compared with it on the fixture.
/// </summary>
internal sealed class LegacyNeighborhood(NpgsqlDataSource dataSource, IGraphReadModel graph)
{
    // Shared by the statements of one neighbourhood read; each statement is self-contained and they run in one snapshot.
    private static readonly string NodesCte = $"""
        WITH prio(type, p) AS (SELECT * FROM unnest(@types::text[], @prios::int[])),
        edges AS (
            SELECT CASE WHEN r.from_id = @center THEN r.to_id ELSE r.from_id END AS other, r.type, prio.p
            FROM catalog.relation r JOIN prio ON prio.type = r.type
            WHERE (r.from_id = @center OR r.to_id = @center) AND {PostgresGraphReadModel.NotInactive}
        ),
        ring1 AS (
            SELECT e.other, min(e.p) AS p, (array_agg(e.type ORDER BY e.p, e.type))[1] AS best_type
            FROM edges e WHERE e.other <> @center GROUP BY e.other
        ),
        ranked AS (
            SELECT r1.other, r1.best_type, row_number() OVER (ORDER BY r1.p, a.prominence DESC, a.mbid) AS rn
            FROM ring1 r1 JOIN catalog.artist a ON a.mbid = r1.other
            WHERE {PostgresGraphReadModel.KeepsNeighbour}
        ),
        kept1 AS (SELECT other FROM ranked WHERE rn <= @limit),
        ring2 AS (
            SELECT DISTINCT CASE WHEN r.from_id = k.other THEN r.to_id ELSE r.from_id END AS other
            FROM kept1 k JOIN catalog.relation r ON (r.from_id = k.other OR r.to_id = k.other)
            JOIN prio ON prio.type = r.type
            WHERE @depth = 2 AND {PostgresGraphReadModel.NotInactive}
        ),
        ranked2 AS (
            SELECT r2.other, row_number() OVER (ORDER BY a.prominence DESC, a.mbid) AS rn
            FROM ring2 r2 JOIN catalog.artist a ON a.mbid = r2.other
            WHERE r2.other <> @center AND r2.other NOT IN (SELECT other FROM kept1) AND {PostgresGraphReadModel.KeepsNeighbour}
        ),
        nodes AS (SELECT @center AS mbid UNION SELECT other FROM kept1 UNION SELECT other FROM ranked2 WHERE rn <= @limit)
        """;

    private static readonly string NeighborhoodSql = $"""
        {NodesCte}
        SELECT {PostgresGraphReadModel.ArtistColumns} FROM nodes n JOIN catalog.artist a ON a.mbid = n.mbid ORDER BY a.mbid;
        {NodesCte}
        SELECT best_type, count(*) FROM ranked WHERE rn > @limit GROUP BY best_type ORDER BY best_type;
        {NodesCte}
        SELECT {PostgresGraphReadModel.RelationColumns}
        FROM catalog.relation r JOIN prio ON prio.type = r.type
        WHERE r.from_id IN (SELECT mbid FROM nodes) AND r.to_id IN (SELECT mbid FROM nodes) AND {PostgresGraphReadModel.NotInactive}
        ORDER BY r.id;
        SELECT min(r.begin_year), max(GREATEST(r.begin_year, r.end_year)), bool_or(r.begin_year IS NOT NULL AND r.end_year IS NULL AND NOT r.ended)
        FROM catalog.relation r
        WHERE (r.from_id = @center OR r.to_id = @center) AND r.type = ANY(@types) AND (r.begin_year IS NOT NULL OR r.end_year IS NOT NULL);
        {NodesCte}
        SELECT 'genre', a.primary_genre_family, count(*) FROM ring1 r1 JOIN catalog.artist a ON a.mbid = r1.other
        WHERE a.primary_genre_family IS NOT NULL GROUP BY a.primary_genre_family
        UNION ALL
        SELECT 'country', a.country_code, count(*) FROM ring1 r1 JOIN catalog.artist a ON a.mbid = r1.other
        WHERE a.country_code IS NOT NULL GROUP BY a.country_code
        ORDER BY 1, 3 DESC, 2;
        """;

    public async Task<NeighborhoodResult> GetNeighborhoodAsync(NeighborhoodQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var types = query.Types.OrderBy(Lenses.CapPriority).ToArray();
        // Before the connection opens: the version read never holds a second pooled connection next to this one.
        var version = await graph.GetDataVersionAsync(cancellationToken).ConfigureAwait(false);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);

        await using var transaction = await connection.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand(NeighborhoodSql, connection, transaction);
        command.Parameters.Add(new NpgsqlParameter("center", NpgsqlDbType.Uuid) { Value = query.Center.Value });
        command.Parameters.Add(new NpgsqlParameter("types", NpgsqlDbType.Array | NpgsqlDbType.Text) { Value = types.Select(t => t.WireName()).ToArray() });
        command.Parameters.Add(new NpgsqlParameter("prios", NpgsqlDbType.Array | NpgsqlDbType.Integer) { Value = types.Select(Lenses.CapPriority).ToArray() });
        command.Parameters.Add(new NpgsqlParameter("at", NpgsqlDbType.Smallint) { Value = query.At is { } at ? (short)at : DBNull.Value });
        command.Parameters.Add(new NpgsqlParameter("limit", NpgsqlDbType.Integer) { Value = query.Limit });
        command.Parameters.Add(new NpgsqlParameter("depth", NpgsqlDbType.Integer) { Value = query.Depth });
        var filter = query.Filter;
        command.Parameters.Add(new NpgsqlParameter("families", NpgsqlDbType.Array | NpgsqlDbType.Text)
        {
            Value = filter.GenreFamilies.Count == 0 ? DBNull.Value : filter.GenreFamilies.Select(f => f.ToString()).Order(StringComparer.Ordinal).ToArray(),
        });
        command.Parameters.Add(new NpgsqlParameter("countries", NpgsqlDbType.Array | NpgsqlDbType.Text)
        {
            Value = filter.Countries.Count == 0 ? DBNull.Value : filter.Countries.Order(StringComparer.Ordinal).ToArray(),
        });
        command.Parameters.Add(new NpgsqlParameter("era_from", NpgsqlDbType.Smallint) { Value = filter.Era is { } e1 ? (short)e1.From : DBNull.Value });
        command.Parameters.Add(new NpgsqlParameter("era_to", NpgsqlDbType.Smallint) { Value = filter.Era is { } e2 ? (short)e2.To : DBNull.Value });

        var nodes = new List<Artist>();
        var clusters = new List<NeighborhoodCluster>();
        var edges = new List<Relation>();
        YearRange? years = null;
        var facets = new List<NeighborhoodFacet>();
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false)) nodes.Add(CatalogMapping.Artist(reader, 0));
            await reader.NextResultAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                clusters.Add(new NeighborhoodCluster(PostgresGraphReadModel.RelationTypeOf(reader.GetString(0)), (int)reader.GetInt64(1)));
            }

            await reader.NextResultAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false)) edges.Add(CatalogMapping.Relation(reader, 0));
            await reader.NextResultAsync(cancellationToken).ConfigureAwait(false);
            if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false) && !reader.IsDBNull(0))
            {
                years = new YearRange(reader.GetInt16(0), reader.GetInt16(1), !reader.IsDBNull(2) && reader.GetBoolean(2));
            }

            await reader.NextResultAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                facets.Add(new NeighborhoodFacet(reader.GetString(0), reader.GetString(1), (int)reader.GetInt64(2)));
            }
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        var center = nodes.SingleOrDefault(n => n.Id == query.Center)
            ?? throw new KeyNotFoundException($"Artist {query.Center} not found.");
        return new NeighborhoodResult(center, [.. nodes.Where(n => n.Id != query.Center)], edges,
            [.. clusters.OrderBy(c => Lenses.CapPriority(c.Type))], version, years, facets);
    }

}
