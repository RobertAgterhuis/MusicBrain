using Sonstellation.Application.Ports;
using Sonstellation.Domain.Common;
using Sonstellation.Domain.Personal;

namespace Sonstellation.Application.Personal;

/// <summary>The result of changing a note.</summary>
public abstract record NoteChange
{
    private NoteChange()
    {
    }

    public sealed record Invalid(IReadOnlyList<(string Field, string Message)> Errors) : NoteChange;

    /// <summary>The target is not a catalogue entity, or the note to change or delete does not exist.</summary>
    public sealed record NotFound : NoteChange;

    public sealed record Conflict : NoteChange;

    public sealed record Saved(NoteRecord Note) : NoteChange;

    public sealed record Deleted : NoteChange;
}

/// <summary>FR-092 notes (rule note-v1) for the signed-in owner; owner-access-v1 checked again on everything the store returns.</summary>
public sealed class PersonalNoteService(PersonalAccountService accounts, IPersonalNoteStore store, ICatalogLookup catalog, TimeProvider time, IIdGenerator ids)
{
    public const int HistoryLimit = NoteRules.KeptVersions;

    public async Task<NoteRecord?> GetAsync(EntityRef target, CancellationToken cancellationToken)
    {
        var me = await accounts.RequireAccountAsync(cancellationToken).ConfigureAwait(false);
        if (!NoteRules.IsTarget(target.Kind)) return null;
        var note = await store.GetNoteAsync(me.Id, target, cancellationToken).ConfigureAwait(false);
        return note is not null && OwnerAccess.Allows(true, me.Id, note.Owner) ? note : null;
    }

    public async Task<NoteChange> SaveAsync(EntityRef target, string? body, int? expectedVersion, CancellationToken cancellationToken)
    {
        var me = await accounts.RequireAccountAsync(cancellationToken).ConfigureAwait(false);
        var errors = NoteRules.Validate(body);
        if (errors.Count > 0) return new NoteChange.Invalid(errors);
        if (expectedVersion is < 1) return new NoteChange.Invalid([("version", "A version starts at 1.")]);
        if (!NoteRules.IsTarget(target.Kind) || !await catalog.ExistsAsync(target, cancellationToken).ConfigureAwait(false)) return new NoteChange.NotFound();
        var write = await store.SaveNoteAsync(me.Id, target, body!, expectedVersion, ids.NewId(), time.GetUtcNow(), cancellationToken).ConfigureAwait(false);
        return write.Outcome switch
        {
            NoteWriteOutcome.Done when write.Note is { } note && OwnerAccess.Allows(true, me.Id, note.Owner) => new NoteChange.Saved(note),
            NoteWriteOutcome.Conflict => new NoteChange.Conflict(),
            _ => new NoteChange.NotFound(),
        };
    }

    public async Task<NoteChange> DeleteAsync(EntityRef target, int expectedVersion, CancellationToken cancellationToken)
    {
        var me = await accounts.RequireAccountAsync(cancellationToken).ConfigureAwait(false);
        if (!NoteRules.IsTarget(target.Kind)) return new NoteChange.NotFound();
        return await store.DeleteNoteAsync(me.Id, target, expectedVersion, cancellationToken).ConfigureAwait(false) switch
        {
            NoteWriteOutcome.Done => new NoteChange.Deleted(),
            NoteWriteOutcome.Conflict => new NoteChange.Conflict(),
            _ => new NoteChange.NotFound(),
        };
    }

    public async Task<IReadOnlyList<NoteVersion>> HistoryAsync(EntityRef target, CancellationToken cancellationToken)
    {
        var me = await accounts.RequireAccountAsync(cancellationToken).ConfigureAwait(false);
        return NoteRules.IsTarget(target.Kind) ? await store.GetHistoryAsync(me.Id, target, HistoryLimit, cancellationToken).ConfigureAwait(false) : [];
    }
}
