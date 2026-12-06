using System.Globalization;

namespace Sonstellation.Domain.Personal;

/// <summary>
/// A note file of an exported vault as read back: the artist, the note's identity and version at export (none when there was no note) and
/// the note. The identity matters because a note deleted and written again starts at version 1 again (security review 3.10, M2).
/// </summary>
public sealed record VaultNote(Guid Mbid, int? ExportedVersion, string Body, Guid? ExportedNoteId = null);

/// <summary>Sonstellation's note on the artist now: its identity, version and text (null for no note).</summary>
public sealed record CurrentNote(Guid Id, int Version, string Body);

/// <summary>Why a file of an uploaded vault is not imported (FR-097: reported, never guessed at).</summary>
public enum VaultIgnoreReason
{
    /// <summary>Not a Markdown note, or the vault's index note.</summary>
    NotANote,

    /// <summary>No frontmatter, or no readable <c>mbid</c>.</summary>
    NoArtistId,

    /// <summary>A <c>note_version</c> that is not a whole number from 1.</summary>
    BadNoteVersion,

    /// <summary>The note markers are missing, repeated or out of order.</summary>
    NoNoteMarkers,

    /// <summary>A <c>note_id</c> that is not a GUID.</summary>
    BadNoteId,
}

/// <summary>What a re-import does with one note (rule vault-import-v1).</summary>
public enum VaultImportAction
{
    /// <summary>The vault's note equals Sonstellation's, or only Sonstellation changed it since the export: nothing to do.</summary>
    Unchanged,

    /// <summary>Only the vault changed it: write the vault's note (an emptied note deletes it).</summary>
    Apply,

    /// <summary>Both changed it since the export, or the export's version is no longer known: the user chooses.</summary>
    Conflict,
}

/// <summary>
/// FR-097, rule <c>vault-import-v1</c> (Critical tier): reading notes back from a vault made by <see cref="ObsidianVault"/>. A note is
/// matched by the <c>mbid</c> in its frontmatter, never by its file name; only the text between the note markers is read, so edits to
/// facts, relations, frontmatter or names are ignored. Comparison happens in the exported form (<see cref="ObsidianVault.NoteBody"/>, line
/// endings as LF), so an untouched round trip is always <see cref="VaultImportAction.Unchanged"/>.
/// </summary>
public static class VaultImport
{
    public const string RuleVersion = "vault-import-v1";

    /// <summary>Reads one file of the vault, or says why it is ignored.</summary>
    public static (VaultNote? Note, VaultIgnoreReason? Ignored) Read(string path, string content)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(content);
        var name = path[(path.LastIndexOf('/') + 1)..];
        if (!name.EndsWith(".md", StringComparison.OrdinalIgnoreCase) || name.Equals(ObsidianVault.IndexFile, StringComparison.OrdinalIgnoreCase))
        {
            return (null, VaultIgnoreReason.NotANote);
        }

        var text = Lf(content).TrimStart('\uFEFF');
        if (!text.StartsWith("---\n", StringComparison.Ordinal)) return (null, VaultIgnoreReason.NoArtistId);
        var end = text.IndexOf("\n---\n", 3, StringComparison.Ordinal);
        // Stryker disable once Equality : end is -1 or at least 3, so "< 0" and "<= 0" cannot differ.
        if (end < 0) return (null, VaultIgnoreReason.NoArtistId);

        Guid? mbid = null;
        Guid? noteId = null;
        int? version = null;
        foreach (var line in text[4..end].Split('\n'))
        {
            var colon = line.IndexOf(':', StringComparison.Ordinal);
            // Stryker disable once Equality : a line starting with ':' has an empty key, which matches no field either way.
            if (colon <= 0) continue;
            var key = line[..colon].Trim();
            var value = Unquote(line[(colon + 1)..].Trim());
            if (key == "mbid") mbid = Guid.TryParse(value, out var id) ? id : null;
            else if (key == "note_version")
            {
                if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var v) || v < 1) return (null, VaultIgnoreReason.BadNoteVersion);
                version = v;
            }
            else if (key == "note_id")
            {
                if (!Guid.TryParse(value, out var n)) return (null, VaultIgnoreReason.BadNoteId);
                noteId = n;
            }
        }

        if (mbid is not { } artist) return (null, VaultIgnoreReason.NoArtistId);

        // The body starts at the closing "\n---\n", which holds no marker, so no marker index below can be 0.
        var rest = text[end..];
        var start = rest.IndexOf(ObsidianVault.NoteStart, StringComparison.Ordinal);
        var stop = rest.IndexOf(ObsidianVault.NoteEnd, StringComparison.Ordinal);
        // Stryker disable once Equality : marker indexes are -1 or at least 5, and the two markers never start at the same index.
        if (start < 0 || stop < start
            || rest.IndexOf(ObsidianVault.NoteStart, start + 1, StringComparison.Ordinal) >= 0
            || rest.IndexOf(ObsidianVault.NoteEnd, stop + 1, StringComparison.Ordinal) >= 0)
        {
            return (null, VaultIgnoreReason.NoNoteMarkers);
        }

        var body = rest[(start + ObsidianVault.NoteStart.Length)..stop].Trim();
        return (new VaultNote(artist, version, body, noteId), null);
    }

    /// <summary>Whether Sonstellation's note now is the very note (identity and version) the export wrote, or both are "no note".</summary>
    public static bool IsExportedState(VaultNote note, CurrentNote? current)
    {
        ArgumentNullException.ThrowIfNull(note);
        return note.ExportedVersion == current?.Version && note.ExportedNoteId == current?.Id;
    }

    /// <summary>
    /// What to do with a vault note, given Sonstellation's note now (<paramref name="current"/>, null when there is none) and the text the note
    /// had when exported (<paramref name="exportedText"/>: "" when the export had no note, null when unknown — that version is no longer kept,
    /// or the note was deleted and written again since).
    /// </summary>
    public static VaultImportAction Decide(VaultNote note, CurrentNote? current, string? exportedText)
    {
        ArgumentNullException.ThrowIfNull(note);
        if (note.Body == Exported(current?.Body)) return VaultImportAction.Unchanged;
        if (IsExportedState(note, current)) return VaultImportAction.Apply;
        if (exportedText is not null && note.Body == Exported(exportedText)) return VaultImportAction.Unchanged;
        return VaultImportAction.Conflict;
    }

    /// <summary>The note to store for a vault note: the export's defused marker text restored; empty means "delete the note".</summary>
    public static string NoteText(VaultNote note)
    {
        ArgumentNullException.ThrowIfNull(note);
        return note.Body.Replace("sonstellation&#58;note", "sonstellation:note", StringComparison.Ordinal);
    }

    /// <summary>A note as the export writes it between the markers ("" for no note).</summary>
    public static string Exported(string? note) => string.IsNullOrWhiteSpace(note) ? "" : Lf(ObsidianVault.NoteBody(note)).Trim();

    private static string Lf(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');

    // Stryker disable once Equality : with "> 2" the value "" stays two quote characters, which is no GUID or number either.
    private static string Unquote(string value) =>
        value.Length >= 2 && ((value[0] == '"' && value[^1] == '"') || (value[0] == '\'' && value[^1] == '\'')) ? value[1..^1] : value;
}
