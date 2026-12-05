using Sonstellation.Domain.Catalog;

namespace Sonstellation.Application.Ports;

/// <summary>
/// ADR 0002 §4: what path finding needs from the graph store — frontier expansion in batches, then the full records of the chosen path.
/// Implemented on PostgreSQL in Infrastructure.
/// </summary>
public interface IPathGraph
{
    /// <summary>Largest batch of node ids per <see cref="ExpandAsync"/> call (one SQL round trip).</summary>
    const int MaxBatch = 1000;

    /// <summary>
    /// Every relation of the given types touching one of <paramref name="nodes"/>, seen from that node (relations are walked in both
    /// directions). Self-relations are left out. Order does not matter: the search orders its own choices.
    /// </summary>
    Task<IReadOnlyList<AdjacentRelation>> ExpandAsync(IReadOnlyCollection<Guid> nodes, IReadOnlySet<RelationType> types, CancellationToken cancellationToken);

    Task<IReadOnlyList<Relation>> GetRelationsAsync(IReadOnlyCollection<Guid> relationIds, CancellationToken cancellationToken);

    Task<IReadOnlyList<Artist>> GetArtistsAsync(IReadOnlyCollection<Guid> artistIds, CancellationToken cancellationToken);

    /// <summary>FR-060: the prominence score of each known artist (one round trip, unknown ids left out).</summary>
    Task<IReadOnlyDictionary<Guid, double>> GetProminenceAsync(IReadOnlyCollection<Guid> artistIds, CancellationToken cancellationToken);
}

/// <summary>A relation as an adjacency entry: from the expanded node <see cref="Node"/> to <see cref="Other"/>.</summary>
public readonly record struct AdjacentRelation(Guid Node, Guid Other, Guid Relation, double Confidence);
