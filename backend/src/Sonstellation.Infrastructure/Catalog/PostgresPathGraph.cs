using Npgsql;
using NpgsqlTypes;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Catalog;
using Sonstellation.Domain.Paths;

namespace Sonstellation.Infrastructure.Catalog;

/// <summary>
/// ADR 0002 §4: frontier expansion for path finding on the catalog read model. One round trip per batch, both directions of a relation
/// through the two (node, type) indexes; the search itself (and every ordering decision) lives in <c>PathFinder</c>.
/// </summary>
public sealed class PostgresPathGraph(NpgsqlDataSource dataSource) : IPathGraph
{
    // The writer-credit condition is the SQL twin of Traversal.Allows (D-33, path-rule-v2); a parity test keeps them equal.
    private const string Allowed = "r.type = ANY(@types) AND (@writer_credits OR NOT (r.type = 'credit' AND r.source = 'Discogs' AND r.role = @writer_role))";

    private const string ExpandSql = $"""
        SELECT r.from_id, r.to_id, r.id, r.confidence FROM catalog.relation r
        WHERE r.from_id = ANY(@ids) AND {Allowed} AND r.to_id <> r.from_id
        UNION ALL
        SELECT r.to_id, r.from_id, r.id, r.confidence FROM catalog.relation r
        WHERE r.to_id = ANY(@ids) AND {Allowed} AND r.to_id <> r.from_id
        """;

    public Task<IReadOnlyList<AdjacentRelation>> ExpandAsync(
        IReadOnlyCollection<Guid> nodes, Traversal traversal, CancellationToken cancellationToken) =>
        ReadAdjacencyAsync(nodes, traversal, null, cancellationToken);

    public Task<IReadOnlyList<AdjacentRelation>> ExpandBoundedAsync(
        IReadOnlyCollection<Guid> nodes, Traversal traversal, int maxRows, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxRows);
        return ReadAdjacencyAsync(nodes, traversal, maxRows, cancellationToken);
    }

    private async Task<IReadOnlyList<AdjacentRelation>> ReadAdjacencyAsync(
        IReadOnlyCollection<Guid> nodes, Traversal traversal, int? maxRows, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(nodes);
        ArgumentNullException.ThrowIfNull(traversal);
        if (nodes.Count > IPathGraph.MaxBatch) throw new ArgumentException($"At most {IPathGraph.MaxBatch} nodes per batch.", nameof(nodes));
        await using var command = dataSource.CreateCommand(maxRows is null ? ExpandSql : $"SELECT * FROM ({ExpandSql}) adjacency LIMIT @max_rows");
        if (maxRows is { } max) command.Parameters.AddWithValue("max_rows", max);
        command.Parameters.Add(new NpgsqlParameter("ids", NpgsqlDbType.Array | NpgsqlDbType.Uuid) { Value = nodes.ToArray() });
        command.Parameters.Add(new NpgsqlParameter("types", NpgsqlDbType.Array | NpgsqlDbType.Text)
        {
            Value = traversal.Types.Select(t => t.WireName()).ToArray(),
        });
        command.Parameters.AddWithValue("writer_credits", traversal.WriterCredits);
        command.Parameters.AddWithValue("writer_role", Traversal.WriterRole);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var list = new List<AdjacentRelation>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            list.Add(new AdjacentRelation(reader.GetGuid(0), reader.GetGuid(1), reader.GetGuid(2), reader.GetDouble(3)));
        }

        return list;
    }

    public async Task<IReadOnlyList<Relation>> GetRelationsAsync(IReadOnlyCollection<Guid> relationIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(relationIds);
        await using var command = dataSource.CreateCommand(
            $"SELECT {PostgresGraphReadModel.RelationColumns} FROM catalog.relation r WHERE r.id = ANY(@ids) ORDER BY r.id");
        command.Parameters.AddWithValue("ids", relationIds.ToArray());
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var list = new List<Relation>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false)) list.Add(CatalogMapping.Relation(reader, 0));
        return list;
    }

    public async Task<IReadOnlyList<Artist>> GetArtistsAsync(IReadOnlyCollection<Guid> artistIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(artistIds);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        return await PostgresGraphReadModel.ReadArtistsAsync(connection, [.. artistIds.Distinct()], cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyDictionary<Guid, double>> GetProminenceAsync(IReadOnlyCollection<Guid> artistIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(artistIds);
        await using var command = dataSource.CreateCommand("SELECT mbid, prominence FROM catalog.artist WHERE mbid = ANY(@ids)");
        command.Parameters.Add(new NpgsqlParameter("ids", NpgsqlDbType.Array | NpgsqlDbType.Uuid) { Value = artistIds.Distinct().ToArray() });
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var scores = new Dictionary<Guid, double>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false)) scores[reader.GetGuid(0)] = reader.GetDouble(1);
        return scores;
    }
}
