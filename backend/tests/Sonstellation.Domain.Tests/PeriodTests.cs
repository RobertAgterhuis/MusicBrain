using Sonstellation.Domain.Common;

namespace Sonstellation.Domain.Tests;

// FR-030. MC/DC on Period.IsActiveIn: each condition (begin known/≤ year, end known/≥ year, ended flag) flips the outcome on its own.
public sealed class PeriodTests
{
    [Theory]
    [InlineData(null, null, false, 1994, true)]   // fully unknown, not ended → active
    [InlineData(1985, null, false, 1994, true)]   // began before, open-ended
    [InlineData(1995, null, false, 1994, false)]  // begin flips: begins after the year
    [InlineData(1994, null, false, 1994, true)]   // boundary: begins in the year
    [InlineData(1985, 1994, true, 1994, true)]    // boundary: ends in the year
    [InlineData(1985, 1993, true, 1994, false)]   // end flips: ended before the year
    [InlineData(1985, null, true, 1994, false)]   // ended flag flips: ended at an unknown date
    public void IsActiveIn_follows_begin_end_and_ended(int? begin, int? end, bool ended, int year, bool expected)
    {
        var period = new Period(begin is null ? null : new PartialDate(begin.Value), end is null ? null : new PartialDate(end.Value), ended);

        Assert.Equal(expected, period.IsActiveIn(year));
    }

    [Fact]
    public void Unknown_is_active_in_any_year() => Assert.True(Period.Unknown.IsActiveIn(1066));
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
