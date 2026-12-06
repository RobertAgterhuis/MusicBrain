using Sonstellation.Domain.Catalog;
using Sonstellation.Domain.Common;
using Sonstellation.Domain.Paths;

namespace Sonstellation.Domain.Tests;

/// <summary>FR-050: the versioned tie-break and the path query boundary.</summary>
public sealed class PathRulesTests
{
    private static readonly Mbid A = new(new Guid("00000000-0000-0000-0000-000000000001"));
    private static readonly Mbid B = new(new Guid("00000000-0000-0000-0000-000000000002"));

    [Theory]
    [InlineData(1.0, 0)]
    [InlineData(0.8, 200)]
    [InlineData(0.0, 1000)]
    [InlineData(0.75, 250)]
    [InlineData(0.9375, 63)] // 62.5 rounds half away from zero (63), not to even (62); 0.9375 is exact in binary
    public void Hop_cost_is_one_minus_confidence_in_thousandths(double confidence, int expected) =>
        Assert.Equal(expected, PathRules.HopCost(confidence));

    [Theory]
    [InlineData(-0.01)]
    [InlineData(1.01)]
    [InlineData(double.NaN)]
    public void Hop_cost_rejects_a_confidence_outside_zero_to_one(double confidence) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => PathRules.HopCost(confidence));

    [Fact]
    public void Ids_compare_like_postgresql_uuids_not_like_dotnet_guids()
    {
        // .NET's Guid.CompareTo reads the first field as a little-endian int; the text (and PostgreSQL) order is by hex digits.
        var low = new Guid("00000001-0000-0000-0000-000000000000");
        var high = new Guid("00000100-0000-0000-0000-000000000000");

        Assert.True(PathRules.CompareIds(low, high) < 0);
        Assert.True(PathRules.CompareIds(high, low) > 0);
        Assert.Equal(0, PathRules.CompareIds(low, low));
    }

    [Fact]
    public void Cost_decides_before_node_ids_and_node_ids_before_relation_ids()
    {
        var cheapButLarger = PathChain.Empty.Append(new PathHop(G(9), G(9), 0));
        var dearButSmaller = PathChain.Empty.Append(new PathHop(G(1), G(1), 10));
        Assert.True(PathRules.Compare(cheapButLarger, dearButSmaller) < 0);

        var smallNodeLargeRelation = PathChain.Empty.Append(new PathHop(G(9), G(1), 0));
        var largeNodeSmallRelation = PathChain.Empty.Append(new PathHop(G(1), G(2), 0));
        Assert.True(PathRules.Compare(smallNodeLargeRelation, largeNodeSmallRelation) < 0);

        var sameNodeSmallRelation = PathChain.Empty.Append(new PathHop(G(1), G(1), 0));
        Assert.True(PathRules.Compare(sameNodeSmallRelation, smallNodeLargeRelation) < 0);
        Assert.Equal(0, PathRules.Compare(sameNodeSmallRelation, PathChain.Empty.Append(new PathHop(G(1), G(1), 0))));
    }

    [Fact]
    public void Chains_of_different_length_are_not_comparable()
    {
        var one = PathChain.Empty.Append(new PathHop(G(1), G(1), 0));
        Assert.Throws<ArgumentException>(() => PathRules.Compare(one, PathChain.Empty));
    }

    [Fact]
    public void Concatenation_keeps_order_and_adds_cost()
    {
        var prefix = PathChain.Empty.Append(new PathHop(G(1), G(2), 100));
        var suffix = PathChain.Empty.Append(new PathHop(G(3), G(4), 50));
        var chain = prefix.Concat(suffix);

        Assert.Equal([G(2), G(4)], chain.Hops.Select(h => h.Node));
        Assert.Equal(150, chain.Cost);
    }

    [Fact]
    public void A_query_needs_two_different_artists_a_type_and_a_hop_limit_of_one_to_six()
    {
        var types = new HashSet<RelationType> { RelationType.MemberOf };
        Assert.Throws<ArgumentException>(() => new PathQuery(A, A, types));
        Assert.Throws<ArgumentException>(() => new PathQuery(A, B, new HashSet<RelationType>()));
        Assert.Throws<ArgumentNullException>(() => new PathQuery(A, B, null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PathQuery(A, B, types, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PathQuery(A, B, types, 7));
        Assert.Equal(6, new PathQuery(A, B, types).MaxHops);
    }

    [Fact]
    public void Path_id_depends_on_query_and_data_version_but_not_on_the_order_of_types()
    {
        var v1 = new DataVersion("v1");
        var ab = new PathQuery(A, B, new HashSet<RelationType> { RelationType.MemberOf, RelationType.Credit });
        var ba = new PathQuery(A, B, new HashSet<RelationType> { RelationType.Credit, RelationType.MemberOf });

        Assert.Equal(PathId.For(ab, v1), PathId.For(ba, v1));
        Assert.NotEqual(PathId.For(ab, v1), PathId.For(ab, new DataVersion("v2")));
        Assert.NotEqual(PathId.For(ab, v1), PathId.For(new PathQuery(B, A, ab.Types), v1));
        Assert.NotEqual(PathId.For(ab, v1), PathId.For(new PathQuery(A, B, ab.Types, 3), v1));
        Assert.NotEqual(PathId.For(ab, v1), PathId.For(new PathQuery(A, B, ab.Types, writerCredits: true), v1));
        Assert.Matches("^[0-9a-f]{32}$", PathId.For(ab, v1).Value);
        Assert.Equal(PathId.For(ab, v1).Value, PathId.For(ab, v1).ToString());
    }

    [Fact]
    public void All_types_covers_every_relation_type() =>
        Assert.Equal(Enum.GetValues<RelationType>().Length, PathQuery.AllTypes.Count);

    private static Guid G(int n) => new($"00000000-0000-0000-0000-{n:D12}");

    [Fact]
    public void Rule_version_two_leaves_writer_credits_out_of_a_route_by_default_d33()
    {
        Assert.Equal("path-rule-v2", PathRules.Version);
        var query = new PathQuery(A, B, PathQuery.AllTypes);
        Assert.False(query.WriterCredits);
        Assert.False(query.Traversal.WriterCredits);
        Assert.Same(PathQuery.AllTypes, query.Traversal.Types);
        Assert.True(new PathQuery(A, B, PathQuery.AllTypes, writerCredits: true).Traversal.WriterCredits);
        Assert.Equal("writer", Traversal.WriterRole);
    }

    // MC/DC over Traversal.Allows: each condition flips the outcome on its own.
    [Theory]
    [InlineData(RelationType.Credit, SourceId.Discogs, "writer", false, false)] // the excluded case
    [InlineData(RelationType.Credit, SourceId.Discogs, "writer", true, true)] // asked for writer credits
    [InlineData(RelationType.Credit, SourceId.Discogs, "producer", false, true)] // another role
    [InlineData(RelationType.Credit, SourceId.MusicBrainz, "writer", false, true)] // another source
    [InlineData(RelationType.Collaboration, SourceId.Discogs, "writer", false, true)] // another type
    [InlineData(RelationType.Credit, SourceId.Discogs, null, false, true)] // no role
    public void A_traversal_skips_only_discogs_writer_credits_unless_asked_d33(RelationType type, SourceId source, string? role, bool writers, bool allowed) =>
        Assert.Equal(allowed, new Traversal(PathQuery.AllTypes, writers).Allows(type, source, role));

    [Fact]
    public void A_traversal_never_allows_a_type_that_was_not_asked_for() =>
        Assert.False(new Traversal(new HashSet<RelationType> { RelationType.MemberOf }, true).Allows(RelationType.Credit, SourceId.Discogs, "producer"));
}
