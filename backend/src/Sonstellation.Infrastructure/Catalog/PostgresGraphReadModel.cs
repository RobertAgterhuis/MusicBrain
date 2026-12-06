using Npgsql;
using NpgsqlTypes;
using Sonstellation.Application.Exploration;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Catalog;
using Sonstellation.Domain.Common;
using Sonstellation.Domain.Exploration;

namespace Sonstellation.Infrastructure.Catalog;

/// <summary>
/// ADR 0002: the read side of the source graph on PostgreSQL. Deterministic (NFR-02): every ordering ends in a unique key, the time filter is
/// the SQL twin of <see cref="Period.StatusIn"/> (parity-tested), and the node cap follows <see cref="Lenses.CapPriority"/>.
/// </summary>
public sealed class PostgresGraphReadModel(NpgsqlDataSource dataSource, CatalogDataVersion? versions = null) : IGraphReadModel, IDataVersionSource
{
    internal const string ArtistColumns =
        "a.mbid, a.kind, a.name, a.sort_name, a.disambiguation, a.country_code, a.begin_year, a.begin_month, a.begin_day, a.end_year, a.end_month, "
        + "a.end_day, a.ended, a.primary_genre_family, a.prominence, a.prominence_version, a.wikidata_qid";

    internal const string RelationColumns =
        "r.id, r.type, r.role, r.from_kind, r.from_id, r.to_kind, r.to_id, r.begin_year, r.begin_month, r.begin_day, r.end_year, r.end_month, "
        + "r.end_day, r.ended, r.source, r.source_record_id, r.license, r.confidence, r.import_run_id, r.evidence_rule_id, r.evidence_rule_version, "
        + "r.evidence_relation_ids";

    // SQL twin of Period.StatusIn (time-filter-v1): a relation is hidden only when a known date excludes the year — it began after it or ended
    // before it. Active and date-unknown relations both stay; which of the two it is, is decided in C# from the period (one rule, one place).
    internal const string NotInactive =
        "(@at IS NULL OR ((r.begin_year IS NULL OR r.begin_year <= @at) AND (r.end_year IS NULL OR r.end_year >= @at)))";

    // SQL twin of NeighbourFilter.Keeps (neighbour-filter-v1), on the neighbour `a`: genre family and country must match when asked; the era
    // excludes only on a known life-span date. NULL arrays / years mean "no filter".
    internal const string KeepsNeighbour =
        "((@families::text[] IS NULL OR COALESCE(a.primary_genre_family = ANY(@families), false)) AND (@countries::text[] IS NULL OR COALESCE(a.country_code = ANY(@countries), false)) "
        + "AND (@era_from::smallint IS NULL OR ((a.begin_year IS NULL OR a.begin_year <= @era_to::smallint) AND (a.end_year IS NULL OR a.end_year >= @era_from::smallint))))";

    // Slice 4.0l: the node set (rings, ranking, cap) is computed once. Round trip 1 returns the node ids, the clusters and the facets as arrays of
    // one row from one statement (PostgreSQL materialises a CTE that is referenced more than once), plus the year range; round trip 2 reads the
    // nodes' artists and the relations among them by id. Both run in one RepeatableRead snapshot, so they see the same catalogue. Each array
    // keeps the order the earlier per-statement reads had (clusters by type; facets by dimension, count descending, value).
    private static readonly string PlanSql = $"""
        WITH prio(type, p) AS (SELECT * FROM unnest(@types::text[], @prios::int[])),
        edges AS (
            SELECT CASE WHEN r.from_id = @center THEN r.to_id ELSE r.from_id END AS other, r.type, prio.p
            FROM catalog.relation r JOIN prio ON prio.type = r.type
            WHERE (r.from_id = @center OR r.to_id = @center) AND {NotInactive}
        ),
        ring1 AS (
            SELECT e.other, min(e.p) AS p, (array_agg(e.type ORDER BY e.p, e.type))[1] AS best_type
            FROM edges e WHERE e.other <> @center GROUP BY e.other
        ),
        ranked AS (
            SELECT r1.other, r1.best_type, row_number() OVER (ORDER BY r1.p, a.prominence DESC, a.mbid) AS rn
            FROM ring1 r1 JOIN catalog.artist a ON a.mbid = r1.other
            WHERE {KeepsNeighbour}
        ),
        kept1 AS (SELECT other FROM ranked WHERE rn <= @limit),
        ring2 AS (
            SELECT DISTINCT CASE WHEN r.from_id = k.other THEN r.to_id ELSE r.from_id END AS other
            FROM kept1 k JOIN catalog.relation r ON (r.from_id = k.other OR r.to_id = k.other)
            JOIN prio ON prio.type = r.type
            WHERE @depth = 2 AND {NotInactive}
        ),
        ranked2 AS (
            SELECT r2.other, row_number() OVER (ORDER BY a.prominence DESC, a.mbid) AS rn
            FROM ring2 r2 JOIN catalog.artist a ON a.mbid = r2.other
            WHERE r2.other <> @center AND r2.other NOT IN (SELECT other FROM kept1) AND {KeepsNeighbour}
        ),
        nodes AS (SELECT @center AS mbid UNION SELECT other FROM kept1 UNION SELECT other FROM ranked2 WHERE rn <= @limit),
        clusters AS (SELECT best_type, count(*) AS n FROM ranked WHERE rn > @limit GROUP BY best_type),
        facets AS (
            SELECT 'genre' AS dimension, a.primary_genre_family AS value, count(*) AS n FROM ring1 r1 JOIN catalog.artist a ON a.mbid = r1.other
            WHERE a.primary_genre_family IS NOT NULL GROUP BY a.primary_genre_family
            UNION ALL
            SELECT 'country', a.country_code, count(*) FROM ring1 r1 JOIN catalog.artist a ON a.mbid = r1.other
            WHERE a.country_code IS NOT NULL GROUP BY a.country_code
        )
        SELECT (SELECT array_agg(mbid) FROM nodes),
               (SELECT array_agg(best_type ORDER BY best_type) FROM clusters), (SELECT array_agg(n ORDER BY best_type) FROM clusters),
               (SELECT array_agg(dimension ORDER BY dimension, n DESC, value) FROM facets),
               (SELECT array_agg(value ORDER BY dimension, n DESC, value) FROM facets),
               (SELECT array_agg(n ORDER BY dimension, n DESC, value) FROM facets);
        SELECT min(r.begin_year), max(GREATEST(r.begin_year, r.end_year)), bool_or(r.begin_year IS NOT NULL AND r.end_year IS NULL AND NOT r.ended)
        FROM catalog.relation r
        WHERE (r.from_id = @center OR r.to_id = @center) AND r.type = ANY(@types) AND (r.begin_year IS NOT NULL OR r.end_year IS NOT NULL);
        """;

    private static readonly string NodesSql = $"""
        SELECT {ArtistColumns} FROM catalog.artist a WHERE a.mbid = ANY(@nodes) ORDER BY a.mbid;
        SELECT {RelationColumns}
        FROM catalog.relation r
        WHERE r.from_id = ANY(@nodes) AND r.to_id = ANY(@nodes) AND r.type = ANY(@types) AND {NotInactive}
        ORDER BY r.id;
        """;


    /// <summary>Through <see cref="CatalogDataVersion"/> when registered (the API), so a request costs at most one version read; directly otherwise.</summary>
    public Task<DataVersion> GetDataVersionAsync(CancellationToken cancellationToken) =>
        versions is null ? ReadDataVersionAsync(cancellationToken) : versions.GetAsync(cancellationToken);

    public async Task<DataVersion> ReadDataVersionAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT value FROM catalog.data_version WHERE id = 1");
        var value = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return new DataVersion(value as string ?? "empty");
    }

    public async Task<Artist?> FindArtistAsync(Mbid id, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var artists = await ReadArtistsAsync(connection, [id.Value], cancellationToken).ConfigureAwait(false);
        return artists.Count == 0 ? null : artists[0];
    }

    public async Task<NeighborhoodResult> GetNeighborhoodAsync(NeighborhoodQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var types = query.Types.OrderBy(Lenses.CapPriority).ToArray();
        // Before the connection opens: the version read never holds a second pooled connection next to this one.
        var version = await GetDataVersionAsync(cancellationToken).ConfigureAwait(false);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);

        await using var transaction = await connection.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand(PlanSql, connection, transaction);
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

        Guid[] nodeIds;
        var clusters = new List<NeighborhoodCluster>();
        YearRange? years = null;
        var facets = new List<NeighborhoodFacet>();
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            nodeIds = reader.GetFieldValue<Guid[]>(0);
            if (!reader.IsDBNull(1))
            {
                var clusterTypes = reader.GetFieldValue<string[]>(1);
                var clusterCounts = reader.GetFieldValue<long[]>(2);
                for (var i = 0; i < clusterTypes.Length; i++) clusters.Add(new NeighborhoodCluster(RelationTypeOf(clusterTypes[i]), (int)clusterCounts[i]));
            }

            if (!reader.IsDBNull(3))
            {
                var dimensions = reader.GetFieldValue<string[]>(3);
                var values = reader.GetFieldValue<string[]>(4);
                var counts = reader.GetFieldValue<long[]>(5);
                for (var i = 0; i < dimensions.Length; i++) facets.Add(new NeighborhoodFacet(dimensions[i], values[i], (int)counts[i]));
            }

            await reader.NextResultAsync(cancellationToken).ConfigureAwait(false);
            if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false) && !reader.IsDBNull(0))
            {
                years = new YearRange(reader.GetInt16(0), reader.GetInt16(1), !reader.IsDBNull(2) && reader.GetBoolean(2));
            }
        }

        var nodes = new List<Artist>();
        var edges = new List<Relation>();
        await using (var read = new NpgsqlCommand(NodesSql, connection, transaction))
        {
            read.Parameters.Add(new NpgsqlParameter("nodes", NpgsqlDbType.Array | NpgsqlDbType.Uuid) { Value = nodeIds });
            read.Parameters.Add(new NpgsqlParameter("types", NpgsqlDbType.Array | NpgsqlDbType.Text) { Value = types.Select(t => t.WireName()).ToArray() });
            read.Parameters.Add(new NpgsqlParameter("at", NpgsqlDbType.Smallint) { Value = query.At is { } year ? (short)year : DBNull.Value });
            await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false)) nodes.Add(CatalogMapping.Artist(reader, 0));
            await reader.NextResultAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false)) edges.Add(CatalogMapping.Relation(reader, 0));
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        var center = nodes.SingleOrDefault(n => n.Id == query.Center)
            ?? throw new KeyNotFoundException($"Artist {query.Center} not found.");
        return new NeighborhoodResult(center, [.. nodes.Where(n => n.Id != query.Center)], edges,
            [.. clusters.OrderBy(c => Lenses.CapPriority(c.Type))], version, years, facets);
    }

    public async Task<IReadOnlyList<LineupMember>> GetLineupAsync(Mbid group, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var relations = new List<Relation>();
        await using (var command = new NpgsqlCommand(
            $"SELECT {RelationColumns} FROM catalog.relation r WHERE r.to_id = @g AND r.type = 'member_of' ORDER BY r.id", connection))
        {
            command.Parameters.AddWithValue("g", group.Value);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false)) relations.Add(CatalogMapping.Relation(reader, 0));
        }

        if (relations.Count == 0) return [];
        var members = await ReadArtistsAsync(connection, [.. relations.Select(r => r.From.Id).Distinct()], cancellationToken).ConfigureAwait(false);
        return LineupOrder.Order(relations, members.ToDictionary(a => a.Id.Value));
    }

    internal static async Task<IReadOnlyList<Artist>> ReadArtistsAsync(NpgsqlConnection connection, Guid[] ids, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand($"SELECT {ArtistColumns} FROM catalog.artist a WHERE a.mbid = ANY(@ids) ORDER BY a.mbid", connection);
        command.Parameters.AddWithValue("ids", ids);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var list = new List<Artist>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false)) list.Add(CatalogMapping.Artist(reader, 0));
        return list;
    }

    internal static RelationType RelationTypeOf(string wire) => Enum.GetValues<RelationType>().Single(t => t.WireName() == wire);
}
