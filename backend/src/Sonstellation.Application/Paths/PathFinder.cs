using Sonstellation.Application.Ports;
using Sonstellation.Domain.Catalog;
using Sonstellation.Domain.Common;
using Sonstellation.Domain.Paths;

namespace Sonstellation.Application.Paths;

/// <summary>FR-050 result: the chosen shortest path (relations and nodes in walking order) and how many other shortest paths tie on hops.</summary>
public sealed record PathResult(
    PathId Id,
    PathOutcome Outcome,
    IReadOnlyList<Relation> Hops,
    IReadOnlyList<Artist> Nodes,
    long AlternativeCount,
    DataVersion DataVersion);

/// <summary>
/// FR-050 / ADR 0002 §4: bidirectional breadth-first search in application code, expanding the smaller frontier one full level at a time in
/// batches of <see cref="IPathGraph.MaxBatch"/> nodes, with a node budget. All shortest paths are kept implicitly (every parent at the
/// previous level), so the tie-break of <see cref="PathRules"/> picks among all of them, not among the ones found first.
/// </summary>
public sealed class PathFinder(IPathGraph graph, IGraphReadModel readModel)
{
    /// <summary>Visited nodes on both sides together before the search gives up with <see cref="PathOutcome.BudgetExceeded"/>.</summary>
    public const int DefaultNodeBudget = 400_000;

    public async Task<PathResult> FindAsync(PathQuery query, CancellationToken cancellationToken, int nodeBudget = DefaultNodeBudget)
    {
        ArgumentNullException.ThrowIfNull(query);
        var version = await readModel.GetDataVersionAsync(cancellationToken).ConfigureAwait(false);
        var id = PathId.For(query, version);
        var forward = new Side(query.From.Value);
        var backward = new Side(query.To.Value);

        while (forward.Depth + backward.Depth < query.MaxHops)
        {
            var side = forward.Frontier.Count <= backward.Frontier.Count ? forward : backward;
            var other = ReferenceEquals(side, forward) ? backward : forward;
            if (side.Frontier.Count == 0) return Empty(id, PathOutcome.NoPath, version);

            await ExpandAsync(side, query.Types, cancellationToken).ConfigureAwait(false);
            if (forward.Level.Count + backward.Level.Count > nodeBudget) return Empty(id, PathOutcome.BudgetExceeded, version);

            // The first expansion that touches the other side fixes the distance: every touched node lies at this side's new depth and at the
            // other side's current depth (a touch at a shallower level would have been seen at an earlier expansion), so every shortest path
            // crosses this frontier exactly once, at one of these meeting nodes.
            var meeting = side.Frontier.Where(other.Level.ContainsKey).ToList();
            if (meeting.Count > 0) return await BuildAsync(id, version, forward, backward, meeting, cancellationToken).ConfigureAwait(false);
        }

        return Empty(id, PathOutcome.NoPath, version);
    }

    private async Task ExpandAsync(Side side, IReadOnlySet<RelationType> types, CancellationToken cancellationToken)
    {
        var depth = side.Depth + 1;
        var next = new List<Guid>();
        foreach (var batch in side.Frontier.Chunk(IPathGraph.MaxBatch))
        {
            var edges = await graph.ExpandAsync(batch, types, cancellationToken).ConfigureAwait(false);
            foreach (var e in edges)
            {
                if (side.Level.TryGetValue(e.Other, out var level))
                {
                    if (level == depth) side.Links[e.Other].Add(new Link(e.Node, e.Relation, PathRules.HopCost(e.Confidence)));
                    continue;
                }

                side.Level[e.Other] = depth;
                side.Links[e.Other] = [new Link(e.Node, e.Relation, PathRules.HopCost(e.Confidence))];
                next.Add(e.Other);
            }
        }

        side.Depth = depth;
        side.Frontier = next;
    }

    private async Task<PathResult> BuildAsync(
        PathId id, DataVersion version, Side forward, Side backward, List<Guid> meeting, CancellationToken cancellationToken)
    {
        PathChain? best = null;
        long count = 0;
        var prefixes = new Dictionary<Guid, (PathChain Chain, long Count)>();
        var suffixes = new Dictionary<Guid, (PathChain Chain, long Count)>();
        foreach (var m in meeting)
        {
            var (prefix, prefixCount) = Prefix(forward, m, prefixes);
            var (suffix, suffixCount) = Suffix(backward, m, suffixes);
            var chain = prefix.Concat(suffix);
            if (best is null || PathRules.Compare(chain, best) < 0) best = chain;
            count = SaturatingAdd(count, SaturatingMultiply(prefixCount, suffixCount));
        }

        var relationIds = best!.Hops.Select(h => h.Relation).ToList();
        var nodeIds = new List<Guid> { forward.Origin };
        nodeIds.AddRange(best.Hops.Select(h => h.Node));

        var relations = (await graph.GetRelationsAsync(relationIds, cancellationToken).ConfigureAwait(false)).ToDictionary(r => r.Id.Value);
        var artists = (await graph.GetArtistsAsync(nodeIds, cancellationToken).ConfigureAwait(false)).ToDictionary(a => a.Id.Value);
        return new PathResult(id, PathOutcome.Found, [.. relationIds.Select(r => relations[r])], [.. nodeIds.Select(n => artists[n])],
            count - 1, version);
    }

    /// <summary>Best chain from the origin of the forward side to <paramref name="node"/>, and how many shortest chains reach it.</summary>
    private static (PathChain Chain, long Count) Prefix(Side side, Guid node, Dictionary<Guid, (PathChain, long)> memo)
    {
        if (node == side.Origin) return (PathChain.Empty, 1);
        if (memo.TryGetValue(node, out var known)) return known;
        PathChain? best = null;
        long count = 0;
        foreach (var link in side.Links[node])
        {
            var (prefix, n) = Prefix(side, link.From, memo);
            var candidate = prefix.Append(new PathHop(link.Relation, node, link.Cost));
            if (best is null || PathRules.Compare(candidate, best) < 0) best = candidate;
            count = SaturatingAdd(count, n);
        }

        return memo[node] = (best!, count);
    }

    /// <summary>Best chain from <paramref name="node"/> to the origin of the backward side (the target), walking towards it.</summary>
    private static (PathChain Chain, long Count) Suffix(Side side, Guid node, Dictionary<Guid, (PathChain, long)> memo)
    {
        if (node == side.Origin) return (PathChain.Empty, 1);
        if (memo.TryGetValue(node, out var known)) return known;
        PathChain? best = null;
        long count = 0;
        foreach (var link in side.Links[node])
        {
            var (suffix, n) = Suffix(side, link.From, memo);
            var candidate = PathChain.Empty.Append(new PathHop(link.Relation, link.From, link.Cost)).Concat(suffix);
            if (best is null || PathRules.Compare(candidate, best) < 0) best = candidate;
            count = SaturatingAdd(count, n);
        }

        return memo[node] = (best!, count);
    }

    private static PathResult Empty(PathId id, PathOutcome outcome, DataVersion version) => new(id, outcome, [], [], 0, version);

    private static long SaturatingAdd(long a, long b) => a > long.MaxValue - b ? long.MaxValue : a + b;

    private static long SaturatingMultiply(long a, long b) => b != 0 && a > long.MaxValue / b ? long.MaxValue : a * b;

    /// <summary>A link to a node from the node one level closer to this side's origin.</summary>
    private readonly record struct Link(Guid From, Guid Relation, int Cost);

    private sealed class Side(Guid origin)
    {
        public Guid Origin { get; } = origin;

        public int Depth { get; set; }

        public List<Guid> Frontier { get; set; } = [origin];

        public Dictionary<Guid, int> Level { get; } = new() { [origin] = 0 };

        public Dictionary<Guid, List<Link>> Links { get; } = [];
    }
}
