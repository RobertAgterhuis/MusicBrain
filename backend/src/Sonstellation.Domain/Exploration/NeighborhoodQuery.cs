using Sonstellation.Domain.Catalog;
using Sonstellation.Domain.Common;

namespace Sonstellation.Domain.Exploration;

public enum Lens { People, Sound, Credits }

/// <summary>FR-002/FR-013/FR-021/FR-030: a validated neighbourhood request. Validation happens here, at the boundary of the domain.</summary>
public sealed record NeighborhoodQuery
{
    public const int DefaultLimit = 40;
    public const int MaxLimit = 200;
    public const int MaxDepth = 2;

    public NeighborhoodQuery(Mbid center, int depth, IReadOnlySet<RelationType> types, int? at, int limit, Lens lens, NeighbourFilter? filter = null)
    {
        if (depth is < 1 or > MaxDepth) throw new ArgumentOutOfRangeException(nameof(depth));
        if (limit is < 1 or > MaxLimit) throw new ArgumentOutOfRangeException(nameof(limit));
        if (at is < 1000 or > 2100) throw new ArgumentOutOfRangeException(nameof(at));
        ArgumentNullException.ThrowIfNull(types);
        if (types.Count == 0) throw new ArgumentException("At least one relation type.", nameof(types));
        (Center, Depth, Types, At, Limit, Lens, Filter) = (center, depth, types, at, limit, lens, filter ?? NeighbourFilter.None);
    }

    public Mbid Center { get; }
    public int Depth { get; }
    public IReadOnlySet<RelationType> Types { get; }
    public int? At { get; }
    public int Limit { get; }
    public Lens Lens { get; }

    /// <summary>FR-021: filters on the neighbours (genre family, country, era).</summary>
    public NeighbourFilter Filter { get; }
}
