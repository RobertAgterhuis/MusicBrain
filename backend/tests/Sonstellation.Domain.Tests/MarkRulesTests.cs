using Sonstellation.Domain.Personal;

namespace Sonstellation.Domain.Tests;

/// <summary>Critical tier (FR-093, FR-094): personal links are validated and undirected; tags are cleaned, keyed and bounded.</summary>
public sealed class MarkRulesTests
{
    private static readonly Guid A = Guid.Parse("07b8e8a3-3d0c-4b63-9a13-e5a10a6a6b0f");
    private static readonly Guid B = Guid.Parse("c8f5272e-8a94-4807-9099-70181e92fc46");

    [Fact]
    public void A_link_needs_two_different_known_artists_and_a_label()
    {
        Assert.Empty(PersonalLinkRules.Validate(A, B, " reminds me of "));
        Assert.Equal([("to", "A link needs two different artists.")], PersonalLinkRules.Validate(A, A, "x"));
        Assert.Equal([("to", "Unknown artist.")], PersonalLinkRules.Validate(Guid.Empty, B, "x"));
        Assert.Equal([("to", "Unknown artist.")], PersonalLinkRules.Validate(A, Guid.Empty, "x"));
        Assert.Equal([("label", "A link needs a label.")], PersonalLinkRules.Validate(A, B, "  "));
        Assert.Equal([("label", "A link needs a label.")], PersonalLinkRules.Validate(A, B, null));
        Assert.Empty(PersonalLinkRules.Validate(A, B, new string('l', 60)));
        Assert.Equal([("label", "At most 60 characters.")], PersonalLinkRules.Validate(A, B, new string('l', 61)));
        Assert.Equal([("label", PersonalText.UnsafeMessage)], PersonalLinkRules.Validate(A, B, "line\nbreak"));
        Assert.Equal([("to", "A link needs two different artists."), ("label", "A link needs a label.")], PersonalLinkRules.Validate(A, A, ""));
        Assert.Equal(("personal-link-v1", 1_000), (PersonalLinkRules.Version, PersonalLinkRules.MaxPerUser));
    }

    [Fact]
    public void A_pair_has_one_stored_order_by_the_ids_text()
    {
        Assert.Equal((A, B), PersonalLinkRules.Canonical(A, B));
        Assert.Equal((A, B), PersonalLinkRules.Canonical(B, A));
        Assert.Equal((A, A), PersonalLinkRules.Canonical(A, A));
        // Guid.CompareTo orders these two the other way round; the text order is what PostgreSQL and every client agree on.
        var x = Guid.Parse("00000001-0000-0000-0000-000000000000");
        var y = Guid.Parse("00000000-0000-0000-0000-000000000001");
        Assert.Equal((y, x), PersonalLinkRules.Canonical(x, y));
    }

    [Theory]
    [InlineData("  desert   rock ", "desert rock")]
    [InlineData("Stoner/Doom", "Stoner/Doom")]
    [InlineData("seen_live-2024", "seen_live-2024")]
    [InlineData("Ålesund café", "Ålesund café")]
    [InlineData("", null)]
    [InlineData("   ", null)]
    [InlineData(null, null)]
    [InlineData("#tag", null)]
    [InlineData("a,b", null)]
    [InlineData("tab\there", "tab here")]
    [InlineData("zero​width", null)]
    public void Tag_names_are_cleaned_or_refused(string? input, string? expected) => Assert.Equal(expected, TagRules.Clean(input));

    [Fact]
    public void Tag_names_are_at_most_40_characters_and_keyed_case_insensitively()
    {
        Assert.NotNull(TagRules.Clean(new string('t', 40)));
        Assert.Null(TagRules.Clean(new string('t', 41)));
        Assert.Equal("desert rock", TagRules.Key("Desert Rock"));
        Assert.Throws<ArgumentNullException>(() => TagRules.Key(null!));
        Assert.Equal(("tag-v1", 20, 200, 1_000, 5_000), (TagRules.Version, TagRules.MaxPerArtist, TagRules.MaxPerUser, TagRules.MaxFavourites, TagRules.MaxTaggedArtists));
    }

    [Fact]
    public void A_tag_set_keeps_the_first_spelling_of_duplicates_and_is_bounded()
    {
        var (tags, errors) = TagRules.ValidateSet(["Desert rock", "desert ROCK", " live "]);
        Assert.Equal(["Desert rock", "live"], tags);
        Assert.Empty(errors);
        Assert.Equal([("tags", "A tag has 1–40 letters, digits, spaces, hyphens, underscores or slashes.")], TagRules.ValidateSet(["ok", "#bad"]).Errors);
        Assert.Empty(TagRules.ValidateSet(["ok", "#bad"]).Tags);
        var twenty = Enumerable.Range(0, 20).Select(i => (string?)("t" + i)).ToList();
        Assert.Equal(20, TagRules.ValidateSet(twenty).Tags.Count);
        var (none, tooMany) = TagRules.ValidateSet([.. twenty, "t20"]);
        Assert.Empty(none);
        Assert.Equal([("tags", "At most 20 tags on an artist.")], tooMany);
        Assert.Equal(20, TagRules.ValidateSet([.. twenty, "T0"]).Tags.Count);
        Assert.Empty(TagRules.ValidateSet([]).Tags);
        Assert.Equal("names", Assert.Throws<ArgumentNullException>(() => TagRules.ValidateSet(null!)).ParamName);
    }
}
