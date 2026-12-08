using Sonstellation.Domain.Paths;

namespace Sonstellation.Domain.Tests;

/// <summary>FR-050 rule path-alternatives-v1: the k best shortest routes in path-rule-v2 order, kept in a bounded sorted list.</summary>
public sealed class PathAlternativesTests
{
    [Fact]
    public void The_rule_is_versioned_and_returns_three_routes_besides_the_chosen_one()
    {
        Assert.Equal("path-alternatives-v1", PathAlternatives.Version);
        Assert.Equal(3, PathAlternatives.MaxAlternatives);
        Assert.Equal(4, PathAlternatives.Routes);
    }

    [Fact]
    public void Candidates_offered_in_any_order_end_up_sorted_by_cost_then_nodes_then_relations()
    {
        var cheap = Chain((9, 9, 0));
        var smallNode = Chain((9, 1, 10));
        var smallRelation = Chain((1, 2, 10));
        var largeRelation = Chain((5, 2, 10));
        var best = new List<PathChain>();

        foreach (var c in new[] { largeRelation, smallRelation, smallNode, cheap }) Assert.True(PathAlternatives.Keep(best, c, 4));

        Assert.Equal([cheap, smallNode, smallRelation, largeRelation], best);
    }

    [Fact]
    public void A_full_list_keeps_only_the_k_best_and_refuses_a_worse_candidate()
    {
        var best = new List<PathChain>();
        Assert.True(PathAlternatives.Keep(best, Chain((1, 3, 0)), 2));
        Assert.True(PathAlternatives.Keep(best, Chain((1, 5, 0)), 2));

        Assert.False(PathAlternatives.Keep(best, Chain((1, 7, 0)), 2));
        Assert.Equal([Chain((1, 3, 0)), Chain((1, 5, 0))], best, Same);

        Assert.True(PathAlternatives.Keep(best, Chain((1, 4, 0)), 2));
        Assert.Equal([Chain((1, 3, 0)), Chain((1, 4, 0))], best, Same);

        Assert.True(PathAlternatives.Keep(best, Chain((1, 1, 0)), 2));
        Assert.Equal([Chain((1, 1, 0)), Chain((1, 3, 0))], best, Same);
    }

    [Fact]
    public void A_candidate_equal_to_the_last_kept_one_of_a_full_list_is_refused()
    {
        var best = new List<PathChain> { Chain((1, 1, 0)), Chain((1, 2, 0)) };

        Assert.False(PathAlternatives.Keep(best, Chain((1, 2, 0)), 2));
        Assert.Equal(2, best.Count);
    }

    [Fact]
    public void The_same_chain_is_never_kept_twice()
    {
        var best = new List<PathChain> { Chain((1, 1, 0)), Chain((1, 2, 0)), Chain((1, 3, 0)) };

        Assert.False(PathAlternatives.Keep(best, Chain((1, 1, 0)), 4));
        Assert.False(PathAlternatives.Keep(best, Chain((1, 2, 0)), 4));
        Assert.Equal([Chain((1, 1, 0)), Chain((1, 2, 0)), Chain((1, 3, 0))], best, Same);
    }

    [Fact]
    public void Fewer_candidates_than_k_are_all_kept()
    {
        var best = new List<PathChain>();

        Assert.True(PathAlternatives.Keep(best, Chain((2, 2, 0), (3, 3, 0)), 4));
        Assert.True(PathAlternatives.Keep(best, Chain((1, 2, 0), (3, 3, 0)), 4));

        Assert.Equal([Chain((1, 2, 0), (3, 3, 0)), Chain((2, 2, 0), (3, 3, 0))], best, Same);
    }

    [Fact]
    public void A_tie_on_every_node_falls_to_the_relation_ids_position_by_position()
    {
        var best = new List<PathChain>();
        PathAlternatives.Keep(best, Chain((1, 1, 0), (9, 2, 0)), 4);
        PathAlternatives.Keep(best, Chain((1, 1, 0), (2, 2, 0)), 4);
        PathAlternatives.Keep(best, Chain((3, 1, 0), (1, 2, 0)), 4);

        Assert.Equal([Chain((1, 1, 0), (2, 2, 0)), Chain((1, 1, 0), (9, 2, 0)), Chain((3, 1, 0), (1, 2, 0))], best, Same);
    }

    [Fact]
    public void Arguments_are_checked()
    {
        Assert.Throws<ArgumentNullException>(() => PathAlternatives.Keep(null!, PathChain.Empty, 1));
        Assert.Throws<ArgumentNullException>(() => PathAlternatives.Keep([], null!, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => PathAlternatives.Keep([], PathChain.Empty, 0));
        Assert.True(PathAlternatives.Keep([], PathChain.Empty, 1));
    }

    private static readonly IEqualityComparer<PathChain> Same =
        EqualityComparer<PathChain>.Create((a, b) => PathRules.Compare(a!, b!) == 0, c => c.Hops.Count);

    /// <summary>A chain of (relation, node, cost) hops; ids are small numbers for readability.</summary>
    private static PathChain Chain(params (int Relation, int Node, int Cost)[] hops) =>
        hops.Aggregate(PathChain.Empty, (chain, h) => chain.Append(new PathHop(G(h.Relation), G(h.Node), h.Cost)));

    private static Guid G(int n) => new($"00000000-0000-0000-0000-{n:D12}");
}
