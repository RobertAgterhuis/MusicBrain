using Sonstellation.Domain.Admin;
using Sonstellation.Domain.Common;
using Sonstellation.Domain.Personal;
using Sonstellation.Domain.Narration;

namespace Sonstellation.Application.Ports;

/// <summary>
/// FR-090: accounts in schema <c>personal</c>. Every implementation runs under row-level security (NFR-05): a call sees the caller's own rows
/// and nothing else, whatever its SQL says.
/// </summary>
public interface IPersonalAccountStore
{
    /// <summary>
    /// The account of <paramref name="identity"/>, created on first use with <paramref name="newId"/> and <paramref name="now"/>. Idempotent and
    /// safe under concurrency: two first requests of the same person end with one account.
    /// </summary>
    Task<User> EnsureAsync(OidcIdentity identity, Guid newId, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>The account of <paramref name="identity"/> without creating one (NFR-06: deleting must never create an account first).</summary>
    Task<User?> FindAsync(OidcIdentity identity, CancellationToken cancellationToken);
}

/// <summary>A map as stored (FR-091): artists in the owner's order, a version for optimistic concurrency, the share token when shared (D-41).</summary>
public sealed record MapRecord(
    Guid Id, UserId Owner, string Name, string? Description, int Version, string? ShareToken, IReadOnlyList<Guid> Artists,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);

public sealed record MapListItem(Guid Id, string Name, int ArtistCount, bool IsShared, DateTimeOffset UpdatedAt);

/// <summary>A trail (FR-091): its distinct artists in first-visit order, and the map it was kept as.</summary>
public sealed record TrailRecord(Guid Id, DateTimeOffset StartedAt, DateTimeOffset LastStepAt, int StepCount, Guid? KeptMapId, IReadOnlyList<Guid> Artists);

/// <summary>A new or changed map: validated by <see cref="Domain.Personal.MapRules"/> before it reaches the store.</summary>
public sealed record MapDraft(string Name, string? Description, IReadOnlyList<Guid> Artists);

public enum MapUpdateOutcome { Updated, NotFound, Conflict }

/// <summary>
/// FR-091 / D-38 / D-41: trails and maps in schema <c>personal</c>. Every owner method runs under row-level security as its <c>owner</c>;
/// <see cref="GetSharedMapAsync"/> sees only the map whose share token it is given; <see cref="DeleteExpiredTrailsAsync"/> may delete only
/// unkept trails older than the cut-off (a database policy, not just this code).
/// </summary>
public interface IPersonalMapStore
{
    /// <summary>Appends a step under rule trail-session-v1 (one transaction, serialised per owner); returns the trail it landed in.</summary>
    Task<TrailHead> RecordStepAsync(UserId owner, EntityRef entity, string lens, int? year, DateTimeOffset now, Guid newTrailId, CancellationToken cancellationToken);

    Task<IReadOnlyList<TrailRecord>> ListTrailsAsync(UserId owner, int limit, CancellationToken cancellationToken);

    /// <summary>Keeps a trail as a new map; when it is already kept, returns that map. Null when the trail is not the owner's.</summary>
    Task<Guid?> KeepTrailAsync(UserId owner, Guid trailId, MapDraft draft, Guid newMapId, DateTimeOffset now, CancellationToken cancellationToken);

    Task<TrailRecord?> GetTrailAsync(UserId owner, Guid trailId, CancellationToken cancellationToken);

    Task CreateMapAsync(UserId owner, Guid id, MapDraft draft, DateTimeOffset now, CancellationToken cancellationToken);

    Task<IReadOnlyList<MapListItem>> ListMapsAsync(UserId owner, CancellationToken cancellationToken);

    Task<MapRecord?> GetMapAsync(UserId owner, Guid id, CancellationToken cancellationToken);

    Task<MapUpdateOutcome> UpdateMapAsync(UserId owner, Guid id, int expectedVersion, MapDraft draft, DateTimeOffset now, CancellationToken cancellationToken);

    Task<bool> DeleteMapAsync(UserId owner, Guid id, CancellationToken cancellationToken);

    /// <summary>Sets (or with null, revokes) the share token. False when the map is not the owner's.</summary>
    Task<bool> SetShareTokenAsync(UserId owner, Guid id, string? token, DateTimeOffset now, CancellationToken cancellationToken);

    Task<MapRecord?> GetSharedMapAsync(string token, CancellationToken cancellationToken);

    /// <summary>Deletes every trail not kept as a map whose last step is before <paramref name="cutoff"/>; returns how many.</summary>
    Task<int> DeleteExpiredTrailsAsync(DateTimeOffset cutoff, CancellationToken cancellationToken);
}

/// <summary>FR-092: a person's note on one catalogue target (rule note-v1).</summary>
public sealed record NoteRecord(Guid Id, UserId Owner, EntityRef Target, string Body, int Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);

/// <summary>FR-092: one saved version of a note (history row).</summary>
public sealed record NoteVersion(int Version, string Body, DateTimeOffset ChangedAt);

/// <summary>An artist note's text and version (FR-096 export, FR-097 re-import).</summary>
public sealed record ArtistNote(Guid Id, string Body, int Version);

public enum NoteWriteOutcome
{
    Done,
    NotFound,
    Conflict,
}

/// <summary>The result of saving a note: the note as stored when <see cref="NoteWriteOutcome.Done"/>.</summary>
public sealed record NoteWrite(NoteWriteOutcome Outcome, NoteRecord? Note);

/// <summary>FR-092: notes, owner-scoped. Saving without an expected version creates the note (conflict when one exists already).</summary>
public interface IPersonalNoteStore
{
    Task<NoteRecord?> GetNoteAsync(UserId owner, EntityRef target, CancellationToken cancellationToken);

    Task<NoteWrite> SaveNoteAsync(UserId owner, EntityRef target, string body, int? expectedVersion, Guid newId, DateTimeOffset now, CancellationToken cancellationToken);

    Task<NoteWriteOutcome> DeleteNoteAsync(UserId owner, EntityRef target, int expectedVersion, CancellationToken cancellationToken);

    Task<IReadOnlyList<NoteVersion>> GetHistoryAsync(UserId owner, EntityRef target, int limit, CancellationToken cancellationToken);

    /// <summary>The owner's notes on these artists (artist id → text).</summary>
    Task<IReadOnlyDictionary<Guid, string>> GetArtistNotesAsync(UserId owner, IReadOnlyCollection<Guid> artists, CancellationToken cancellationToken);

    /// <summary>FR-096 / FR-097: the owner's notes on these artists with their versions, read in one statement (the export writes both).</summary>
    Task<IReadOnlyDictionary<Guid, ArtistNote>> GetArtistNoteRecordsAsync(UserId owner, IReadOnlyCollection<Guid> artists, CancellationToken cancellationToken);

    /// <summary>D-41: the map owner's notes on the artists of the map shared with this token.</summary>
    Task<IReadOnlyDictionary<Guid, string>> GetSharedArtistNotesAsync(string token, CancellationToken cancellationToken);
}

/// <summary>FR-093: a personal link as stored — the pair in canonical order (personal-link-v1), never a catalog relation.</summary>
public sealed record PersonalLinkRecord(Guid Id, UserId Owner, Guid Low, Guid High, string Label, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);

/// <summary>FR-094: the owner's marks on one artist.</summary>
public sealed record ArtistMarks(bool Favourite, IReadOnlyList<string> Tags);

public sealed record TagCount(string Name, int Count);

public enum MarkWriteOutcome
{
    Done,
    NotFound,

    /// <summary>The owner already has a link between these two artists.</summary>
    Duplicate,

    /// <summary>A per-user bound of personal-link-v1 or tag-v1 would be exceeded; nothing written.</summary>
    LimitReached,
}

/// <summary>Owner-scoped personal links, tags and favourites (FR-093, FR-094). Every call takes the caller's user id; RLS enforces it again.</summary>
public interface IPersonalMarkStore
{
    Task<IReadOnlyList<PersonalLinkRecord>> GetLinksAsync(UserId owner, Guid artist, CancellationToken cancellationToken);

    Task<(MarkWriteOutcome Outcome, PersonalLinkRecord? Link)> CreateLinkAsync(
        UserId owner, Guid id, Guid low, Guid high, string label, DateTimeOffset now, CancellationToken cancellationToken);

    Task<MarkWriteOutcome> UpdateLinkAsync(UserId owner, Guid id, string label, DateTimeOffset now, CancellationToken cancellationToken);

    Task<MarkWriteOutcome> DeleteLinkAsync(UserId owner, Guid id, CancellationToken cancellationToken);

    /// <summary>The owner's links with both ends among the given artists (a map).</summary>
    Task<IReadOnlyList<PersonalLinkRecord>> GetLinksAmongAsync(UserId owner, IReadOnlyCollection<Guid> artists, CancellationToken cancellationToken);

    /// <summary>D-41: the map owner's links with both ends on the shared map, read as the share viewer.</summary>
    Task<IReadOnlyList<PersonalLinkRecord>> GetSharedLinksAsync(string token, CancellationToken cancellationToken);

    Task<ArtistMarks> GetMarksAsync(UserId owner, Guid artist, CancellationToken cancellationToken);

    /// <summary>Replaces the owner's favourite flag and tag set on one artist; tags left without artists are removed.</summary>
    Task<MarkWriteOutcome> SetMarksAsync(
        UserId owner, Guid artist, bool favourite, IReadOnlyList<string> tags, Func<Guid> newId, DateTimeOffset now, CancellationToken cancellationToken);

    Task<IReadOnlyList<TagCount>> GetTagsAsync(UserId owner, CancellationToken cancellationToken);

    Task<IReadOnlyDictionary<Guid, ArtistMarks>> GetMarksAmongAsync(UserId owner, IReadOnlyCollection<Guid> artists, CancellationToken cancellationToken);
}

/// <summary>NFR-06: one personal table as the owner's rows (a JSON array, rows in a fixed order), for the data export.</summary>
public sealed record OwnedTable(string Name, string RowsJson);

/// <summary>NFR-06: the owner's whole personal layer — every table of the personal schema, read under row-level security — and its deletion.</summary>
public interface IPersonalDataStore
{
    /// <summary>Every table of the personal schema with the owner's rows, ordered by table name; a new table is included without code changes.</summary>
    Task<IReadOnlyList<OwnedTable>> ExportAsync(UserId owner, CancellationToken cancellationToken);

    /// <summary>Deletes the account and, by cascade, every row it owns in one transaction. False when there was no account (idempotent).</summary>
    Task<bool> DeleteAccountAsync(UserId owner, CancellationToken cancellationToken);
}

/// <summary>NFR-06 / D-42: a deleted user whose sign-in account an administrator still has to remove in the identity provider.</summary>
public sealed record PendingAccountDeletion(Guid Id, string Issuer, string Subject, DateTimeOffset DeletedAt);

/// <summary>NFR-06 / D-42: the deletion queue for administrators and the pseudonymisation of a deleted user's AI usage.</summary>
public interface IAccountDeletionStore
{
    /// <summary>Queues the identity (and its AI usage bucket) for removal in the identity provider; repeating is harmless.</summary>
    Task RecordAsync(OidcIdentity identity, string usageBucket, Guid newId, DateTimeOffset at, CancellationToken cancellationToken);

    /// <summary>One queue entry, or null.</summary>
    Task<PendingAccountDeletion?> GetAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Oldest first.</summary>
    Task<IReadOnlyList<PendingAccountDeletion>> ListPendingAsync(CancellationToken cancellationToken);

    /// <summary>
    /// In one transaction: renames the entry's AI usage bucket to <c>deleted</c> (the costs still count against the monthly cap but no longer
    /// name anyone; rows written after the account deletion are caught too), removes the entry and writes the audit row without the user's
    /// identity. False when the entry was not there.
    /// </summary>
    Task<bool> ResolveAsync(Guid id, AuditEntry audit, CancellationToken cancellationToken);

    /// <summary>The user's own AI usage rows as a JSON array (no other user's rows), for the data export.</summary>
    Task<string> ExportUsageAsync(string usageBucket, CancellationToken cancellationToken);
}

/// <summary>
/// FR-111 / ADR 0011 §5: the caller's AI consents in <c>personal.ai_consent</c>. A grant is a new row; a revocation stamps the active row, so the
/// rows are the record of consent (who, which scope, when given, when withdrawn).
/// </summary>
public interface IPersonalConsentStore
{
    /// <summary>Per scope the latest consent (active, or the last one revoked); a scope never consented to is absent.</summary>
    Task<IReadOnlyList<ScopedConsent>> GetAsync(UserId owner, CancellationToken cancellationToken);

    /// <summary>Grants <paramref name="scope"/>; an active consent for it is returned unchanged (repeating a grant is harmless).</summary>
    Task<ScopedConsent> GrantAsync(UserId owner, ConsentScope scope, Guid newId, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>
    /// Revokes the active consent for <paramref name="scope"/> and, in the same transaction, deletes every narration made with the owner's
    /// personal data (ADR 0011 §5). False when there was nothing to revoke (the narrations are deleted anyway).
    /// </summary>
    Task<bool> RevokeAsync(UserId owner, ConsentScope scope, DateTimeOffset now, CancellationToken cancellationToken);
}

/// <summary>ADR 0011 §5: narrations that included the owner's personal data, stored owner-scoped in <c>personal</c>; never in the shared cache.</summary>
public interface IPersonalNarrationStore
{
    Task<StoredNarration?> FindAsync(UserId owner, NarrationCacheKey key, CancellationToken cancellationToken);

    /// <summary>Stores a narration with the consent ids it was made under (AI-08); a record with the same key already stored wins.</summary>
    Task SaveAsync(UserId owner, StoredNarration narration, IReadOnlyList<Guid> consentIds, CancellationToken cancellationToken);
}
