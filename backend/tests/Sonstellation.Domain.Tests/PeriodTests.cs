using Sonstellation.Domain.Common;

namespace Sonstellation.Domain.Tests;

// FR-030, rule time-filter-v1. MC/DC on Period.StatusIn: each condition flips the outcome on its own.
public sealed class PeriodTests
{
    [Theory]
    // Inactive: a known date excludes the year (begin after it, or end before it).
    [InlineData(1995, null, false, 1994, TimeStatus.Inactive)]   // begin after the year
    [InlineData(1994, null, false, 1994, TimeStatus.Active)]     //   … flips at the boundary: begins in the year
    [InlineData(1985, 1993, true, 1994, TimeStatus.Inactive)]    // end before the year
    [InlineData(1985, 1994, true, 1994, TimeStatus.Active)]      //   … flips at the boundary: ends in the year
    [InlineData(null, 1993, true, 1994, TimeStatus.Inactive)]    // end before the year, begin unknown
    // Active needs a known begin plus a known end, an open end, or the begin year itself.
    [InlineData(1985, null, false, 1994, TimeStatus.Active)]     // known begin, still going
    [InlineData(null, null, false, 1994, TimeStatus.DateUnknown)] //   … begin flips: unknown begin
    [InlineData(1985, null, true, 1994, TimeStatus.DateUnknown)] // known begin, ended at an unknown date
    [InlineData(1994, null, true, 1994, TimeStatus.Active)]      //   … the begin year itself is certain
    [InlineData(null, 1995, true, 1994, TimeStatus.DateUnknown)] // known end after the year, begin unknown
    [InlineData(null, null, true, 1994, TimeStatus.DateUnknown)] // ended, no dates at all
    public void StatusIn_follows_time_filter_v1(int? begin, int? end, bool ended, int year, TimeStatus expected)
    {
        var period = new Period(begin is null ? null : new PartialDate(begin.Value), end is null ? null : new PartialDate(end.Value), ended);

        Assert.Equal(expected, period.StatusIn(year));
    }

    [Fact]
    public void Unknown_is_never_hidden_but_marked() => Assert.Equal(TimeStatus.DateUnknown, Period.Unknown.StatusIn(1066));

    [Fact]
    public void The_rule_has_a_version() => Assert.Equal("time-filter-v1", Period.TimeFilterRule);
}

public sealed class PartialDateTests
{
    [Theory]
    [InlineData(1979, null, null, "1979")]
    [InlineData(1979, 6, null, "1979-06")]
    [InlineData(1979, 6, 21, "1979-06-21")]
    public void Formats_only_known_parts(int year, int? month, int? day, string expected) =>
        Assert.Equal(expected, new PartialDate(year, month, day).ToString());

    [Fact]
    public void Day_without_month_is_rejected() => Assert.Throws<ArgumentException>(() => new PartialDate(1979, null, 21));

    [Theory]
    [InlineData(0, null)]
    [InlineData(10000, null)]
    [InlineData(1979, 13)]
    public void Out_of_range_parts_are_rejected(int year, int? month) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new PartialDate(year, month));
}
