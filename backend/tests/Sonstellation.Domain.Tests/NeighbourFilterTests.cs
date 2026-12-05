using Sonstellation.Domain.Catalog;
using Sonstellation.Domain.Common;
using Sonstellation.Domain.Exploration;

namespace Sonstellation.Domain.Tests;

// FR-021, rule neighbour-filter-v1. MC/DC on NeighbourFilter.Keeps: each condition flips the outcome on its own.
public sealed class NeighbourFilterTests
{
    [Fact]
    public void No_filter_keeps_everyone()
    {
        Assert.True(NeighbourFilter.None.IsEmpty);
        Assert.True(NeighbourFilter.None.Keeps(Artist(null, null, null, null)));
    }

    [Theory]
    [InlineData(GenreFamily.Metal, true)]
    [InlineData(GenreFamily.Rock, false)]
    [InlineData(null, false)] // an unknown genre does not match a genre filter
    public void Genre_keeps_only_the_chosen_families(GenreFamily? family, bool kept) =>
        Assert.Equal(kept, Filter(genres: [GenreFamily.Metal, GenreFamily.Punk]).Keeps(Artist(family, null, null, null)));

    [Theory]
    [InlineData("US", true)]
    [InlineData("GB", false)]
    [InlineData(null, false)]
    public void Country_keeps_only_the_chosen_countries(string? country, bool kept) =>
        Assert.Equal(kept, Filter(countries: ["US", "CA"]).Keeps(Artist(null, country, null, null)));

    [Theory]
    [InlineData(null, null, true)]   // unknown life span: kept
    [InlineData(1980, null, false)]  // began after the era
    [InlineData(1979, null, true)]   //   … boundary
    [InlineData(1940, 1959, false)]  // ended before the era
    [InlineData(1940, 1960, true)]   //   … boundary
    [InlineData(null, 1959, false)]  // known end before, unknown begin
    [InlineData(1940, null, true)]   // began before, still going
    public void Era_excludes_only_on_a_known_date(int? begin, int? end, bool kept) =>
        Assert.Equal(kept, Filter(era: new Era(1960, 1979)).Keeps(Artist(null, null, begin, end)));

    [Fact]
    public void All_filters_must_hold()
    {
        var filter = Filter([GenreFamily.Metal], ["US"], new Era(1960, 1979));

        Assert.True(filter.Keeps(Artist(GenreFamily.Metal, "US", 1970, null)));
        Assert.False(filter.Keeps(Artist(GenreFamily.Rock, "US", 1970, null)));
        Assert.False(filter.Keeps(Artist(GenreFamily.Metal, "GB", 1970, null)));
        Assert.False(filter.Keeps(Artist(GenreFamily.Metal, "US", 1990, null)));
        Assert.False(filter.IsEmpty);
    }

    [Theory]
    [InlineData(999, 1979)]
    [InlineData(1960, 2101)]
    public void An_era_outside_the_year_range_is_refused(int from, int to) => Assert.Throws<ArgumentOutOfRangeException>(() => new Era(from, to));

    [Fact]
    public void An_era_that_ends_before_it_starts_is_refused() => Assert.Throws<ArgumentException>(() => new Era(1980, 1970));

    [Theory]
    [InlineData("us")]
    [InlineData("USA")]
    [InlineData("1A")]
    public void Countries_must_be_upper_case_alpha_2(string country) =>
        Assert.Throws<ArgumentException>(() => Filter(countries: [country]));

    [Fact]
    public void At_most_ten_countries() =>
        Assert.Throws<ArgumentException>(() => Filter(countries: [.. Enumerable.Range(0, 11).Select(i => $"A{(char)('A' + i)}")]));

    [Fact]
    public void The_rule_has_a_version() => Assert.Equal("neighbour-filter-v1", NeighbourFilter.RuleVersion);

    private static NeighbourFilter Filter(GenreFamily[]? genres = null, string[]? countries = null, Era? era = null) =>
        new(new HashSet<GenreFamily>(genres ?? []), new HashSet<string>(countries ?? [], StringComparer.Ordinal), era);

    private static Artist Artist(GenreFamily? family, string? country, int? begin, int? end) => new(
        new Mbid(Guid.Parse("00000000-0000-4000-8000-000000000001")), ArtistKind.Group, "X", "X", null, country,
        new Period(begin is null ? null : new PartialDate(begin.Value), end is null ? null : new PartialDate(end.Value), end is not null),
        [], family, new Prominence(0.5, "test"), new ExternalIdentifiers(null, null));
}
