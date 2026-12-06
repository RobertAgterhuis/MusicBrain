using Sonstellation.Application.Ports;
using Sonstellation.Domain.Common;
using Sonstellation.Domain.Personal;

namespace Sonstellation.Application.Personal;

/// <summary>What happened to one file of an uploaded vault (FR-097).</summary>
public enum VaultItemOutcome
{
    Applied,
    Deleted,
    Unchanged,
    Conflict,
    Invalid,
    Ignored,
}

/// <summary>
/// One line of the re-import report. For a conflict both texts and Sonstellation's version are given, so the person can choose: keeping the
/// vault's text is an ordinary note save against <see cref="CurrentVersion"/> (compare-and-set), keeping Sonstellation's needs nothing.
/// </summary>
public sealed record VaultImportItem(
    string Path, VaultItemOutcome Outcome, Guid? Artist, string? Reason, string? VaultText = null, string? CurrentText = null, int? CurrentVersion = null);

public sealed record VaultImportReport(IReadOnlyList<VaultImportItem> Items);

/// <summary>
/// FR-097 / D-39: re-import of an exported vault (rule vault-import-v1). Only the owner's artist notes are written, each through the note
/// store's compare-and-set on the version read just before, and only when the vault alone changed the note since the export; everything else
/// in the vault (facts, relations, frontmatter, names, new files) is reported, never imported. No artist is added to any map.
/// </summary>
public sealed class VaultImportService(PersonalAccountService accounts, IPersonalNoteStore store, ICatalogLookup catalog, TimeProvider time, IIdGenerator ids)
{
    /// <summary>
    /// At most this many notes are considered per upload (a map has at most 200 artists); the rest are reported as <c>tooMany</c>. With
    /// note-v1's 10,000 characters this bounds the report: a conflict carries at most two texts (security review 3.10, M1).
    /// </summary>
    public const int MaxNotes = 250;

    public const int MaxReportedPath = 512;

    /// <exception cref="VaultArchiveException">The upload is no usable ZIP; nothing was imported.</exception>
    public async Task<VaultImportReport> ImportAsync(byte[] zip, CancellationToken cancellationToken)
    {
        var me = await accounts.RequireAccountAsync(cancellationToken).ConfigureAwait(false);
        var files = VaultArchive.Read(zip);
        var items = new List<VaultImportItem>(files.Count);
        var seen = new HashSet<Guid>();
        foreach (var file in files)
        {
            var path = ReportedPath(file.Path);
            if (file.Problem is { } problem)
            {
                items.Add(new VaultImportItem(path, VaultItemOutcome.Ignored, null, problem));
                continue;
            }

            var (note, ignored) = VaultImport.Read(file.Path, file.Content!);
            if (note is null)
            {
                items.Add(new VaultImportItem(path, VaultItemOutcome.Ignored, null, Wire(ignored!.Value)));
                continue;
            }

            if (!seen.Add(note.Mbid))
            {
                items.Add(new VaultImportItem(path, VaultItemOutcome.Ignored, note.Mbid, "duplicateArtist"));
                continue;
            }

            if (seen.Count > MaxNotes)
            {
                items.Add(new VaultImportItem(path, VaultItemOutcome.Ignored, note.Mbid, "tooMany"));
                continue;
            }

            items.Add(await ImportNoteAsync(me.Id, path, note, cancellationToken).ConfigureAwait(false));
        }

        return new VaultImportReport(items);
    }

    private async Task<VaultImportItem> ImportNoteAsync(UserId owner, string path, VaultNote note, CancellationToken cancellationToken)
    {
        var target = new EntityRef(EntityKind.Artist, note.Mbid);
        if (!await catalog.ExistsAsync(target, cancellationToken).ConfigureAwait(false))
        {
            return new VaultImportItem(path, VaultItemOutcome.Ignored, note.Mbid, "unknownArtist");
        }

        // A vault text no note may hold is refused before anything else, and never echoed back (security review 3.10, M1: report size).
        var text = VaultImport.NoteText(note);
        var errors = text.Length == 0 ? [] : NoteRules.Validate(text);
        if (errors.Count > 0) return new VaultImportItem(path, VaultItemOutcome.Invalid, note.Mbid, errors[0].Message);

        var current = await CurrentAsync(owner, target, cancellationToken).ConfigureAwait(false);
        var exportedText = await ExportedTextAsync(owner, target, note, current, cancellationToken).ConfigureAwait(false);
        switch (VaultImport.Decide(note, current, exportedText))
        {
            case VaultImportAction.Unchanged:
                return new VaultImportItem(path, VaultItemOutcome.Unchanged, note.Mbid, null);
            case VaultImportAction.Conflict:
                return Conflict(path, note, current);
        }

        if (text.Length == 0)
        {
            // Apply with an empty vault note means: the very note the export wrote is still there, unchanged, and the vault emptied it.
            var outcome = await store.DeleteNoteAsync(owner, target, current!.Version, cancellationToken).ConfigureAwait(false);
            return outcome == NoteWriteOutcome.Done
                ? new VaultImportItem(path, VaultItemOutcome.Deleted, note.Mbid, null)
                : Conflict(path, note, await CurrentAsync(owner, target, cancellationToken).ConfigureAwait(false));
        }

        var write = await store.SaveNoteAsync(owner, target, text, current?.Version, ids.NewId(), time.GetUtcNow(), cancellationToken).ConfigureAwait(false);
        return write.Outcome == NoteWriteOutcome.Done
            ? new VaultImportItem(path, VaultItemOutcome.Applied, note.Mbid, null)
            : Conflict(path, note, await CurrentAsync(owner, target, cancellationToken).ConfigureAwait(false));
    }

    private async Task<CurrentNote?> CurrentAsync(UserId owner, EntityRef target, CancellationToken cancellationToken)
    {
        var note = await store.GetNoteAsync(owner, target, cancellationToken).ConfigureAwait(false);
        return note is not null && OwnerAccess.Allows(true, owner, note.Owner) ? new CurrentNote(note.Id, note.Version, note.Body) : null;
    }

    /// <summary>
    /// The note's text when exported: "" when the export had none; the kept version of the same note (same identity); null otherwise —
    /// the version is no longer kept, the vault predates <c>note_id</c>, or the note was deleted and written again since.
    /// </summary>
    private async Task<string?> ExportedTextAsync(UserId owner, EntityRef target, VaultNote note, CurrentNote? current, CancellationToken cancellationToken)
    {
        if (note.ExportedVersion is null && note.ExportedNoteId is null) return "";
        if (current is null || note.ExportedNoteId != current.Id || note.ExportedVersion is not { } version) return null;
        var history = await store.GetHistoryAsync(owner, target, NoteRules.KeptVersions, cancellationToken).ConfigureAwait(false);
        return history.FirstOrDefault(v => v.Version == version)?.Body;
    }

    private static VaultImportItem Conflict(string path, VaultNote note, CurrentNote? current) =>
        new(path, VaultItemOutcome.Conflict, note.Mbid, null, VaultImport.NoteText(note), current?.Body, current?.Version);

    /// <summary>Reported paths are cut to <see cref="MaxReportedPath"/> characters (a ZIP may name entries at any length).</summary>
    public static string ReportedPath(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return path.Length <= MaxReportedPath ? path : string.Concat(path.AsSpan(0, MaxReportedPath - 1), "…");
    }

    private static string Wire(VaultIgnoreReason reason) => reason switch
    {
        VaultIgnoreReason.NotANote => "notANote",
        VaultIgnoreReason.NoArtistId => "noArtistId",
        VaultIgnoreReason.BadNoteVersion => "badNoteVersion",
        VaultIgnoreReason.BadNoteId => "badNoteId",
        _ => "noNoteMarkers",
    };
}
