using Sonstellation.Domain.Common;
using Sonstellation.Domain.Personal;

namespace Sonstellation.Domain.Tests;

/// <summary>Critical tier (FR-092): note targets, length, unsafe characters (rule note-v1).</summary>
public sealed class NoteRulesTests
{
    [Theory]
    [InlineData(EntityKind.Artist, true)]
    [InlineData(EntityKind.ReleaseGroup, true)]
    [InlineData(EntityKind.Relation, true)]
    [InlineData(EntityKind.Release, false)]
    [InlineData(EntityKind.Recording, false)]
    [InlineData(EntityKind.Label, false)]
    public void Notes_attach_to_artists_release_groups_and_relations(EntityKind kind, bool expected) =>
        Assert.Equal(expected, NoteRules.IsTarget(kind));

    [Fact]
    public void A_note_needs_text_within_the_limit_and_without_unsafe_characters()
    {
        Assert.Equal([("body", "A note needs text; delete the note instead.")], NoteRules.Validate(null));
        Assert.Equal([("body", "A note needs text; delete the note instead.")], NoteRules.Validate(" \n\t "));
        Assert.Equal([("body", "At most 10000 characters.")], NoteRules.Validate(new string('x', NoteRules.MaxBody + 1)));
        Assert.Empty(NoteRules.Validate(new string('x', NoteRules.MaxBody)));
        Assert.Equal([("body", PersonalText.UnsafeMessage)], NoteRules.Validate("bell\u0007"));
        Assert.Equal([("body", PersonalText.UnsafeMessage)], NoteRules.Validate("‮reversed"));
        Assert.Empty(NoteRules.Validate("# Seen live\r\n\n- 1994\tParadiso\n[link](https://example.org)"));
    }

    [Theory]
    [InlineData("plain", false, false)]
    [InlineData("a\nb", false, true)]
    [InlineData("a\nb", true, false)]
    [InlineData("a\rb", true, false)]
    [InlineData("a\tb", true, false)]
    [InlineData("a\tb", false, true)]
    [InlineData("a\u0000b", true, true)]
    [InlineData("a⁧b", true, true)]
    public void Unsafe_characters_depend_on_whether_line_breaks_are_allowed(string text, bool multiline, bool unsafeText) =>
        Assert.Equal(unsafeText, PersonalText.HasUnsafeCharacters(text, multiline));

    [Fact]
    public void Unsafe_check_needs_text() =>
        Assert.Equal("text", Assert.Throws<ArgumentNullException>(() => PersonalText.HasUnsafeCharacters(null!, true)).ParamName);

    [Theory]
    [InlineData('\u200B', true)]
    [InlineData('\u200E', true)]
    [InlineData('\u200F', true)]
    [InlineData('\u061C', true)]
    [InlineData('\uFEFF', true)]
    [InlineData('\u2060', true)]
    [InlineData('\u200C', false)]
    [InlineData('\u200D', false)]
    [InlineData('\u00AD', false)]
    [InlineData('a', false)]
    [InlineData('\u00E9', false)]
    public void Invisible_format_characters_are_refused_except_joiners_and_the_soft_hyphen(char c, bool unsafeChar)
    {
        Assert.Equal(unsafeChar, PersonalText.IsInvisibleFormat(c));
        Assert.Equal(unsafeChar, PersonalText.HasUnsafeCharacters("ab" + c + "cd", multiline: false));
        Assert.Equal(unsafeChar ? [("body", PersonalText.UnsafeMessage)] : [], NoteRules.Validate("ab" + c + "cd"));
    }

    [Fact]
    public void Fifty_versions_are_kept() => Assert.Equal(50, NoteRules.KeptVersions);
}
