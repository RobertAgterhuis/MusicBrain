using Microsoft.Extensions.Time.Testing;
using Sonstellation.Infrastructure.Platform;

namespace Sonstellation.Integration.Tests;

// FR-060 / NFR-02: the same seed gives the same sequence, pinned so a library change cannot silently alter "Surprise me".
public sealed class PlatformAdapterTests
{
    [Fact]
    public void Same_seed_gives_the_same_pinned_sequence()
    {
        var source = new SplitMixRandomSource();
        int[] Sequence() { var r = source.Create(1979); return [.. Enumerable.Range(0, 5).Select(_ => r.NextIndex(1000))]; }

        Assert.Equal(Sequence(), Sequence());
        Assert.Equal(PinnedSequence, Sequence());
    }

    [Fact]
    public void Ids_are_time_ordered_version_7()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 4, 12, 0, 0, TimeSpan.Zero));
        var ids = new GuidV7IdGenerator(time);

        var first = ids.NewId();
        time.Advance(TimeSpan.FromMilliseconds(5));
        var second = ids.NewId();

        Assert.Equal(7, first.Version);
        Assert.True(string.CompareOrdinal(first.ToString("N")[..12], second.ToString("N")[..12]) < 0);
    }

    // Cross-checked with a reference SplitMix64 in Python (seed 1979, modulo 1000).
    private static readonly int[] PinnedSequence = [411, 370, 200, 482, 701];
}
