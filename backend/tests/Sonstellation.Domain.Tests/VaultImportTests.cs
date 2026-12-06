using Sonstellation.Domain.Catalog;
using Sonstellation.Domain.Common;
using Sonstellation.Domain.Personal;

namespace Sonstellation.Domain.Tests;

/// <summary>Critical tier (FR-097): rule vault-import-v1 — reading notes back by MBID, the three-way decision (MC/DC), and the round trip.</summary>
public sealed class VaultImportTests
{
    private static readonly Guid Kyuss = Guid.Parse("07b8e8a3-9aa1-4a14-91d5-8f02e8a2b3c4");
    private static readonly Guid NoteA = Guid.Parse("0193c4b2-0000-7000-8000-00000000000a");
    private static readonly Guid NoteB = Guid.Parse("0193c4b2-0000-7000-8000-00000000000b");

    private static Guid? Id(string? name) => name switch { "A" => NoteA, "B" => NoteB, _ => null };

    private static string File(string frontmatter, string note) =>
        $"---\n{frontmatter}---\n\n# Kyuss\n\n## Your notes\n\n{ObsidianVault.NoteStart}\n{note}\n{ObsidianVault.NoteEnd}\n\n## Facts\n\n- Type: group\n";

    [Fact]
    public void A_note_is_read_by_the_mbid_in_its_frontmatter_whatever_the_file_name()
    {
        var (note, ignored) = VaultImport.Read("vault/renamed-by-me.md", File($"mbid: \"{Kyuss}\"\nnote_version: 3\nnote_id: \"{NoteA}\"\ntype: \"group\"\n", "  Desert sessions.  "));
        Assert.Null(ignored);
        Assert.Equal(new VaultNote(Kyuss, 3, "Desert sessions.", NoteA), note);
    }

    [Fact]
    public void Crlf_a_bom_unquoted_values_and_no_version_are_read()
    {
        var content = "\uFEFF" + File($"mbid: {Kyuss}\ntags: [x]\n", "Line one\nLine two").Replace("\n", "\r\n", StringComparison.Ordinal);
        var (note, _) = VaultImport.Read("a/b.MD", content);
        Assert.Equal(new VaultNote(Kyuss, null, "Line one\nLine two"), note);
        Assert.Equal(Kyuss, VaultImport.Read("x.md", File($"mbid: '{Kyuss}'\n", "")).Note!.Mbid);
        Assert.Equal("", VaultImport.Read("x.md", File($"mbid: '{Kyuss}'\n", "")).Note!.Body);
        Assert.Equal(1, VaultImport.Read("x.md", File($"mbid: {Kyuss}\nnote_version: 1\n", "n")).Note!.ExportedVersion);
    }

    [Theory]
    [InlineData("x{0}\"")]
    [InlineData("\"{0}x")]
    [InlineData("x{0}'")]
    [InlineData("'{0}x")]
    public void A_value_quoted_on_one_side_only_is_taken_as_written(string shape) =>
        Assert.Equal(VaultIgnoreReason.NoArtistId, VaultImport.Read("x.md", File($"mbid: {string.Format(System.Globalization.CultureInfo.InvariantCulture, shape, Kyuss)}\n", "n")).Ignored);

    [Fact]
    public void Frontmatter_must_open_the_file()
    {
        // Same length as "---\n" before the key, so only the opening check tells it apart from frontmatter.
        var late = $"Hi!\nmbid: {Kyuss}\n---\n\n{ObsidianVault.NoteStart}\nn\n{ObsidianVault.NoteEnd}\n";
        Assert.Equal(VaultIgnoreReason.NoArtistId, VaultImport.Read("x.md", late).Ignored);
    }

    [Theory]
    [InlineData("notes.txt", "ok", VaultIgnoreReason.NotANote)]
    [InlineData("vault/index.md", "ok", VaultIgnoreReason.NotANote)]
    [InlineData("vault/INDEX.md", "ok", VaultIgnoreReason.NotANote)]
    [InlineData("x.md", "no-frontmatter", VaultIgnoreReason.NoArtistId)]
    [InlineData("x.md", "unclosed", VaultIgnoreReason.NoArtistId)]
    [InlineData("x.md", "no-mbid", VaultIgnoreReason.NoArtistId)]
    [InlineData("x.md", "bad-mbid", VaultIgnoreReason.NoArtistId)]
    [InlineData("x.md", "version-zero", VaultIgnoreReason.BadNoteVersion)]
    [InlineData("x.md", "version-text", VaultIgnoreReason.BadNoteVersion)]
    [InlineData("x.md", "version-negative", VaultIgnoreReason.BadNoteVersion)]
    [InlineData("x.md", "bad-note-id", VaultIgnoreReason.BadNoteId)]
    [InlineData("x.md", "no-start", VaultIgnoreReason.NoNoteMarkers)]
    [InlineData("x.md", "no-end", VaultIgnoreReason.NoNoteMarkers)]
    [InlineData("x.md", "reversed", VaultIgnoreReason.NoNoteMarkers)]
    [InlineData("x.md", "two-starts", VaultIgnoreReason.NoNoteMarkers)]
    [InlineData("x.md", "two-ends", VaultIgnoreReason.NoNoteMarkers)]
    public void Files_that_are_not_readable_notes_are_ignored_with_a_reason(string path, string shape, VaultIgnoreReason reason)
    {
        var good = $"mbid: \"{Kyuss}\"\n";
        var (s, e) = (ObsidianVault.NoteStart, ObsidianVault.NoteEnd);
        var content = shape switch
        {
            "ok" => File(good, "n"),
            "no-frontmatter" => $"# Kyuss\n{s}\nn\n{e}\n",
            "unclosed" => $"---\n{good}\n{s}\nn\n{e}\n",
            "no-mbid" => File("type: group\nnot a pair\n: empty key\n", "n"),
            "bad-mbid" => File("mbid: \"kyuss\"\n", "n"),
            "version-zero" => File(good + "note_version: 0\n", "n"),
            "version-text" => File(good + "note_version: three\n", "n"),
            "version-negative" => File(good + "note_version: -2\n", "n"),
            "bad-note-id" => File(good + "note_version: 2\nnote_id: \"note\"\n", "n"),
            "no-start" => $"---\n{good}---\n\nn\n{e}\n",
            "no-end" => $"---\n{good}---\n\n{s}\nn\n",
            "reversed" => $"---\n{good}---\n\n{e}\nn\n{s}\n",
            "two-starts" => $"---\n{good}---\n\n{s}\n{s}\nn\n{e}\n",
            _ => $"---\n{good}---\n\n{s}\nn\n{e}\n{e}\n",
        };

        var (note, ignored) = VaultImport.Read(path, content);
        Assert.Null(note);
        Assert.Equal(reason, ignored);
    }

    // MC/DC over the decision: vault equals current; the very exported note (identity and version) is still current; exported text known and
    // equal to the vault. Note ids: A, B or none.
    [Theory]
    [InlineData("same", 2, "A", "same", 2, "A", null, VaultImportAction.Unchanged)] // the vault holds what Sonstellation holds
    [InlineData("edited", 2, "A", "old", 2, "A", null, VaultImportAction.Apply)] // only the vault changed
    [InlineData("edited", null, null, null, null, null, null, VaultImportAction.Apply)] // a note written in the vault where there was none
    [InlineData("old", 2, "A", "newer", 3, "A", "old", VaultImportAction.Unchanged)] // only Sonstellation changed
    [InlineData("edited", 2, "A", "newer", 3, "A", "old", VaultImportAction.Conflict)] // both changed
    [InlineData("edited", 2, "A", "newer", 3, "A", null, VaultImportAction.Conflict)] // the exported version is no longer kept
    [InlineData("edited", 1, "A", "rewritten", 1, "B", null, VaultImportAction.Conflict)] // deleted and written again: same version, other note
    [InlineData("edited", 1, null, "old", 1, "A", null, VaultImportAction.Conflict)] // a vault from before note_id
    [InlineData("edited", 1, "A", null, null, null, null, VaultImportAction.Conflict)] // deleted in Sonstellation since
    [InlineData("", null, null, "written since", 1, "A", "", VaultImportAction.Unchanged)] // no note at export, none written in the vault
    [InlineData("edited", null, null, "written since", 1, "A", "", VaultImportAction.Conflict)] // both wrote one
    public void Decide_is_three_way_on_the_export(
        string vault, int? exported, string? exportedId, string? current, int? currentVersion, string? currentId, string? exportedText, VaultImportAction expected)
    {
        var now = current is null ? null : new CurrentNote(Id(currentId)!.Value, currentVersion!.Value, current);
        Assert.Equal(expected, VaultImport.Decide(new VaultNote(Kyuss, exported, vault, Id(exportedId)), now, exportedText));
    }

    [Fact]
    public void The_exported_state_needs_both_identity_and_version()
    {
        Assert.True(VaultImport.IsExportedState(new VaultNote(Kyuss, null, "x"), null));
        Assert.True(VaultImport.IsExportedState(new VaultNote(Kyuss, 2, "x", NoteA), new CurrentNote(NoteA, 2, "y")));
        Assert.False(VaultImport.IsExportedState(new VaultNote(Kyuss, 2, "x", NoteB), new CurrentNote(NoteA, 2, "y")));
        Assert.False(VaultImport.IsExportedState(new VaultNote(Kyuss, 1, "x", NoteA), new CurrentNote(NoteA, 2, "y")));
        Assert.False(VaultImport.IsExportedState(new VaultNote(Kyuss, null, "x", NoteA), null));
        Assert.False(VaultImport.IsExportedState(new VaultNote(Kyuss, 2, "x"), null));
    }

    [Fact]
    public void Defused_marker_text_compares_in_exported_form_and_is_restored_when_applied()
    {
        const string current = "My <!-- sonstellation:note --> joke\r\nsecond line";
        var exported = VaultImport.Exported(current);
        Assert.Equal("My <!-- sonstellation&#58;note --> joke\nsecond line", exported);
        Assert.Equal(VaultImportAction.Unchanged, VaultImport.Decide(new VaultNote(Kyuss, 1, exported, NoteA), new CurrentNote(NoteA, 1, current), null));

        var edited = new VaultNote(Kyuss, 1, exported + " more");
        Assert.Equal("My <!-- sonstellation:note --> joke\nsecond line more", VaultImport.NoteText(edited));
        Assert.Equal("", VaultImport.Exported("   "));
        Assert.Equal("", VaultImport.Exported(null));
    }

    [Fact]
    public void An_untouched_export_reads_back_unchanged_note_by_note()
    {
        var artists = new[]
        {
            new VaultArtist(Kyuss, "Kyuss", ArtistKind.Group, new Period(null, null, false), null, "Sky valley.\n\n- desert", false, [], 4, NoteA),
            new VaultArtist(Guid.Parse("7dc8f5bd-9d0b-4087-9f73-dc164950bbd8"), "QOTSA", ArtistKind.Group, new Period(null, null, false), null, null, false, []),
        };
        var files = ObsidianVault.Build(new VaultInput("Desert", null, artists, [], [], new Uri("https://example.test"), "en", "mb-1", null, false));

        var read = files.Where(f => f.Path != ObsidianVault.IndexFile).Select(f => VaultImport.Read(f.Path, f.Content).Note!).OrderBy(n => n.Body).ToList();
        Assert.Equal([(Guid.Parse("7dc8f5bd-9d0b-4087-9f73-dc164950bbd8"), (int?)null, (Guid?)null, ""), (Kyuss, 4, NoteA, "Sky valley.\n\n- desert")],
            read.Select(n => (n.Mbid, n.ExportedVersion, n.ExportedNoteId, n.Body)));
        Assert.Equal(VaultImportAction.Unchanged, VaultImport.Decide(read[1], new CurrentNote(NoteA, 4, "Sky valley.\n\n- desert"), null));
        Assert.Equal(VaultImportAction.Unchanged, VaultImport.Decide(read[0], null, null));
        Assert.Equal((null, VaultIgnoreReason.NotANote), VaultImport.Read(ObsidianVault.IndexFile, files[0].Content));

        // A version without an identity writes note_version only; that vault then reads back with no note id.
        var noId = ObsidianVault.Build(new VaultInput("Desert", null, [artists[0] with { NoteId = null }], [], [], new Uri("https://example.test"), "en", "mb-1", null, false));
        var kyuss = noId.Single(f => f.Path != ObsidianVault.IndexFile).Content;
        Assert.DoesNotContain("note_id", kyuss, StringComparison.Ordinal);
        Assert.Equal((4, (Guid?)null), VaultImport.Read("k.md", kyuss).Note is { } n ? (n.ExportedVersion!.Value, n.ExportedNoteId) : default);
    }

    [Fact]
    public void Arguments_are_required_and_the_rule_is_named()
    {
        Assert.Throws<ArgumentNullException>(() => VaultImport.Read(null!, ""));
        Assert.Throws<ArgumentNullException>(() => VaultImport.Read("x.md", null!));
        Assert.Throws<ArgumentNullException>(() => VaultImport.Decide(null!, null, null));
        Assert.Throws<ArgumentNullException>(() => VaultImport.IsExportedState(null!, null));
        Assert.Throws<ArgumentNullException>(() => VaultImport.NoteText(null!));
        Assert.Equal("vault-import-v1", VaultImport.RuleVersion);
    }
}
