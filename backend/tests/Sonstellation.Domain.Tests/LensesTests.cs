using Sonstellation.Domain.Catalog;
using Sonstellation.Domain.Exploration;

namespace Sonstellation.Domain.Tests;

public sealed class LensesTests
{
    [Fact]
    public void Every_relation_type_has_a_distinct_cap_priority() =>
        Assert.Equal(Enum.GetValues<RelationType>().Length, Enum.GetValues<RelationType>().Select(Lenses.CapPriority).Distinct().Count());

    [Fact]
    public void Every_relation_type_is_reachable_through_some_lens() =>
        Assert.Empty(Enum.GetValues<RelationType>().Except(Enum.GetValues<Lens>().SelectMany(Lenses.DefaultTypes)));

    [Fact]
    public void The_people_lens_never_shows_opinions() =>
        Assert.DoesNotContain(Lenses.DefaultTypes(Lens.People), t => t.IsOpinion());

    [Fact]
    public void Members_win_the_node_cap_over_credits() =>
        Assert.True(Lenses.CapPriority(RelationType.MemberOf) < Lenses.CapPriority(RelationType.Credit));
}
