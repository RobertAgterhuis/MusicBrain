using Sonstellation.Domain.Access;
using Sonstellation.Domain.Admin;
using Sonstellation.Domain.Personal;

namespace Sonstellation.Application.Ports;

// D-60 / D-64 (ADR 0021): the user list in the application's own database (schema access). The API reads it for every request and changes
// it for administrators; the worker records the sign-in account it created for an invitation.

/// <summary>Where the sign-in account of an invited person stands, where the installation creates it (Keycloak).</summary>
public enum AccountState
{
    /// <summary>Nothing is created for this entry: the provider's own sign-up is the way in, or the entry was adopted from before the list.</summary>
    None,

    /// <summary>The worker has been asked to create the account.</summary>
    Pending,

    /// <summary>The worker created the account, with the temporary password the administrator was shown.</summary>
    Created,

    /// <summary>A sign-in account with this address existed already; the entry was linked to it and it keeps its own password.</summary>
    Linked,

    /// <summary>The worker could not create the account (see the error code); the administrator can try again.</summary>
    Failed,
}

/// <summary>One entry of the user list. <see cref="Email"/> is null for an entry adopted from before the list existed.</summary>
public sealed record UserEntry(
    Guid Id, string? Email, UserStatus Status, AccessRole Role, string? Issuer, string? Subject, AccountState Account, string? AccountError,
    string? InvitedBy, DateTimeOffset CreatedAt, DateTimeOffset? ActivatedAt)
{
    /// <summary>Whether this is the entry of <paramref name="identity"/> (bound entries only: an invitation is nobody's yet).</summary>
    public bool Is(OidcIdentity? identity) =>
        identity is not null && Issuer is not null && Subject is not null
        && string.Equals(Issuer, identity.Issuer, StringComparison.Ordinal) && string.Equals(Subject, identity.Subject, StringComparison.Ordinal);
}

public enum EntryChangeOutcome
{
    NotFound,
    Changed,

    /// <summary>The entry already is what was asked for: nothing written, nothing audited.</summary>
    Unchanged,

    /// <summary>The entry is not in a status this change applies to (rule user-list-v1).</summary>
    NotApplicable,
    OwnAccess,
    LastAdministrator,
}

/// <summary>
/// What a change of an entry comes to, decided under the list's lock from the row as it is then. Only <see cref="EntryChangeOutcome.Changed"/>
/// writes: the status and role to store (ignored for a removal) and the audit row that lands with them.
/// </summary>
public sealed record EntryChangePlan(EntryChangeOutcome Outcome, UserStatus Status, AccessRole Role, AuditEntry? Audit)
{
    public static EntryChangePlan Refused(EntryChangeOutcome outcome, UserEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return new(outcome, entry.Status, entry.Role, null);
    }
}

public sealed record EntryChangeResult(EntryChangeOutcome Outcome, UserEntry? Entry);

public enum AccountRecorded
{
    Recorded,

    /// <summary>The entry was removed or is no invitation any more.</summary>
    InvitationGone,

    /// <summary>Another entry of the list already belongs to this sign-in account (an entry adopted without an address, usually).</summary>
    AlreadyListed,
}

public enum AddressRecorded
{
    Recorded,

    /// <summary>Recorded, and the unused invitation that held the address was removed: the same person, invited while their address was unknown.</summary>
    InvitationReplaced,

    /// <summary>The entry has an address already.</summary>
    Unchanged,

    /// <summary>Another entry that is not provably the same person holds the address: nothing changed.</summary>
    Conflict,

    /// <summary>The entry is not on the list any more.</summary>
    Gone,
}

/// <summary>The user list (schema <c>access</c>).</summary>
public interface IAccessStore
{
    /// <summary>
    /// The entry bound to this identity, or — where invitations are bound by subject — the invitation that holds this subject and is nobody's
    /// yet. Null when the list knows neither.
    /// </summary>
    Task<UserEntry?> FindForCallerAsync(OidcIdentity identity, bool includeUnboundSubject, CancellationToken cancellationToken);

    /// <summary>
    /// First sign-in, bound by subject: the invitation holding this subject becomes Active and takes the token's issuer. One statement; null
    /// when no such invitation is left (a concurrent first request won, or it was removed). The audit row lands with it.
    /// </summary>
    Task<UserEntry?> ActivateBySubjectAsync(OidcIdentity identity, DateTimeOffset at, AuditEntry audit, CancellationToken cancellationToken);

    /// <summary>
    /// First sign-in, bound by a verified address: the invitation for <paramref name="address"/> that holds no subject yet becomes Active and
    /// takes the token's issuer and subject. One statement; null when there is none.
    /// </summary>
    Task<UserEntry?> BindByAddressAsync(string address, OidcIdentity identity, DateTimeOffset at, AuditEntry audit, CancellationToken cancellationToken);

    /// <summary>Every entry: administrators first, then by address; entries without an address last.</summary>
    Task<IReadOnlyList<UserEntry>> ListAsync(CancellationToken cancellationToken);

    Task<UserEntry?> GetAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Adds an invitation with its audit row; null when the address is on the list already.</summary>
    Task<UserEntry?> AddAsync(UserEntry entry, AuditEntry audit, CancellationToken cancellationToken);

    /// <summary>
    /// Changes or removes an entry under the list's lock: the row is read again, <paramref name="decide"/> gets it with the number of
    /// <em>other</em> active administrators and answers what to do (rule access-guard-v1). The audit row lands with the change.
    /// </summary>
    Task<EntryChangeResult> ChangeAsync(Guid id, bool remove, Func<UserEntry, int, EntryChangePlan> decide, CancellationToken cancellationToken);

    /// <summary>
    /// "Delete my account": removes the caller's own entry unless that would leave no active administrator. Returns the verdict; removing an
    /// entry that is not there is allowed.
    /// </summary>
    Task<GuardVerdict> RemoveOwnAsync(OidcIdentity identity, CancellationToken cancellationToken);

    /// <summary>Whether the caller is the last active administrator (asked before "delete my account" deletes anything).</summary>
    Task<GuardVerdict> CheckLeavingAsync(OidcIdentity identity, CancellationToken cancellationToken);

    /// <summary>
    /// Marks an invitation as waiting for the worker again (a new temporary password was issued), with the audit row. False when it is no
    /// invitation any more.
    /// </summary>
    Task<bool> MarkAccountPendingAsync(Guid id, AuditEntry audit, CancellationToken cancellationToken);

    /// <summary>Worker: the sign-in account of an invitation exists; its subject is what the first sign-in is bound by.</summary>
    Task<AccountRecorded> RecordAccountAsync(Guid id, string subject, AccountState state, CancellationToken cancellationToken);

    /// <summary>Worker: the account could not be created.</summary>
    Task RecordAccountFailureAsync(Guid id, string errorCode, CancellationToken cancellationToken);

    /// <summary>
    /// Rule list-address-v1: records <paramref name="address"/> on an entry that has none, under the list's lock and with its audit rows
    /// (actor <paramref name="recordedBy"/>; never the address). An unused invitation for the same person that holds the address is removed
    /// in the same transaction.
    /// </summary>
    Task<AddressRecorded> RecordAddressAsync(Guid id, string address, string recordedBy, DateTimeOffset at, CancellationToken cancellationToken);

    /// <summary>
    /// Worker: the sign-in account an invitation's address belongs to (<paramref name="subject"/>) turns out to have an entry already. Then
    /// the invitation — if it is still an unused one — is removed and that entry gets the address if it has none (rule list-address-v1), in
    /// one transaction with the audit rows. False, and nothing changed, when no other entry holds this subject.
    /// </summary>
    Task<bool> FoldDuplicateInvitationAsync(Guid invitationId, string subject, string address, string foldedBy, DateTimeOffset at, CancellationToken cancellationToken);

    /// <summary>
    /// Setup and the developer command: puts an account the installation already knows the subject of on the list as an invitation with a
    /// role, or raises the role of the entry that is there. Never lowers a role, never touches a bound entry's identity. An entry of this
    /// account that has no address gets <paramref name="email"/> (rule list-address-v1).
    /// </summary>
    Task<UserEntry> EnsureListedAsync(string? email, string subject, AccessRole role, string listedBy, Guid newId, DateTimeOffset at, CancellationToken cancellationToken);
}

/// <summary>A sign-in account at the provider that carries an invited address.</summary>
/// <param name="Id">The provider's id of the account: the subject of its tokens.</param>
/// <param name="CreatedFor">The user-list entry the worker created this account for (its marker), or null: somebody else made it, or setup did.</param>
/// <param name="AddressVerified">The provider says the address is this account's and verified.</param>
public sealed record InvitationAccount(string Id, Guid? CreatedFor, bool AddressVerified);

/// <summary>
/// The provider's admin API as far as invitations need it (Keycloak in the worker, through the lasting client
/// <c>sonstellation-invitations</c> whose service account may manage the realm's users and nothing else). The API holds no such credential.
/// </summary>
public interface IInvitationAccounts
{
    /// <summary>The account whose e-mail address or user name is exactly this address, or null.</summary>
    Task<InvitationAccount?> FindAsync(string address, CancellationToken cancellationToken);

    /// <summary>Whether tokens of <paramref name="issuer"/> come from the realm this client manages: only those subjects are its accounts' ids.</summary>
    bool Issues(string issuer);

    /// <summary>
    /// The normalised address the provider holds for the account with this id (its e-mail address, else a user name that is one), or null:
    /// no such account any more, or it carries no address.
    /// </summary>
    Task<string?> FindAddressAsync(string subject, CancellationToken cancellationToken);

    /// <summary>Creates an enabled account with a temporary password (the provider asks for a new one at the first sign-in), marked with the entry it is for.</summary>
    Task<string> CreateAsync(string address, string temporaryPassword, Guid entryId, CancellationToken cancellationToken);

    /// <summary>Sets a new temporary password on an account the installation created.</summary>
    Task SetTemporaryPasswordAsync(string accountId, string temporaryPassword, CancellationToken cancellationToken);
}
