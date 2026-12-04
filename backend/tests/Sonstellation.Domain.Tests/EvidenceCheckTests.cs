using Sonstellation.Domain.Catalog;
using Sonstellation.Domain.Narration;

namespace Sonstellation.Domain.Tests;

// AI-02 / AI-07, Critical tier. MC/DC: text present, evidence cited, all evidence in the bundle — each flips the result on its own.
public sealed class EvidenceCheckTests
{
    private static readonly RelationId InBundle = RelationId.For(SourceId.MusicBrainz, "a", RelationType.MemberOf);
    private static readonly RelationId AlsoInBundle = RelationId.For(SourceId.MusicBrainz, "b", RelationType.SideProject);
    private static readonly RelationId Invented = RelationId.For(SourceId.MusicBrainz, "z", RelationType.Collaboration);
    private static readonly HashSet<RelationId> Bundle = [InBundle, AlsoInBundle];

    [Fact]
    public void Supported_when_text_and_all_cited_relations_are_in_the_bundle() =>
        Assert.True(EvidenceCheck.IsSupported(new NarrationSegment(0, "Pinnick plays bass in King's X.", [InBundle, AlsoInBundle]), Bundle));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Not_supported_without_text(string text) =>
        Assert.False(EvidenceCheck.IsSupported(new NarrationSegment(0, text, [InBundle]), Bundle));

    [Fact]
    public void Not_supported_without_cited_evidence() =>
        Assert.False(EvidenceCheck.IsSupported(new NarrationSegment(0, "A claim.", []), Bundle));

    [Fact]
    public void Not_supported_when_one_cited_relation_is_outside_the_bundle() =>
        Assert.False(EvidenceCheck.IsSupported(new NarrationSegment(0, "A claim.", [InBundle, Invented]), Bundle));
}
