using Sonstellation.Application.Exploration;
using Sonstellation.Domain.Catalog;
using Sonstellation.Domain.Common;
using Sonstellation.Domain.Exploration;
using static Sonstellation.Application.Tests.PathFinderTests;

namespace Sonstellation.Application.Tests;

// FR-060: breadth-first distances, the 2–4 window, determinism and the budgets.
public sealed class SurpriseFinderTests
{
    private static readonly IReadOnlySet<RelationType> Members = new HashSet<RelationType> { RelationType.MemberOf };

    // 1 — 2 — 3 — 4 — 5 — 6 (a chain): from 1, nodes 3, 4 and 5 are at distance 2, 3 and 4; 2 is too close, 6 too far.
    private static Graph Chain()
    {
        var g = new Graph().Link(1, 2).Link(2, 3).Link(3, 4).Link(4, 5).Link(5, 6);
        foreach (var n in Enumerable.Range(1, 6)) g.Prominence[N(n)] = n / 10.0;
        return g;
    }

    [Fact]
    public async Task The_target_lies_at_distance_two_to_four_and_the_same_seed_repeats_it()
    {
        var g = Chain();
        var finder = new SurpriseFinder(g, g, TimeProvider.System);

        for (var seed = 0; seed < 30; seed++)
        {
            var first = await finder.FindAsync(new Mbid(N(1)), Members, seed, CancellationToken.None);
            var again = await finder.FindAsync(new Mbid(N(1)), Members, seed, CancellationToken.None);

            Assert.Equal(SurpriseOutcome.Found, first.Outcome);
            Assert.InRange(first.Distance!.Value, 2, 4);
            Assert.Equal(first.Target!.Id, again.Target!.Id);
            // Pool = the less prominent half of {3, 4, 5} = {3, 4}.
            Assert.Contains(first.Target.Id.Value, new[] { N(3), N(4) });
            Assert.Equal(3, first.Candidates);
        }
    }

    [Fact]
    public async Task Distances_are_breadth_first_so_a_shortcut_makes_a_node_close()
    {
        // 1 — 2 — 3 — 4 and 1 — 4: node 4 is at distance 1, so only 3 (distance 2) is a candidate.
        var g = new Graph().Link(1, 2).Link(2, 3).Link(3, 4).Link(1, 4);
        foreach (var n in Enumerable.Range(1, 4)) g.Prominence[N(n)] = 0.5;

        var result = await new SurpriseFinder(g, g, TimeProvider.System).FindAsync(new Mbid(N(1)), Members, 5, CancellationToken.None);

        Assert.Equal(N(3), result.Target!.Id.Value);
        Assert.Equal(2, result.Distance);
        Assert.Equal(1, result.Candidates);
    }

    [Fact]
    public async Task An_isolated_centre_has_no_target()
    {
        var g = new Graph().Link(1, 2);
        g.Prominence[N(2)] = 0.5;

        var result = await new SurpriseFinder(g, g, TimeProvider.System).FindAsync(new Mbid(N(1)), Members, 1, CancellationToken.None);

        Assert.Equal(SurpriseOutcome.Isolated, result.Outcome);
        Assert.Null(result.Target);
    }

    [Fact]
    public async Task Only_the_asked_relation_types_are_walked()
    {
        var g = new Graph().Link(1, 2).Link(2, 3, type: RelationType.Credit);
        foreach (var n in Enumerable.Range(1, 3)) g.Prominence[N(n)] = 0.5;

        var result = await new SurpriseFinder(g, g, TimeProvider.System).FindAsync(new Mbid(N(1)), Members, 1, CancellationToken.None);

        Assert.Equal(SurpriseOutcome.Isolated, result.Outcome);
    }

    [Fact]
    public async Task The_node_budget_stops_after_a_whole_level_and_still_picks()
    {
        // A star of 50 neighbours, each with its own leaf: the node budget (10) is passed at level 1, so the leaves are never reached.
        var g = new Graph();
        for (var i = 0; i < 50; i++) g.Link(1, 100 + i).Link(100 + i, 200 + i);
        g.Prominence[N(1)] = 0.5;

        var result = await new SurpriseFinder(g, g, TimeProvider.System).FindAsync(
            new Mbid(N(1)), Members, 1, CancellationToken.None, new SurpriseBudget(10, 1_000_000, 2_000, TimeSpan.FromSeconds(5)));

        Assert.Equal(SurpriseOutcome.Isolated, result.Outcome);
    }

    [Fact]
    public async Task The_frontier_cap_expands_the_first_nodes_by_mbid_only()
    {
        // From 1: neighbours 10 and 11, each with a leaf (20, 21). With a cap of 1 only 10 is expanded: 20 is the only candidate.
        var g = new Graph().Link(1, 10).Link(1, 11).Link(10, 20).Link(11, 21);
        foreach (var n in new[] { 1, 10, 11, 20, 21 }) g.Prominence[N(n)] = 0.5;

        var result = await new SurpriseFinder(g, g, TimeProvider.System).FindAsync(
            new Mbid(N(1)), Members, 3, CancellationToken.None, new SurpriseBudget(1_000, 1_000_000, 1, TimeSpan.FromSeconds(5)));

        Assert.Equal(N(20), result.Target!.Id.Value);
    }

    [Fact]
    public async Task A_hub_cannot_pass_the_row_budget_in_one_read_and_its_level_is_dropped()
    {
        // 1 — 2, and 2 is a hub with 100 leaves. Row budget 50: level 1 reads 1 row; level 2 asks for at most 50 more and gets a full
        // answer, so the level is dropped whole and nothing lies at distance 2.
        var g = new Graph().Link(1, 2);
        for (var i = 0; i < 100; i++) g.Link(2, 100 + i);

        var result = await new SurpriseFinder(g, g, TimeProvider.System).FindAsync(
            new Mbid(N(1)), Members, 1, CancellationToken.None, new SurpriseBudget(1_000, 50, 2_000, TimeSpan.FromSeconds(5)));

        Assert.Equal(SurpriseOutcome.Isolated, result.Outcome);
        Assert.Equal([51, 50], g.RowLimits);
    }

    [Fact]
    public async Task The_node_budget_keeps_the_first_nodes_by_mbid_of_the_level_that_passes_it()
    {
        // From 1: a star of 10 leaves (11–20) at distance 1, each with its own leaf (21–30) at distance 2. Node budget 14: the centre and
        // the 10 neighbours fill 11, so only the first 3 of the second level (21, 22, 23) are kept and the pool is {21, 22}.
        var g = new Graph();
        for (var i = 0; i < 10; i++) g.Link(1, 11 + i).Link(11 + i, 21 + i);
        foreach (var n in Enumerable.Range(21, 10)) g.Prominence[N(n)] = 0.5;

        var budget = new SurpriseBudget(14, 1_000_000, 2_000, TimeSpan.FromSeconds(5));
        var targets = new HashSet<Guid>();
        for (var seed = 0; seed < 40; seed++)
        {
            var result = await new SurpriseFinder(g, g, TimeProvider.System).FindAsync(new Mbid(N(1)), Members, seed, CancellationToken.None, budget);
            Assert.Equal(3, result.Candidates);
            targets.Add(result.Target!.Id.Value);
        }

        Assert.Equal(new HashSet<Guid> { N(21), N(22) }, targets);
    }

    [Fact]
    public async Task Running_out_of_time_is_budget_exceeded_not_a_guess()
    {
        var g = Chain();
        g.BeforeExpand = async ct => await Task.Delay(TimeSpan.FromSeconds(5), ct);

        var result = await new SurpriseFinder(g, g, TimeProvider.System).FindAsync(
            new Mbid(N(1)), Members, 1, CancellationToken.None, new SurpriseBudget(1_000, 1_000_000, 2_000, TimeSpan.FromMilliseconds(50)));

        Assert.Equal(SurpriseOutcome.BudgetExceeded, result.Outcome);
    }

    [Fact]
    public async Task Bad_arguments_are_refused()
    {
        var g = Chain();
        var finder = new SurpriseFinder(g, g, TimeProvider.System);

        await Assert.ThrowsAsync<ArgumentException>(() => finder.FindAsync(new Mbid(N(1)), new HashSet<RelationType>(), 1, CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => finder.FindAsync(new Mbid(N(1)), Members, -1, CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => finder.FindAsync(new Mbid(N(1)), Members, SurpriseRule.MaxSeed + 1, CancellationToken.None));
    }
}
