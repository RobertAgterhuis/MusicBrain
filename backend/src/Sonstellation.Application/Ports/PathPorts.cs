using Sonstellation.Domain.Catalog;
using Sonstellation.Domain.Paths;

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
    /// Every relation the <paramref name="traversal"/> allows touching one of <paramref name="nodes"/>, seen from that node (relations are
    /// walked in both directions). Self-relations are left out. Order does not matter: the search orders its own choices.
    /// </summary>
    Task<IReadOnlyList<AdjacentRelation>> ExpandAsync(IReadOnlyCollection<Guid> nodes, Traversal traversal, CancellationToken cancellationToken);

    /// <summary>
    /// As <see cref="ExpandAsync"/>, but returns at most
    /// <paramref name="maxRows"/> rows (an arbitrary subset when there are more). Callers pass their remaining budget + 1 and treat a full
    /// answer as "over budget", never as the adjacency (NFR-05: one hub cannot make one call unbounded).
    /// </summary>
    Task<IReadOnlyList<AdjacentRelation>> ExpandBoundedAsync(
        IReadOnlyCollection<Guid> nodes, Traversal traversal, int maxRows, CancellationToken cancellationToken);

    Task<IReadOnlyList<Relation>> GetRelationsAsync(IReadOnlyCollection<Guid> relationIds, CancellationToken cancellationToken);

    Task<IReadOnlyList<Artist>> GetArtistsAsync(IReadOnlyCollection<Guid> artistIds, CancellationToken cancellationToken);

    /// <summary>FR-060: the prominence score of each known artist (one round trip, unknown ids left out).</summary>
    Task<IReadOnlyDictionary<Guid, double>> GetProminenceAsync(IReadOnlyCollection<Guid> artistIds, CancellationToken cancellationToken);
}

/// <summary>A relation as an adjacency entry: from the expanded node <see cref="Node"/> to <see cref="Other"/>.</summary>
public readonly record struct AdjacentRelation(Guid Node, Guid Other, Guid Relation, double Confidence);
