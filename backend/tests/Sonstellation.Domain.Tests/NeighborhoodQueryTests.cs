using Sonstellation.Domain.Catalog;
using Sonstellation.Domain.Common;
using Sonstellation.Domain.Exploration;

namespace Sonstellation.Domain.Tests;

public sealed class NeighborhoodQueryTests
{
    private static readonly Mbid Center = Mbid.Parse("c3b3f3b0-1d6b-4e6c-9a0a-2b1f6d7e8a9b");
    private static readonly HashSet<RelationType> Members = [RelationType.MemberOf];

    [Fact]
    public void Valid_query_keeps_its_values()
    {
        var q = new NeighborhoodQuery(Center, 2, Members, 1994, NeighborhoodQuery.DefaultLimit, Lens.People);

        Assert.Equal((2, 1994, 40), (q.Depth, q.At!.Value, q.Limit));
    }

    [Theory]
    [InlineData(0, 40, null)]
    [InlineData(3, 40, null)]
    [InlineData(1, 0, null)]
    [InlineData(1, 201, null)]
    [InlineData(1, 40, 999)]
    [InlineData(1, 40, 2101)]
    public void Out_of_range_values_are_rejected(int depth, int limit, int? at) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new NeighborhoodQuery(Center, depth, Members, at, limit, Lens.People));

    [Fact]
    public void At_least_one_relation_type_is_required() =>
        Assert.Throws<ArgumentException>(() => new NeighborhoodQuery(Center, 1, new HashSet<RelationType>(), null, 40, Lens.People));
}
