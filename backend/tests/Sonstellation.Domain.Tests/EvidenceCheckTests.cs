using Sonstellation.Domain.Catalog;
using Sonstellation.Domain.Narration;

namespace Sonstellation.Domain.Tests;

// AI-02 / AI-07, Critical tier. MC/DC: from one valid segment, each test breaks exactly one condition, so each condition flips the result alone.
public sealed class EvidenceCheckTests
{
    private static readonly RelationId InBundle = RelationId.For(SourceId.MusicBrainz, "a", RelationType.MemberOf);
    private static readonly RelationId AlsoInBundle = RelationId.For(SourceId.MusicBrainz, "b", RelationType.SideProject);
    private static readonly RelationId Invented = RelationId.For(SourceId.MusicBrainz, "z", RelationType.Collaboration);

    private static readonly GroundingScope Scope = new(
        Enumerable.Range(0, 10).Select(i => RelationId.For(SourceId.MusicBrainz, $"r{i}", RelationType.MemberOf)).Concat([InBundle, AlsoInBundle])
            .ToHashSet(),
        new HashSet<string>(["s1", "s2", "s3", "s4", "s5"], StringComparer.Ordinal),
        HopCount: 3);

    private static readonly NarrationSegment Valid = new(0, "Pinnick plays bass in King's X.", [InBundle, AlsoInBundle], ["s1"]);

    private static bool Grounded(NarrationSegment s) => EvidenceCheck.IsGrounded(s, Scope);

    [Fact]
    public void A_valid_segment_is_grounded() => Assert.True(Grounded(Valid));

    [Fact]
    public void Snippets_are_optional() => Assert.True(Grounded(Valid with { EvidenceSnippetIds = null }));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Text_must_not_be_blank(string text) => Assert.False(Grounded(Valid with { Text = text }));

    [Fact]
    public void Text_of_exactly_600_characters_is_allowed() => Assert.True(Grounded(Valid with { Text = new string('a', 600) }));

    [Fact]
    public void Text_over_600_characters_is_refused() => Assert.False(Grounded(Valid with { Text = new string('a', 601) }));

    [Theory]
    [InlineData("See https://example.org for more.")]
    [InlineData("A <b>bold</b> claim.")]
    [InlineData("A < script> claim.")]
    [InlineData("A [link](somewhere).")]
    [InlineData("Visit www.example.org.")]
    [InlineData("<!-- note -->")]
    [InlineData("Ends with </p>")]
    [InlineData("Visit evil.com today.")]
    [InlineData("Read more at EXAMPLE.ORG")]
    [InlineData("See stream-now.io")]
    [InlineData("Following the relation c38c252c-a43f-5799-b370-2a10d5aed5ff for hop 0.")]
    [InlineData("Relation 8F9416F1-DED9-5EE8-B1FA-20BA12F60DD2.")]
    public void Urls_and_markup_are_refused(string text) => Assert.False(Grounded(Valid with { Text = text }));

    [Theory]
    [InlineData("Rock 'n' roll, 1955–1960: 3 < 4 and [square] (round).")]
    [InlineData("AC/DC and Guns N' Roses.")]
    [InlineData("Catalogue number 12345678-1234 and a 1970-1975 run.")]
    [InlineData("Booker T. & the M.G.'s, Sly & Co. and Mr. Bungle.")]
    [InlineData("They met in 1970.Commonly cited as a turning point.")]
    public void Ordinary_punctuation_is_allowed(string text) => Assert.True(Grounded(Valid with { Text = text }));

    [Fact]
    public void At_least_one_relation_must_be_cited() => Assert.False(Grounded(Valid with { EvidenceRelationIds = [] }));

    [Fact]
    public void Eight_relations_are_allowed() => Assert.True(Grounded(Valid with { EvidenceRelationIds = [.. Scope.RelationIds.Take(8)] }));

    [Fact]
    public void Nine_relations_are_refused() => Assert.False(Grounded(Valid with { EvidenceRelationIds = [.. Scope.RelationIds.Take(9)] }));

    [Fact]
    public void Cited_relations_must_be_distinct() => Assert.False(Grounded(Valid with { EvidenceRelationIds = [InBundle, InBundle] }));

    [Fact]
    public void Every_cited_relation_must_be_in_the_bundle() => Assert.False(Grounded(Valid with { EvidenceRelationIds = [InBundle, Invented] }));

    [Fact]
    public void Four_snippets_are_allowed() => Assert.True(Grounded(Valid with { EvidenceSnippetIds = ["s1", "s2", "s3", "s4"] }));

    [Fact]
    public void Five_snippets_are_refused() => Assert.False(Grounded(Valid with { EvidenceSnippetIds = ["s1", "s2", "s3", "s4", "s5"] }));

    [Fact]
    public void Cited_snippets_must_be_distinct() => Assert.False(Grounded(Valid with { EvidenceSnippetIds = ["s1", "s1"] }));

    [Fact]
    public void Every_cited_snippet_must_be_in_the_bundle() => Assert.False(Grounded(Valid with { EvidenceSnippetIds = ["s1", "made-up"] }));

    [Theory]
    [InlineData(null, true)]
    [InlineData(0, true)]
    [InlineData(2, true)]
    [InlineData(3, false)]
    [InlineData(-1, false)]
    public void Hop_index_is_null_or_inside_the_path(int? hop, bool grounded) => Assert.Equal(grounded, Grounded(Valid with { HopIndex = hop }));

    [Fact]
    public void Arguments_are_required()
    {
        Assert.Throws<ArgumentNullException>(() => EvidenceCheck.IsGrounded(null!, Scope));
        Assert.Throws<ArgumentNullException>(() => EvidenceCheck.IsGrounded(Valid, null!));
    }
}
