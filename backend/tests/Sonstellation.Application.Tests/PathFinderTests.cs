using Sonstellation.Application.Paths;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Catalog;
using Sonstellation.Domain.Common;
using Sonstellation.Domain.Exploration;
using Sonstellation.Domain.Paths;

namespace Sonstellation.Application.Tests;

/// <summary>FR-050: bidirectional BFS with the deterministic tie-break of <see cref="PathRules"/>, on small in-memory graphs.</summary>
public sealed class PathFinderTests
{
    private static readonly IReadOnlySet<RelationType> All = PathQuery.AllTypes;

    [Fact]
    public async Task Direct_neighbours_are_one_hop_apart()
    {
        var g = new Graph().Link(1, 2);
        var result = await g.FindAsync(1, 2);

        Assert.Equal(PathOutcome.Found, result.Outcome);
        Assert.Equal([N(1), N(2)], result.Nodes.Select(n => n.Id.Value));
        Assert.Single(result.Hops);
        Assert.Equal(0, result.AlternativeCount);
    }

    [Fact]
    public async Task Fewest_hops_win_over_higher_confidence()
    {
        var g = new Graph().Link(1, 2, 0.5).Link(2, 3, 0.5).Link(1, 4).Link(4, 5).Link(5, 3);
        var result = await g.FindAsync(1, 3);

        Assert.Equal([N(1), N(2), N(3)], result.Nodes.Select(n => n.Id.Value));
    }

    [Fact]
    public async Task Among_equal_hops_the_lowest_cost_wins_even_against_a_smaller_node_id()
    {
        // Via 2 (smaller id) costs 0.5 + 0.5; via 9 costs nothing.
        var g = new Graph().Link(1, 2, 0.5).Link(2, 3, 0.5).Link(1, 9).Link(9, 3);
        var result = await g.FindAsync(1, 3);

        Assert.Equal([N(1), N(9), N(3)], result.Nodes.Select(n => n.Id.Value));
        Assert.Equal(1, result.AlternativeCount);
    }

    [Fact]
    public async Task Equal_cost_falls_back_to_the_smallest_node_sequence()
    {
        var g = new Graph().Link(1, 7).Link(7, 3).Link(1, 4).Link(4, 3);
        var result = await g.FindAsync(1, 3);

        Assert.Equal([N(1), N(4), N(3)], result.Nodes.Select(n => n.Id.Value));
    }

    [Fact]
    public async Task Parallel_relations_of_equal_cost_fall_back_to_the_smallest_relation_id()
    {
        var g = new Graph().Link(1, 2, relation: 900).Link(1, 2, relation: 500).Link(2, 3, relation: 700);
        var result = await g.FindAsync(1, 3);

        Assert.Equal([R(500), R(700)], result.Hops.Select(h => h.Id.Value));
        Assert.Equal(1, result.AlternativeCount);
    }

    [Fact]
    public async Task The_cheapest_relation_wins_between_the_same_two_nodes()
    {
        var g = new Graph().Link(1, 2, 0.6, relation: 100).Link(1, 2, 1.0, relation: 900);
        var result = await g.FindAsync(1, 2);

        Assert.Equal(R(900), Assert.Single(result.Hops).Id.Value);
    }

    [Fact]
    public async Task The_tie_break_holds_on_both_halves_of_a_long_path()
    {
        // 1 → {2,3} → 4 → {5,6} → 7: the search meets in the middle; prefix and suffix each choose their smallest node.
        var g = new Graph().Link(1, 3).Link(1, 2).Link(2, 4).Link(3, 4).Link(4, 6).Link(4, 5).Link(5, 7).Link(6, 7);
        var result = await g.FindAsync(1, 7);

        Assert.Equal([N(1), N(2), N(4), N(5), N(7)], result.Nodes.Select(n => n.Id.Value));
        Assert.Equal(3, result.AlternativeCount);
    }

    [Fact]
    public async Task Hops_follow_the_walking_order_whatever_the_stored_direction()
    {
        // Stored as 2 → 1 and 3 → 2 (e.g. "member of"): the path from 1 to 3 still lists them in walking order.
        var g = new Graph().Link(2, 1, relation: 21).Link(3, 2, relation: 32);
        var result = await g.FindAsync(1, 3);

        Assert.Equal([R(21), R(32)], result.Hops.Select(h => h.Id.Value));
    }

    [Fact]
    public async Task The_same_query_gives_the_same_path_twice()
    {
        var g = new Graph().Link(1, 2).Link(2, 3).Link(1, 4).Link(4, 3).Link(3, 5);
        var first = await g.FindAsync(1, 5);
        var second = await g.FindAsync(1, 5);

        Assert.Equal(first.Id, second.Id);
        Assert.Equal(first.Hops.Select(h => h.Id), second.Hops.Select(h => h.Id));
    }

    [Fact]
    public async Task Disconnected_artists_have_no_path()
    {
        var g = new Graph().Link(1, 2).Link(3, 4);
        var result = await g.FindAsync(1, 4);

        Assert.Equal(PathOutcome.NoPath, result.Outcome);
        Assert.Empty(result.Hops);
        Assert.Empty(result.Nodes);
    }

    [Fact]
    public async Task A_path_longer_than_the_hop_limit_is_no_path()
    {
        var g = new Graph().Link(1, 2).Link(2, 3).Link(3, 4);

        Assert.Equal(PathOutcome.NoPath, (await g.FindAsync(1, 4, maxHops: 2)).Outcome);
        Assert.Equal(PathOutcome.Found, (await g.FindAsync(1, 4, maxHops: 3)).Outcome);
    }

    [Fact]
    public async Task Only_the_requested_relation_types_are_walked()
    {
        var g = new Graph().Link(1, 2, type: RelationType.InfluencedBy);

        Assert.Equal(PathOutcome.NoPath, (await g.FindAsync(1, 2, types: new HashSet<RelationType> { RelationType.MemberOf })).Outcome);
        Assert.Equal(PathOutcome.Found, (await g.FindAsync(1, 2, types: new HashSet<RelationType> { RelationType.InfluencedBy })).Outcome);
    }

    [Fact]
    public async Task Running_out_of_node_budget_is_reported_as_such_not_as_no_path()
    {
        var g = Star();
        var result = await g.FindAsync(1, 2, budget: PathFinder.DefaultBudget with { Nodes = 50 });

        Assert.Equal(PathOutcome.BudgetExceeded, result.Outcome);
    }

    [Fact]
    public async Task The_node_budget_stops_the_search_inside_a_level_not_after_it()
    {
        // 100 neighbours in one expansion: with a budget of 50 the search stops while adding, not after holding all 100.
        var g = Star();
        var result = await g.FindAsync(1, 2, budget: PathFinder.DefaultBudget with { Nodes = 50 });

        Assert.Equal(PathOutcome.BudgetExceeded, result.Outcome);
        Assert.Equal(1, g.BatchSizes.Count(b => b > 0));
    }

    [Fact]
    public async Task Running_out_of_adjacency_rows_is_budget_exceeded()
    {
        var g = Star();
        var result = await g.FindAsync(1, 2, budget: PathFinder.DefaultBudget with { AdjacencyRows = 10 });

        Assert.Equal(PathOutcome.BudgetExceeded, result.Outcome);
    }

    [Fact]
    public async Task Running_out_of_time_is_budget_exceeded()
    {
        var g = Star();
        g.BeforeExpand = ct => Task.Delay(TimeSpan.FromSeconds(30), ct);

        var result = await g.FindAsync(1, 2, budget: PathFinder.DefaultBudget with { Time = TimeSpan.FromMilliseconds(50) });

        Assert.Equal(PathOutcome.BudgetExceeded, result.Outcome);
    }

    [Fact]
    public async Task A_cancelled_request_is_cancelled_not_budget_exceeded()
    {
        var g = Star();
        using var cts = new CancellationTokenSource();
        g.BeforeExpand = async ct =>
        {
            await cts.CancelAsync();
            ct.ThrowIfCancellationRequested();
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => g.FindAsync(1, 2, cancellationToken: cts.Token));
    }

    /// <summary>1 has 100 neighbours (100–199); 199 leads to 2.</summary>
    private static Graph Star()
    {
        var g = new Graph();
        for (var i = 100; i < 200; i++) g.Link(1, i);
        return g.Link(199, 2);
    }

    [Fact]
    public async Task Large_frontiers_are_expanded_in_batches_of_at_most_a_thousand_nodes()
    {
        // Forward frontier 2,500 nodes, backward 1,500: the backward side expands next, in two batches, and touches the forward side.
        var g = new Graph();
        for (var i = 0; i < 2500; i++) g.Link(1, 10_000 + i);
        for (var i = 0; i < 1500; i++) g.Link(2, 20_000 + i);
        g.Link(20_000 + 1499, 10_000 + 2499);

        var result = await g.FindAsync(1, 2);

        Assert.Equal(PathOutcome.Found, result.Outcome);
        Assert.Equal(3, result.Hops.Count);
        Assert.True(g.LargestBatch <= IPathGraph.MaxBatch);
        Assert.Equal([1, 1, 1000, 500], g.BatchSizes);
    }

    [Fact]
    public async Task Alternative_count_saturates_instead_of_overflowing()
    {
        // Six layers of 2,000 parallel relations between consecutive nodes: 2,000^6 paths, far beyond long.
        var g = new Graph();
        var relation = 1_000_000;
        for (var layer = 0; layer < 6; layer++)
        {
            for (var k = 0; k < 2000; k++) g.Link(layer + 1, layer + 2, relation: relation++);
        }

        var result = await g.FindAsync(1, 7);

        Assert.Equal(long.MaxValue - 1, result.AlternativeCount);
    }

    [Fact]
    public async Task A_single_shortest_route_has_no_alternatives()
    {
        var result = await new Graph().Link(1, 2).Link(2, 3).FindAsync(1, 3);

        Assert.Empty(result.Alternatives);
    }

    [Fact]
    public async Task Alternatives_follow_the_chosen_route_in_rule_order_path_alternatives_v1()
    {
        // Five middles; via 2 is dearer than the rest, so it comes last; via 3..6 tie on cost and fall back to node ids.
        var g = new Graph().Link(1, 2, 0.5).Link(2, 7).Link(1, 6).Link(6, 7).Link(1, 4).Link(4, 7).Link(1, 5).Link(5, 7).Link(1, 3).Link(3, 7);
        var result = await g.FindAsync(1, 7);

        Assert.Equal([N(1), N(3), N(7)], result.Nodes.Select(n => n.Id.Value));
        Assert.Equal(4, result.AlternativeCount);
        Assert.Equal(
            [[N(1), N(4), N(7)], [N(1), N(5), N(7)], [N(1), N(6), N(7)]],
            result.Alternatives.Select(a => a.Nodes.Select(n => n.Id.Value).ToList()));
        Assert.All(result.Alternatives, a => Assert.Equal(2, a.Hops.Count));
    }

    [Fact]
    public async Task Fewer_alternatives_than_the_maximum_are_all_returned()
    {
        var g = new Graph().Link(1, 2).Link(2, 4).Link(1, 3).Link(3, 4);
        var result = await g.FindAsync(1, 4);

        var only = Assert.Single(result.Alternatives);
        Assert.Equal([N(1), N(3), N(4)], only.Nodes.Select(n => n.Id.Value));
        Assert.Equal(result.AlternativeCount, result.Alternatives.Count);
    }

    [Fact]
    public async Task Alternatives_on_both_halves_of_a_long_path_combine_prefixes_and_suffixes()
    {
        var g = new Graph().Link(1, 3).Link(1, 2).Link(2, 4).Link(3, 4).Link(4, 6).Link(4, 5).Link(5, 7).Link(6, 7);
        var result = await g.FindAsync(1, 7);

        Assert.Equal(
            [[N(1), N(2), N(4), N(6), N(7)], [N(1), N(3), N(4), N(5), N(7)], [N(1), N(3), N(4), N(6), N(7)]],
            result.Alternatives.Select(a => a.Nodes.Select(n => n.Id.Value).ToList()));
    }

    [Fact]
    public async Task Parallel_relations_make_alternatives_ordered_by_relation_id()
    {
        var g = new Graph().Link(1, 2, relation: 900).Link(1, 2, relation: 500).Link(1, 2, relation: 700).Link(2, 3, relation: 300);
        var result = await g.FindAsync(1, 3);

        Assert.Equal([R(500), R(300)], result.Hops.Select(h => h.Id.Value));
        Assert.Equal(
            [[R(700), R(300)], [R(900), R(300)]],
            result.Alternatives.Select(a => a.Hops.Select(h => h.Id.Value).ToList()));
    }

    [Fact]
    public async Task Alternatives_hold_hops_in_walking_order_and_one_more_node()
    {
        var g = new Graph().Link(2, 1, relation: 21).Link(3, 2, relation: 32).Link(1, 4, relation: 14).Link(4, 3, relation: 43);
        var result = await g.FindAsync(1, 3);

        var alternative = Assert.Single(result.Alternatives);
        Assert.Equal([R(14), R(43)], alternative.Hops.Select(h => h.Id.Value));
        Assert.Equal([N(1), N(4), N(3)], alternative.Nodes.Select(n => n.Id.Value));
    }

    [Fact]
    public async Task A_saturated_count_still_gives_the_next_three_routes_without_enumerating_them()
    {
        // 2,000^6 shortest routes: the k-best selection takes the smallest relation ids, varying the last hop first.
        var g = new Graph();
        var relation = 1_000_000;
        for (var layer = 0; layer < 6; layer++)
        {
            for (var k = 0; k < 2000; k++) g.Link(layer + 1, layer + 2, relation: relation++);
        }

        var result = await g.FindAsync(1, 7);

        Assert.Equal(long.MaxValue - 1, result.AlternativeCount);
        Assert.Equal(3, result.Alternatives.Count);
        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(result.Hops.Take(5).Select(h => h.Id), result.Alternatives[i].Hops.Take(5).Select(h => h.Id));
            Assert.Equal(R(1_010_000 + i + 1), result.Alternatives[i].Hops[5].Id.Value);
        }
    }

    [Fact]
    public async Task Running_out_of_the_alternatives_budget_keeps_the_route_without_alternatives()
    {
        var g = new Graph().Link(1, 2).Link(2, 4).Link(1, 3).Link(3, 4);

        var result = await g.FindAsync(1, 4, budget: PathFinder.DefaultBudget with { AlternativeCandidates = 2 });

        Assert.Equal(PathOutcome.Found, result.Outcome);
        Assert.Equal([N(1), N(2), N(4)], result.Nodes.Select(n => n.Id.Value));
        Assert.Equal(1, result.AlternativeCount);
        Assert.Empty(result.Alternatives);
    }

    [Fact]
    public async Task The_alternatives_budget_is_also_checked_while_combining_at_the_meeting_nodes()
    {
        // Two meeting nodes (2 and 3), each with one prefix, one suffix and one combination: six chains; the sixth is a combination.
        var g = new Graph().Link(1, 2).Link(2, 4).Link(1, 3).Link(3, 4);

        var tight = await g.FindAsync(1, 4, budget: PathFinder.DefaultBudget with { AlternativeCandidates = 5 });
        var enough = await g.FindAsync(1, 4, budget: PathFinder.DefaultBudget with { AlternativeCandidates = 6 });

        Assert.Empty(tight.Alternatives);
        Assert.Single(enough.Alternatives);
    }

    [Fact]
    public async Task A_route_takes_a_discogs_writer_credit_only_when_asked_d33()
    {
        // 1 → 2 is a writer credit on a cover; the other way round is two real hops.
        var g = new Graph()
            .Link(1, 2, 0.8, relation: 1, type: RelationType.Credit, source: SourceId.Discogs, role: "writer")
            .Link(1, 3, relation: 2)
            .Link(3, 2, relation: 3);

        var route = await g.FindAsync(1, 2);
        Assert.Equal([R(2), R(3)], route.Hops.Select(h => h.Id.Value));
        Assert.All(g.Traversals, t => Assert.False(t.WriterCredits));

        var withWriters = await g.FindAsync(1, 2, writerCredits: true);
        Assert.Equal([R(1)], withWriters.Hops.Select(h => h.Id.Value));
        Assert.NotEqual(route.Id, withWriters.Id);
    }

    internal static Guid N(int n) => new($"00000000-0000-0000-0000-{n:D12}");

    private static Guid R(int n) => new($"ffffffff-0000-0000-0000-{n:D12}");

    internal sealed class Graph : IPathGraph, IGraphReadModel
    {
        private readonly List<(Guid From, Guid To, Guid Id, double Confidence, RelationType Type, SourceId Source, string? Role)> _relations = [];
        private int _nextRelation = 1;

        public List<int> BatchSizes { get; } = [];

        public int LargestBatch => BatchSizes.Max();

        public Graph Link(int from, int to, double confidence = 1.0, int? relation = null, RelationType type = RelationType.MemberOf,
            SourceId source = SourceId.MusicBrainz, string? role = null)
        {
            _relations.Add((N(from), N(to), R(relation ?? 500_000 + _nextRelation++), confidence, type, source, role));
            return this;
        }

        public Task<PathResult> FindAsync(int from, int to, int maxHops = PathQuery.DefaultMaxHops, IReadOnlySet<RelationType>? types = null,
            PathBudget? budget = null, bool writerCredits = false, CancellationToken cancellationToken = default) =>
            new PathFinder(this, this, TimeProvider.System).FindAsync(
                new PathQuery(new Mbid(N(from)), new Mbid(N(to)), types ?? All, maxHops, writerCredits), cancellationToken, budget);

        /// <summary>Every traversal an expansion was asked for, in call order.</summary>
        public List<Traversal> Traversals { get; } = [];

        /// <summary>Called before each expansion batch; tests use it to simulate a slow store.</summary>
        public Func<CancellationToken, Task>? BeforeExpand { get; set; }

        /// <summary>Row limits asked for by the limited overload, in call order.</summary>
        public List<int> RowLimits { get; } = [];

        public async Task<IReadOnlyList<AdjacentRelation>> ExpandBoundedAsync(
            IReadOnlyCollection<Guid> nodes, Traversal traversal, int maxRows, CancellationToken cancellationToken)
        {
            RowLimits.Add(maxRows);
            return [.. (await ExpandAsync(nodes, traversal, cancellationToken)).Take(maxRows)];
        }

        public Task<IReadOnlyList<AdjacentRelation>> ExpandAsync(IReadOnlyCollection<Guid> nodes, Traversal traversal, CancellationToken cancellationToken)
        {
            BatchSizes.Add(nodes.Count);
            Traversals.Add(traversal);
            if (BeforeExpand is { } hook) return ExpandAfterAsync(hook, nodes, traversal, cancellationToken);
            var set = nodes.ToHashSet();
            var allowed = _relations.Where(r => traversal.Allows(r.Type, r.Source, r.Role)).ToList();
            IReadOnlyList<AdjacentRelation> edges =
            [
                .. allowed.Where(r => set.Contains(r.From)).Select(r => new AdjacentRelation(r.From, r.To, r.Id, r.Confidence)),
                .. allowed.Where(r => set.Contains(r.To)).Select(r => new AdjacentRelation(r.To, r.From, r.Id, r.Confidence)),
            ];
            return Task.FromResult(edges);
        }

        private async Task<IReadOnlyList<AdjacentRelation>> ExpandAfterAsync(
            Func<CancellationToken, Task> hook, IReadOnlyCollection<Guid> nodes, Traversal traversal, CancellationToken cancellationToken)
        {
            await hook(cancellationToken);
            var saved = BeforeExpand;
            BeforeExpand = null;
            try
            {
                BatchSizes.RemoveAt(BatchSizes.Count - 1);
                Traversals.RemoveAt(Traversals.Count - 1);
                return await ExpandAsync(nodes, traversal, cancellationToken);
            }
            finally
            {
                BeforeExpand = saved;
            }
        }

        public Task<IReadOnlyList<Relation>> GetRelationsAsync(IReadOnlyCollection<Guid> relationIds, CancellationToken cancellationToken)
        {
            IReadOnlyList<Relation> list = [.. _relations.Where(r => relationIds.Contains(r.Id)).Select(r => new Relation(
                new RelationId(r.Id), r.Type, null, new EntityRef(EntityKind.Artist, r.From), new EntityRef(EntityKind.Artist, r.To), Period.Unknown,
                SourceId.MusicBrainz, r.Id.ToString(), LicenseId.Cc0, new Confidence(r.Confidence), new ImportRunId(Guid.Empty), null))];
            return Task.FromResult(list);
        }

        public Task<IReadOnlyList<Artist>> GetArtistsAsync(IReadOnlyCollection<Guid> artistIds, CancellationToken cancellationToken)
        {
            IReadOnlyList<Artist> list = [.. artistIds.Distinct().Select(id => new Artist(new Mbid(id), ArtistKind.Group, id.ToString(), id.ToString(),
                null, null, Period.Unknown, [], null, new Prominence(0.5, "test"), new ExternalIdentifiers(null, null)))];
            return Task.FromResult(list);
        }

        public Task<IReadOnlyDictionary<Guid, double>> GetProminenceAsync(IReadOnlyCollection<Guid> artistIds, CancellationToken cancellationToken)
        {
            IReadOnlyDictionary<Guid, double> scores = artistIds.Distinct().Where(Prominence.ContainsKey).ToDictionary(id => id, id => Prominence[id]);
            return Task.FromResult(scores);
        }

        /// <summary>Prominence per node for the surprise tests; nodes without an entry are unknown artists.</summary>
        public Dictionary<Guid, double> Prominence { get; } = [];

        public Task<DataVersion> GetDataVersionAsync(CancellationToken cancellationToken) => Task.FromResult(new DataVersion("test-v1"));

        public Task<Artist?> FindArtistAsync(Mbid id, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<NeighborhoodResult> GetNeighborhoodAsync(NeighborhoodQuery query, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<LineupMember>> GetLineupAsync(Mbid group, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
