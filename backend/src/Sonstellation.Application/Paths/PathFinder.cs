using Sonstellation.Application.Ports;
using Sonstellation.Domain.Catalog;
using Sonstellation.Domain.Common;
using Sonstellation.Domain.Paths;

namespace Sonstellation.Application.Paths;

/// <summary>
/// Limits of one path search (NFR-05): visited nodes on both sides, adjacency rows read, wall-clock time, and the candidate chains the
/// selection of alternative routes may build (data-only, so the same query always gets the same alternatives).
/// </summary>
public sealed record PathBudget(int Nodes, long AdjacencyRows, TimeSpan Time, int AlternativeCandidates = 250_000);

/// <summary>One shortest route: relations and nodes in walking order (one more node than relations).</summary>
public sealed record PathRoute(IReadOnlyList<Relation> Hops, IReadOnlyList<Artist> Nodes);

/// <summary>
/// FR-050 result: the chosen shortest path (relations and nodes in walking order), how many other shortest paths tie on hops, and up to
/// <see cref="PathAlternatives.MaxAlternatives"/> of them in rule order (<see cref="PathAlternatives.Version"/>).
/// </summary>
public sealed record PathResult(
    PathId Id,
    PathOutcome Outcome,
    IReadOnlyList<Relation> Hops,
    IReadOnlyList<Artist> Nodes,
    long AlternativeCount,
    DataVersion DataVersion)
{
    /// <summary>Further shortest routes after the chosen one, best first; empty when there are none or their selection ran out of budget.</summary>
    public IReadOnlyList<PathRoute> Alternatives { get; init; } = [];
}

/// <summary>
/// FR-050 / ADR 0002 §4: bidirectional breadth-first search in application code, expanding the smaller frontier one full level at a time in
/// batches of <see cref="IPathGraph.MaxBatch"/> nodes. All shortest paths are kept implicitly (every parent at the previous level), so the
/// tie-break of <see cref="PathRules"/> picks among all of them, not among the ones found first.
/// NFR-05: the work of one request is bounded three ways, each checked while expanding (not after a level): visited nodes, adjacency rows
/// read, and wall-clock time. Running out of any of them is <see cref="PathOutcome.BudgetExceeded"/>, never "no path".
/// </summary>
public sealed class PathFinder(IPathGraph graph, IGraphReadModel readModel, TimeProvider time)
{
    /// <summary>Default limits for one search; generous for the full dump (the 50 k6 pairs stay far below them).</summary>
    public static readonly PathBudget DefaultBudget = new(Nodes: 400_000, AdjacencyRows: 3_000_000, Time: TimeSpan.FromSeconds(5));

    public async Task<PathResult> FindAsync(PathQuery query, CancellationToken cancellationToken, PathBudget? budget = null)
    {
        ArgumentNullException.ThrowIfNull(query);
        var limits = budget ?? DefaultBudget;
        var version = await readModel.GetDataVersionAsync(cancellationToken).ConfigureAwait(false);
        var id = PathId.For(query, version);
        using var timeout = new CancellationTokenSource(limits.Time, time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        var search = new Search(query.From.Value, query.To.Value, limits);
        try
        {
            while (search.Forward.Depth + search.Backward.Depth < query.MaxHops)
            {
                var side = search.Forward.Frontier.Count <= search.Backward.Frontier.Count ? search.Forward : search.Backward;
                var other = ReferenceEquals(side, search.Forward) ? search.Backward : search.Forward;
                if (side.Frontier.Count == 0) return Empty(id, PathOutcome.NoPath, version);

                if (!await ExpandAsync(search, side, query.Traversal, linked.Token).ConfigureAwait(false))
                {
                    return Empty(id, PathOutcome.BudgetExceeded, version);
                }

                // The first expansion that touches the other side fixes the distance: every touched node lies at this side's new depth and at
                // the other side's current depth (a touch at a shallower level would have been seen at an earlier expansion), so every
                // shortest path crosses this frontier exactly once, at one of these meeting nodes.
                var meeting = side.Frontier.Where(other.Level.ContainsKey).ToList();
                if (meeting.Count > 0)
                {
                    return await BuildAsync(id, version, search.Forward, search.Backward, meeting, limits, linked.Token).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            return Empty(id, PathOutcome.BudgetExceeded, version);
        }

        return Empty(id, PathOutcome.NoPath, version);
    }

    /// <summary>Expands one level; false as soon as a budget would be exceeded (before the next batch is read, and while adding).</summary>
    private async Task<bool> ExpandAsync(Search search, Side side, Traversal traversal, CancellationToken cancellationToken)
    {
        var depth = side.Depth + 1;
        var next = new List<Guid>();
        foreach (var batch in side.Frontier.Chunk(IPathGraph.MaxBatch))
        {
            var edges = await graph.ExpandAsync(batch, traversal, cancellationToken).ConfigureAwait(false);
            search.AdjacencyRows += edges.Count;
            if (search.AdjacencyRows > search.Budget.AdjacencyRows) return false;
            foreach (var e in edges)
            {
                if (side.Level.TryGetValue(e.Other, out var level))
                {
                    if (level == depth) side.Links[e.Other].Add(new Link(e.Node, e.Relation, PathRules.HopCost(e.Confidence)));
                    continue;
                }

                if (search.Forward.Level.Count + search.Backward.Level.Count >= search.Budget.Nodes) return false;
                side.Level[e.Other] = depth;
                side.Links[e.Other] = [new Link(e.Node, e.Relation, PathRules.HopCost(e.Confidence))];
                next.Add(e.Other);
            }
        }

        side.Depth = depth;
        side.Frontier = next;
        return true;
    }

    private async Task<PathResult> BuildAsync(
        PathId id, DataVersion version, Side forward, Side backward, List<Guid> meeting, PathBudget budget, CancellationToken cancellationToken)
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

        var alternatives = count > 1 ? new Alternatives(forward, backward, budget.AlternativeCandidates).Select(meeting, best!) : [];
        var chains = alternatives.Prepend(best!).ToList();
        var relationIds = chains.SelectMany(c => c.Hops).Select(h => h.Relation).Distinct().ToList();
        var nodeIds = chains.SelectMany(c => c.Hops).Select(h => h.Node).Prepend(forward.Origin).Distinct().ToList();
        var relations = (await graph.GetRelationsAsync(relationIds, cancellationToken).ConfigureAwait(false)).ToDictionary(r => r.Id.Value);
        var artists = (await graph.GetArtistsAsync(nodeIds, cancellationToken).ConfigureAwait(false)).ToDictionary(a => a.Id.Value);
        var routes = chains.Select(c => new PathRoute(
            [.. c.Hops.Select(h => relations[h.Relation])],
            [artists[forward.Origin], .. c.Hops.Select(h => artists[h.Node])])).ToList();
        return new PathResult(id, PathOutcome.Found, routes[0].Hops, routes[0].Nodes, count - 1, version) { Alternatives = routes[1..] };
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

    /// <summary>
    /// Rule path-alternatives-v1: the k best chains per node (k = <see cref="PathAlternatives.Routes"/>), built from the k best of the nodes
    /// one level closer to each origin, then combined at the meeting nodes. Never enumerates every shortest route: the work is at most
    /// k per link plus k² per meeting node, and stops (no alternatives) once <c>maxCandidates</c> chains have been built.
    /// </summary>
    private sealed class Alternatives(Side forward, Side backward, int maxCandidates)
    {
        private const int K = PathAlternatives.Routes;
        private readonly Dictionary<Guid, List<PathChain>> _prefixes = [];
        private readonly Dictionary<Guid, List<PathChain>> _suffixes = [];
        private int _candidates;

        /// <summary>Up to <see cref="PathAlternatives.MaxAlternatives"/> routes after <paramref name="chosen"/>; none when out of budget.</summary>
        public IReadOnlyList<PathChain> Select(List<Guid> meeting, PathChain chosen)
        {
            var best = new List<PathChain>();
            foreach (var m in meeting)
            {
                var prefixes = Prefixes(m);
                var suffixes = Suffixes(m);
                if (prefixes is null || suffixes is null) return [];
                foreach (var prefix in prefixes)
                {
                    foreach (var suffix in suffixes)
                    {
                        if (!Spend()) return [];
                        PathAlternatives.Keep(best, prefix.Concat(suffix), K);
                    }
                }
            }

            return [.. best.Where(c => PathRules.Compare(c, chosen) != 0).Take(PathAlternatives.MaxAlternatives)];
        }

        private List<PathChain>? Prefixes(Guid node)
        {
            if (node == forward.Origin) return [PathChain.Empty];
            if (_prefixes.TryGetValue(node, out var known)) return known;
            var best = new List<PathChain>();
            foreach (var link in forward.Links[node])
            {
                var before = Prefixes(link.From);
                if (before is null) return null;
                foreach (var prefix in before)
                {
                    if (!Spend()) return null;
                    PathAlternatives.Keep(best, prefix.Append(new PathHop(link.Relation, node, link.Cost)), K);
                }
            }

            return _prefixes[node] = best;
        }

        private List<PathChain>? Suffixes(Guid node)
        {
            if (node == backward.Origin) return [PathChain.Empty];
            if (_suffixes.TryGetValue(node, out var known)) return known;
            var best = new List<PathChain>();
            foreach (var link in backward.Links[node])
            {
                var after = Suffixes(link.From);
                if (after is null) return null;
                var hop = PathChain.Empty.Append(new PathHop(link.Relation, link.From, link.Cost));
                foreach (var suffix in after)
                {
                    if (!Spend()) return null;
                    PathAlternatives.Keep(best, hop.Concat(suffix), K);
                }
            }

            return _suffixes[node] = best;
        }

        private bool Spend() => ++_candidates <= maxCandidates;
    }

    /// <summary>A link to a node from the node one level closer to this side's origin.</summary>
    private readonly record struct Link(Guid From, Guid Relation, int Cost);

    private sealed class Search(Guid from, Guid to, PathBudget budget)
    {
        public Side Forward { get; } = new(from);

        public Side Backward { get; } = new(to);

        public PathBudget Budget { get; } = budget;

        public long AdjacencyRows { get; set; }
    }

    private sealed class Side(Guid origin)
    {
        public Guid Origin { get; } = origin;

        public int Depth { get; set; }

        public List<Guid> Frontier { get; set; } = [origin];

        public Dictionary<Guid, int> Level { get; } = new() { [origin] = 0 };

        public Dictionary<Guid, List<Link>> Links { get; } = [];
    }
}
