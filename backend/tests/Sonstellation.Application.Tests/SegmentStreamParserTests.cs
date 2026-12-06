using Sonstellation.Application.Narration;
using Sonstellation.Domain.Narration;

namespace Sonstellation.Application.Tests;

public sealed class SegmentStreamParserTests
{
    private const string Id1 = "11111111-1111-1111-1111-111111111111";
    private const string Id2 = "22222222-2222-2222-2222-222222222222";

    private static readonly string Answer =
        $$"""{"schemaVersion":"1.0","segments":[{"hopIndex":0,"text":"A {brace} and \"quote\" and \\ backslash ]","evidenceRelationIds":["{{Id1}}"]},{"hopIndex":null,"text":"Second.","evidenceRelationIds":["{{Id1}}","{{Id2}}"],"evidenceSnippetIds":["s1"]}]}""";

    [Fact]
    public void A_whole_answer_gives_every_segment_in_order()
    {
        var segments = new SegmentStreamParser().Feed(Answer);
        Assert.Equal(2, segments.Count);
        Assert.Equal("A {brace} and \"quote\" and \\ backslash ]", segments[0]!.Text);
        Assert.Equal(0, segments[0]!.HopIndex);
        Assert.Null(segments[1]!.HopIndex);
        Assert.Equal(["s1"], segments[1]!.SnippetIds);
        Assert.Equal(2, segments[1]!.EvidenceRelationIds.Count);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(17)]
    public void Any_chunking_gives_the_same_segments_as_soon_as_each_closes(int size)
    {
        var parser = new SegmentStreamParser();
        var seen = new List<NarrationSegment?>();
        var firstSeenAt = -1;
        for (var i = 0; i < Answer.Length; i += size)
        {
            seen.AddRange(parser.Feed(Answer.Substring(i, Math.Min(size, Answer.Length - i))));
            if (seen.Count == 1 && firstSeenAt < 0) firstSeenAt = i;
        }

        static string Show(NarrationSegment? s) => s is null ? "rejected" : $"{s.HopIndex}|{s.Text}|{string.Join(",", s.EvidenceRelationIds)}|{string.Join(",", s.SnippetIds)}";
        Assert.Equal(new SegmentStreamParser().Feed(Answer).Select(Show), seen.Select(Show));
        Assert.True(firstSeenAt < Answer.IndexOf("Second.", StringComparison.Ordinal), "the first segment arrives before the second is written");
    }

    [Theory]
    [InlineData("""{"hopIndex":0,"evidenceRelationIds":[]}""")]
    [InlineData("""{"text":"x","evidenceRelationIds":[]}""")]
    [InlineData("""{"hopIndex":"0","text":"x","evidenceRelationIds":[]}""")]
    [InlineData("""{"hopIndex":1.5,"text":"x","evidenceRelationIds":[]}""")]
    [InlineData("""{"hopIndex":0,"text":7,"evidenceRelationIds":[]}""")]
    [InlineData("""{"hopIndex":0,"text":"x"}""")]
    [InlineData("""{"hopIndex":0,"text":"x","evidenceRelationIds":"id"}""")]
    [InlineData("""{"hopIndex":0,"text":"x","evidenceRelationIds":["not-a-uuid"]}""")]
    [InlineData("""{"hopIndex":0,"text":"x","evidenceRelationIds":[1]}""")]
    [InlineData("""{"hopIndex":0,"text":"x","evidenceRelationIds":[],"evidenceSnippetIds":"s"}""")]
    [InlineData("""{"hopIndex":0,"text":"x","evidenceRelationIds":[],"evidenceSnippetIds":[1]}""")]
    [InlineData("""[1]""")]
    [InlineData("""{"hopIndex":0,""")]
    public void A_malformed_object_is_rejected(string json) => Assert.Null(SegmentStreamParser.Parse(json));

    [Fact]
    public void Text_is_trimmed() =>
        Assert.Equal("x", SegmentStreamParser.Parse($$"""{"hopIndex":0,"text":"  x ","evidenceRelationIds":["{{Id1}}"]}""")!.Text);

    [Fact]
    public void An_oversized_object_is_rejected_without_being_kept()
    {
        var huge = new string('a', SegmentStreamParser.MaxSegmentChars);
        var segments = new SegmentStreamParser().Feed(
            $$"""{"segments":[{"hopIndex":0,"text":"{{huge}}","evidenceRelationIds":["{{Id1}}"]},{"hopIndex":0,"text":"ok","evidenceRelationIds":["{{Id1}}"]}]}""");
        Assert.Equal(2, segments.Count);
        Assert.Null(segments[0]);
        Assert.Equal("ok", segments[1]!.Text);
    }

    [Fact]
    public void Objects_outside_the_segments_array_are_ignored() =>
        Assert.Empty(new SegmentStreamParser().Feed("""{"meta":{"segments":[{"x":1}]},"other":[{"x":1}],"note":"segments","list":[{"y":2}]}"""));

    [Fact]
    public void Feed_requires_text() => Assert.Throws<ArgumentNullException>(() => new SegmentStreamParser().Feed(null!));
}
