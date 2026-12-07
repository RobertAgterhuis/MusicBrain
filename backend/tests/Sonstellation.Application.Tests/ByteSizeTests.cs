using Sonstellation.Application.Ops;

namespace Sonstellation.Application.Tests;

/// <summary>
/// Clean-install rehearsal: the job log said "7.3 GiB" where the setup screen said "7.8 GB" for the same file. A person reads one unit
/// everywhere: decimal, 1 GB = 10^9 bytes.
/// </summary>
public sealed class ByteSizeTests
{
    [Theory]
    [InlineData(0L, "0 B")]
    [InlineData(1L, "1 B")]
    [InlineData(999L, "999 B")]
    [InlineData(1_000L, "1 kB")]
    [InlineData(1_499L, "1 kB")]
    [InlineData(1_500L, "2 kB")]
    [InlineData(999_499L, "999 kB")]
    [InlineData(999_500L, "1.0 MB")] // the rounded value decides the unit: never "1000 kB"
    [InlineData(1_000_000L, "1.0 MB")]
    [InlineData(60_000_000L, "60.0 MB")]
    [InlineData(999_949_999L, "999.9 MB")]
    [InlineData(999_950_000L, "1.0 GB")]
    [InlineData(7_800_000_000L, "7.8 GB")]
    [InlineData(1_000_000_000_000L, "1.0 TB")]
    [InlineData(1_200_000_000_000_000L, "1200.0 TB")] // no unit above TB
    [InlineData(-5L, "0 B")]
    [InlineData(long.MaxValue, "9223372.0 TB")]
    public void A_size_reads_in_decimal_units(long bytes, string expected) => Assert.Equal(expected, ByteSize.Format(bytes));

    [Theory]
    [InlineData(64L << 20, "67.1 MB")] // the reindex threshold of maintenance-v2, 64 MiB
    [InlineData(2L << 30, "2.1 GB")] // the reserve of reindex-space-v1, 2 GiB
    [InlineData(7_838_315_315L, "7.8 GB")] // 7.3 GiB: the MusicBrainz core archive of 2026-12-05
    [InlineData(32L << 30, "34.4 GB")] // Worker__MaxFileBytes' default
    public void A_binary_limit_reads_as_its_real_size_never_as_a_binary_value_labelled_GB(long bytes, string expected) =>
        Assert.Equal(expected, ByteSize.Format(bytes));
}
