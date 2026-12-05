using Sonstellation.Domain.Catalog;
using Sonstellation.Domain.Common;
using Sonstellation.Domain.Exploration;

namespace Sonstellation.Domain.Tests;

// FR-060, rule surprise-v1.
public sealed class SurpriseRuleTests
{
    private static readonly Mbid Centre = new(Guid.Parse("00000000-0000-4000-8000-000000000000"));
    private static readonly DataVersion Version = new("mb-test");

    [Fact]
    public void The_pool_is_the_less_prominent_half_at_distance_two_to_four()
    {
        SurpriseCandidate[] candidates =
        [
            C(1, 1, 0.01), // distance 1: never
            C(2, 2, 0.10),
            C(3, 3, 0.90),
            C(4, 4, 0.20),
            C(5, 5, 0.05), // distance 5: never
            C(6, 2, 0.80),
        ];

        Assert.Equal([Id(2), Id(4)], SurpriseRule.Pool(candidates).Select(c => c.Id));
    }

    [Fact]
    public void An_odd_count_keeps_the_middle_one_and_ties_at_the_cut_go_by_mbid()
    {
        Assert.Equal([Id(1), Id(2)], SurpriseRule.Pool([C(3, 2, 0.5), C(1, 2, 0.1), C(2, 2, 0.5)]).Select(c => c.Id));
    }

    [Fact]
    public void The_same_seed_gives_the_same_target_whatever_the_input_order()
    {
        var candidates = Enumerable.Range(1, 40).Select(i => C(i, 2 + (i % 3), i / 100.0)).ToList();

        var a = SurpriseRule.Pick(candidates, Centre, 1979, Version);
        var b = SurpriseRule.Pick(Enumerable.Reverse(candidates), Centre, 1979, Version);

        Assert.NotNull(a);
        Assert.Equal(a, b);
        Assert.Contains(a!.Value, SurpriseRule.Pool(candidates));
    }

    [Fact]
    public void Different_seeds_spread_over_the_pool()
    {
        var candidates = Enumerable.Range(1, 40).Select(i => C(i, 3, i / 100.0)).ToList();

        var targets = Enumerable.Range(0, 200).Select(seed => SurpriseRule.Pick(candidates, Centre, seed, Version)!.Value.Id).ToHashSet();

        Assert.True(targets.Count >= 15, $"only {targets.Count} of 20 pool members reached");
    }

    [Fact]
    public void The_centre_and_the_data_version_are_part_of_the_choice()
    {
        var candidates = Enumerable.Range(1, 40).Select(i => C(i, 3, i / 100.0)).ToList();
        var picks = Enumerable.Range(0, 20).Select(seed => SurpriseRule.Pick(candidates, Centre, seed, Version)).ToList();

        Assert.NotEqual(picks, Enumerable.Range(0, 20).Select(seed => SurpriseRule.Pick(candidates, Centre, seed, new DataVersion("mb-other"))).ToList());
        Assert.NotEqual(picks, Enumerable.Range(0, 20).Select(seed => SurpriseRule.Pick(candidates, new Mbid(Id(99)), seed, Version)).ToList());
    }

    [Fact]
    public void No_candidate_at_distance_two_to_four_means_no_target() =>
        Assert.Null(SurpriseRule.Pick([C(1, 1, 0.1), C(2, 5, 0.1)], Centre, 7, Version));

    [Theory]
    [InlineData(-1L)]
    [InlineData(9_007_199_254_740_992L)]
    public void A_seed_outside_the_safe_integer_range_is_refused(long seed) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => SurpriseRule.Pick([C(1, 2, 0.1)], Centre, seed, Version));

    [Fact]
    public void The_largest_safe_seed_is_accepted() => Assert.NotNull(SurpriseRule.Pick([C(1, 2, 0.1)], Centre, SurpriseRule.MaxSeed, Version));

    [Fact]
    public void Duplicate_candidates_count_once() =>
        Assert.Single(SurpriseRule.Pool([C(1, 2, 0.1), C(1, 2, 0.1)]));

    [Fact]
    public void The_rule_has_a_version() => Assert.Equal("surprise-v1", SurpriseRule.RuleVersion);

    private static Guid Id(int n) => Guid.Parse($"00000000-0000-4000-8000-{n:D12}");

    private static SurpriseCandidate C(int n, int distance, double prominence) => new(Id(n), distance, prominence);
}
