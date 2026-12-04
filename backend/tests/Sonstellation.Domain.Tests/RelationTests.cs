using Sonstellation.Domain.Catalog;
using Sonstellation.Domain.Common;

namespace Sonstellation.Domain.Tests;

public sealed class RelationIdTests
{
    // R-03 / NFR-02: re-running an import must give the same ids. This value is pinned: if it changes, every stored id changes.
    [Fact]
    public void Same_source_record_gives_the_same_pinned_id()
    {
        var id = RelationId.For(SourceId.MusicBrainz, "l_artist_artist:123456", RelationType.MemberOf);

        Assert.Equal(id, RelationId.For(SourceId.MusicBrainz, "l_artist_artist:123456", RelationType.MemberOf));
        Assert.Equal(PinnedMemberOfId, id.ToString());
    }

    [Fact]
    public void Id_is_a_version_5_rfc_uuid()
    {
        var text = RelationId.For(SourceId.Wikidata, "Q123", RelationType.InfluencedBy).ToString();

        Assert.Equal('5', text[14]);
        Assert.Contains(text[19], "89ab");
    }

    [Theory]
    [InlineData(SourceId.Wikidata, "l_artist_artist:123456", RelationType.MemberOf)]
    [InlineData(SourceId.MusicBrainz, "l_artist_artist:123457", RelationType.MemberOf)]
    [InlineData(SourceId.MusicBrainz, "l_artist_artist:123456", RelationType.Collaboration)]
    public void Any_different_part_gives_a_different_id(SourceId source, string record, RelationType type) =>
        Assert.NotEqual(RelationId.For(SourceId.MusicBrainz, "l_artist_artist:123456", RelationType.MemberOf), RelationId.For(source, record, type));

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void Blank_source_record_is_rejected(string record) =>
        Assert.ThrowsAny<ArgumentException>(() => RelationId.For(SourceId.MusicBrainz, record, RelationType.MemberOf));

    // Cross-checked with Python: uuid.uuid5(UUID("6f1c5b0e-2d1a-5c8e-9b7a-3e4f5a6b7c8d"), "MusicBrainz|l_artist_artist:123456|member_of").
    internal const string PinnedMemberOfId = "5cf7f412-0300-5057-bc78-0315c2b80ef3";
}

public sealed class RelationTypeTests
{
    [Fact]
    public void Only_similar_to_is_an_opinion() =>
        Assert.Equal([RelationType.SimilarTo], Enum.GetValues<RelationType>().Where(t => t.IsOpinion()));

    [Fact]
    public void Wire_names_are_unique_snake_case() =>
        Assert.All(Enum.GetValues<RelationType>().Select(t => t.WireName()).GroupBy(n => n), g =>
        {
            Assert.Single(g);
            Assert.Matches("^[a-z]+(_[a-z]+)*$", g.Key);
        });
}

public sealed class ConfidenceTests
{
    [Theory]
    [InlineData(-0.01)]
    [InlineData(1.01)]
    [InlineData(double.NaN)]
    public void Outside_zero_to_one_is_rejected(double value) => Assert.Throws<ArgumentOutOfRangeException>(() => new Confidence(value));

    [Fact]
    public void Derived_confidence_is_the_weakest_evidence() =>
        Assert.Equal(0.4, Confidence.MinOf([new(0.9), new(0.4), new(1)]).Value);

    [Fact]
    public void Derived_confidence_needs_evidence() => Assert.Throws<ArgumentException>(() => Confidence.MinOf([]));
}

public sealed class ImportRunStateTests
{
    [Theory]
    [InlineData(ImportRunState.Requested, ImportRunState.Processing, true)]
    [InlineData(ImportRunState.Requested, ImportRunState.Failed, true)]
    [InlineData(ImportRunState.Processing, ImportRunState.Completed, true)]
    [InlineData(ImportRunState.Processing, ImportRunState.Failed, true)]
    [InlineData(ImportRunState.Requested, ImportRunState.Completed, false)]
    [InlineData(ImportRunState.Completed, ImportRunState.Processing, false)]
    [InlineData(ImportRunState.Failed, ImportRunState.Requested, false)]
    [InlineData(ImportRunState.Processing, ImportRunState.Processing, false)]
    public void Only_the_documented_transitions_are_allowed(ImportRunState from, ImportRunState to, bool allowed) =>
        Assert.Equal(allowed, ImportRunStates.CanMove(from, to));
}

public sealed class MbidTests
{
    [Fact]
    public void Short_id_is_the_first_eight_hex_characters() =>
        Assert.Equal("c3b3f3b0", Mbid.Parse("c3b3f3b0-1d6b-4e6c-9a0a-2b1f6d7e8a9b").ShortId);

    [Theory]
    [InlineData(null)]
    [InlineData("not-a-guid")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    public void Invalid_or_empty_ids_do_not_parse(string? text) => Assert.False(Mbid.TryParse(text, out _));
}
