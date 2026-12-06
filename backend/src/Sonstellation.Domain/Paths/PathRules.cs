namespace Sonstellation.Domain.Paths;

/// <summary>
/// FR-050 tie-break (domain model): among the paths with the fewest hops, the lowest total cost Σ(1 − confidence) wins; then the
/// lexicographically smallest sequence of node ids; then of relation ids. Pure and versioned: changing a rule changes <see cref="Version"/>,
/// which is part of every <see cref="PathId"/>. v2 (D-33): Discogs writer credits are out of a route unless the query asks for them
/// (<see cref="Traversal"/>); the ordering itself is unchanged.
/// </summary>
public static class PathRules
{
    public const string Version = "path-rule-v2";

    /// <summary>
    /// Cost of one hop in integer thousandths, so a sum never depends on floating-point addition order: confidence 1.0 → 0, 0.8 → 200.
    /// </summary>
    public static int HopCost(double confidence)
    {
        if (double.IsNaN(confidence) || confidence is < 0 or > 1) throw new ArgumentOutOfRangeException(nameof(confidence));
        return (int)Math.Round((1 - confidence) * 1000, MidpointRounding.AwayFromZero);
    }

    /// <summary>The order of ids in tie-breaks: the canonical hexadecimal text, compared ordinally (the same order as PostgreSQL's uuid).</summary>
    public static int CompareIds(Guid a, Guid b) => string.CompareOrdinal(a.ToString("N"), b.ToString("N"));

    /// <summary>
    /// Orders two candidate chains of equal hop count: cost, then node ids, then relation ids, each compared position by position.
    /// Chains of equal length only — the search compares prefixes that end at the same node and depth, and suffixes likewise.
    /// </summary>
    public static int Compare(PathChain a, PathChain b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        if (a.Hops.Count != b.Hops.Count) throw new ArgumentException("Only chains with the same number of hops are comparable.", nameof(b));
        var byCost = a.Cost.CompareTo(b.Cost);
        if (byCost != 0) return byCost;
        for (var i = 0; i < a.Hops.Count; i++)
        {
            var byNode = CompareIds(a.Hops[i].Node, b.Hops[i].Node);
            if (byNode != 0) return byNode;
        }

        for (var i = 0; i < a.Hops.Count; i++)
        {
            var byRelation = CompareIds(a.Hops[i].Relation, b.Hops[i].Relation);
            if (byRelation != 0) return byRelation;
        }

        return 0;
    }
}

/// <summary>One step of a chain: the relation taken and the node it arrives at.</summary>
public readonly record struct PathHop(Guid Relation, Guid Node, int Cost);

/// <summary>An ordered chain of hops with its total cost; immutable (each extension returns a new chain).</summary>
public sealed class PathChain
{
    public static readonly PathChain Empty = new([], 0);

    private PathChain(IReadOnlyList<PathHop> hops, int cost) => (Hops, Cost) = (hops, cost);

    public IReadOnlyList<PathHop> Hops { get; }

    public int Cost { get; }

    public PathChain Append(PathHop hop) => new([.. Hops, hop], checked(Cost + hop.Cost));

    /// <summary>This chain followed by <paramref name="suffix"/>.</summary>
    public PathChain Concat(PathChain suffix)
    {
        ArgumentNullException.ThrowIfNull(suffix);
        return new PathChain([.. Hops, .. suffix.Hops], checked(Cost + suffix.Cost));
    }
}
