using Sonstellation.Application.Ports;
using Sonstellation.Domain.Catalog;
using Sonstellation.Domain.Common;
using Sonstellation.Domain.Exploration;
using Sonstellation.Domain.Paths;

namespace Sonstellation.Application.Exploration;

/// <summary>
/// NFR-05 limits of one surprise. <see cref="Nodes"/> and <see cref="AdjacencyRows"/> depend on the data only, so hitting them is
/// deterministic: the search stops expanding and picks from what it found. <see cref="FrontierCap"/> expands at most that many nodes per level
/// (the first by MBID). <see cref="Time"/> is not deterministic, so running out of time is <see cref="SurpriseOutcome.BudgetExceeded"/>.
/// </summary>
public sealed record SurpriseBudget(int Nodes, long AdjacencyRows, int FrontierCap, TimeSpan Time);

public enum SurpriseOutcome
{
    Found,

    /// <summary>No artist at distance 2–4 over the asked relation types.</summary>
    Isolated,

    BudgetExceeded,
}

public sealed record SurpriseResult(SurpriseOutcome Outcome, Artist? Target, int? Distance, int Candidates, DataVersion DataVersion);

/// <summary>
/// FR-060: breadth-first from the centre to distance <see cref="SurpriseRule.MaxDistance"/> over the asked relation types (both directions),
/// then <see cref="SurpriseRule.Pick"/>. Each level's frontier is expanded in MBID order in batches, so where a data budget stops the search
/// depends on the data alone and the same request gives the same target.
/// </summary>
public sealed class SurpriseFinder(IPathGraph graph, IGraphReadModel readModel, TimeProvider time)
{
    public static readonly SurpriseBudget DefaultBudget = new(Nodes: 30_000, AdjacencyRows: 600_000, FrontierCap: 2_000, Time: TimeSpan.FromSeconds(4));

    public async Task<SurpriseResult> FindAsync(
        Mbid centre, IReadOnlySet<RelationType> types, long seed, CancellationToken cancellationToken, SurpriseBudget? budget = null)
    {
        ArgumentNullException.ThrowIfNull(types);
        if (types.Count == 0) throw new ArgumentException("At least one relation type.", nameof(types));
        if (seed is < 0 or > SurpriseRule.MaxSeed) throw new ArgumentOutOfRangeException(nameof(seed));
        var limits = budget ?? DefaultBudget;
        var version = await readModel.GetDataVersionAsync(cancellationToken).ConfigureAwait(false);
        using var timeout = new CancellationTokenSource(limits.Time, time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        try
        {
            var distance = await WalkAsync(centre.Value, types, limits, linked.Token).ConfigureAwait(false);
            var candidateIds = distance.Where(d => d.Value >= SurpriseRule.MinDistance).Select(d => d.Key).ToList();
            if (candidateIds.Count == 0) return new SurpriseResult(SurpriseOutcome.Isolated, null, null, 0, version);

            var prominence = await graph.GetProminenceAsync(candidateIds, linked.Token).ConfigureAwait(false);
            var candidates = candidateIds.Where(prominence.ContainsKey).Select(id => new SurpriseCandidate(id, distance[id], prominence[id])).ToList();
            if (SurpriseRule.Pick(candidates, centre, seed, version) is not { } pick)
            {
                return new SurpriseResult(SurpriseOutcome.Isolated, null, null, 0, version);
            }

            var target = (await graph.GetArtistsAsync([pick.Id], linked.Token).ConfigureAwait(false)).Single();
            return new SurpriseResult(SurpriseOutcome.Found, target, pick.Distance, candidates.Count, version);
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            return new SurpriseResult(SurpriseOutcome.BudgetExceeded, null, null, 0, version);
        }
    }

    /// <summary>
    /// Distance of every node reached, the centre at 0. Stops early, deterministically, on the node or row budget: every read asks for at
    /// most the remaining rows + 1, and a level that would pass the row budget is dropped whole (its partial answer is an arbitrary subset);
    /// a level that would pass the node budget keeps only its first nodes by MBID.
    /// </summary>
    private async Task<Dictionary<Guid, int>> WalkAsync(Guid centre, IReadOnlySet<RelationType> types, SurpriseBudget limits, CancellationToken cancellationToken)
    {
        // surprise-v1 walks every relation of the asked types, writer credits included (D-33 is about routes).
        var walk = new Traversal(types, WriterCredits: true);
        var distance = new Dictionary<Guid, int> { [centre] = 0 };
        List<Guid> frontier = [centre];
        long rows = 0;
        for (var depth = 1; depth <= SurpriseRule.MaxDistance && frontier.Count > 0; depth++)
        {
            var next = new SortedSet<Guid>();
            foreach (var batch in frontier.Order().Take(limits.FrontierCap).Chunk(IPathGraph.MaxBatch))
            {
                var remaining = limits.AdjacencyRows - rows;
                if (remaining <= 0) return distance;
                var edges = await graph.ExpandBoundedAsync(batch, walk, (int)Math.Min(remaining + 1, int.MaxValue), cancellationToken).ConfigureAwait(false);
                rows += edges.Count;
                if (rows > limits.AdjacencyRows) return distance;
                foreach (var other in edges.Select(e => e.Other))
                {
                    if (!distance.ContainsKey(other)) next.Add(other);
                }

                if (distance.Count + next.Count >= limits.Nodes) break;
            }

            var room = limits.Nodes - distance.Count;
            foreach (var id in next.Take(Math.Max(room, 0))) distance[id] = depth;
            if (distance.Count >= limits.Nodes) return distance;
            frontier = [.. next];
        }

        return distance;
    }
}
