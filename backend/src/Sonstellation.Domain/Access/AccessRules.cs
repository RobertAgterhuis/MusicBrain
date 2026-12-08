namespace Sonstellation.Domain.Access;

// D-60 / D-64 (ADR 0021): who may use the installation and what they may do there is decided by the application's own user list, not by
// the sign-in provider. The provider only proves who somebody is. Every rule here is pure and versioned; Critical tier.

/// <summary>The three roles of D-60. Stored and shown under the names of <see cref="AccessNames"/>.</summary>
public enum AccessRole
{
    User,

    /// <summary>Source data updates and database maintenance; no users, no settings.</summary>
    DataManager,
    Administrator,
}

/// <summary>One right per function. Every endpoint, every use case and every admin screen section asks for exactly one of these.</summary>
public enum AccessRight
{
    /// <summary>Explore the catalogue and keep one's own maps, notes, links and AI key.</summary>
    UseApp,

    /// <summary>The screen "Users and rights": invite, change a role, disable, enable, remove.</summary>
    ManageUsers,

    /// <summary>Installation settings and external-service credentials (FR-110).</summary>
    ChangeSettings,

    /// <summary>Check for and install new source data; see and cancel the worker's jobs (D-53).</summary>
    RunDataUpdates,

    /// <summary>Database status and maintenance (D-54).</summary>
    RunMaintenance,

    /// <summary>The change log (who changed what, when).</summary>
    SeeAudit,

    /// <summary>The list of deleted accounts whose sign-in account is still to be removed at the provider (D-42).</summary>
    HandleDeletedAccounts,
}

/// <summary>
/// Rule <c>rights-matrix-v1</c> (D-60): role × right → allowed. Deny by default: a pair the table does not name is refused, so a right added
/// tomorrow belongs to nobody until it is named here. The same table is shown on the screen "Users and rights" and in the help.
/// </summary>
public static class RightsMatrix
{
    public const string Version = "rights-matrix-v1";

    public static bool Allows(AccessRole role, AccessRight right) => (role, right) switch
    {
        (AccessRole.User, AccessRight.UseApp) => true,
        (AccessRole.DataManager, AccessRight.UseApp or AccessRight.RunDataUpdates or AccessRight.RunMaintenance) => true,
        (AccessRole.Administrator, AccessRight.UseApp or AccessRight.ManageUsers or AccessRight.ChangeSettings or AccessRight.RunDataUpdates
            or AccessRight.RunMaintenance or AccessRight.SeeAudit or AccessRight.HandleDeletedAccounts) => true,
        _ => false,
    };

    /// <summary>The rights of a role, in declaration order.</summary>
    public static IReadOnlyList<AccessRight> RightsOf(AccessRole role) => [.. Enum.GetValues<AccessRight>().Where(right => Allows(role, right))];
}

/// <summary>Where an entry of the user list stands.</summary>
public enum UserStatus
{
    /// <summary>On the list, never signed in yet.</summary>
    Invited,
    Active,

    /// <summary>No access; the entry and the person's own data are kept.</summary>
    Disabled,
}

public enum UserListEvent
{
    FirstSignIn,
    Disable,
    Enable,
}

/// <summary>
/// Rule <c>user-list-v1</c> (kit rule 03, adapted): Invited → Active at the first sign-in, Active ↔ Disabled by an administrator. Nothing
/// else: an invitation is removed rather than disabled, and a sign-in never switches a disabled user back on. An entry of any status may be
/// removed (subject to <see cref="AccessGuard"/>).
/// </summary>
public static class UserList
{
    public const string Version = "user-list-v1";

    /// <summary>The status after <paramref name="what"/>, or null when the list does not move that way.</summary>
    public static UserStatus? Next(UserStatus from, UserListEvent what) => (from, what) switch
    {
        (UserStatus.Invited, UserListEvent.FirstSignIn) => UserStatus.Active,
        (UserStatus.Active, UserListEvent.Disable) => UserStatus.Disabled,
        (UserStatus.Disabled, UserListEvent.Enable) => UserStatus.Active,
        _ => null,
    };
}

/// <summary>What a caller may do: a role, or nothing. <see cref="BreakGlass"/> says the role comes from the token, not from the list.</summary>
public sealed record CallerAccess(AccessRole? Role, bool BreakGlass)
{
    public static readonly CallerAccess None = new(null, false);

    public bool HasAccess => Role is not null;

    public bool Has(AccessRight right) => Role is { } role && RightsMatrix.Allows(role, right);
}

/// <summary>
/// Rule <c>access-v1</c> (D-60, D-64): a validated token gives access only through an Active entry of the user list — being able to sign in
/// at the provider gives nothing by itself. The one exception is the break-glass account: a token that carries the provider's administrator
/// role counts as Administrator whatever the list says, which is the documented way back in when no administrator is left.
/// </summary>
public static class AccessRules
{
    public const string Version = "access-v1";

    public static CallerAccess Resolve(bool authenticated, bool breakGlassRole, UserStatus? status, AccessRole? role)
    {
        if (!authenticated) return CallerAccess.None;
        if (breakGlassRole) return new CallerAccess(AccessRole.Administrator, BreakGlass: true);
        return status == UserStatus.Active && role is { } own ? new CallerAccess(own, BreakGlass: false) : CallerAccess.None;
    }
}

public enum AccessChange
{
    SetRole,
    Disable,
    Enable,
    Remove,
}

public enum GuardVerdict
{
    Allowed,

    /// <summary>Nobody changes their own role or status.</summary>
    OwnAccess,

    /// <summary>The last active administrator is never removed, disabled or demoted.</summary>
    LastAdministrator,
}

/// <summary>
/// Rule <c>access-guard-v1</c> (kit rule 03): nobody changes their own access, and the installation never loses its last active
/// administrator. "Active administrator" means status Active and role Administrator: an invited administrator has never signed in and does
/// not count. The database enforces the second half again under a lock (trigger <c>access.user_entry_guard</c>), because two
/// administrators can demote each other at the same moment.
/// </summary>
public static class AccessGuard
{
    public const string Version = "access-guard-v1";

    public static GuardVerdict Check(
        bool targetIsActor, UserStatus status, AccessRole role, AccessChange change, AccessRole? newRole, int otherActiveAdministrators)
    {
        if (targetIsActor) return GuardVerdict.OwnAccess;
        return TakesAnAdministratorAway(status, role, change, newRole) && otherActiveAdministrators < 1
            ? GuardVerdict.LastAdministrator
            : GuardVerdict.Allowed;
    }

    /// <summary>"Delete my account" removes one's own entry: allowed for everyone but the last active administrator.</summary>
    public static GuardVerdict CheckLeaving(UserStatus status, AccessRole role, int otherActiveAdministrators) =>
        IsActiveAdministrator(status, role) && otherActiveAdministrators < 1 ? GuardVerdict.LastAdministrator : GuardVerdict.Allowed;

    private static bool IsActiveAdministrator(UserStatus status, AccessRole role) => status == UserStatus.Active && role == AccessRole.Administrator;

    private static bool TakesAnAdministratorAway(UserStatus status, AccessRole role, AccessChange change, AccessRole? newRole) =>
        IsActiveAdministrator(status, role) && change switch
        {
            AccessChange.Disable or AccessChange.Remove => true,
            AccessChange.SetRole => newRole != AccessRole.Administrator,
            _ => false,
        };
}

/// <summary>The sign-in provider an installation uses (D-64). The web tier's OIDC port and the API's token validation know neither.</summary>
public enum IdentityProviderKind
{
    /// <summary>Self-hosted and the tests: the worker creates an invited person's account and records its subject.</summary>
    Keycloak,

    /// <summary>Hosted in Azure: the list entry is the invitation; nothing is created at the provider.</summary>
    EntraExternalId,
}

public enum BindingMode
{
    /// <summary>The entry already holds the subject of the account the installation created; the first token with that subject binds it.</summary>
    Subject,

    /// <summary>The entry holds only the invited address; the first token that proves that address binds it.</summary>
    VerifiedAddress,
}

public static class IdentityProviders
{
    public static BindingMode Binding(IdentityProviderKind kind) => kind switch
    {
        IdentityProviderKind.Keycloak => BindingMode.Subject,
        IdentityProviderKind.EntraExternalId => BindingMode.VerifiedAddress,
        // Stryker disable once String : the message is for the developer; the exception type is the behaviour.
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown identity provider kind."),
    };

    /// <summary>Whether an invitation makes the worker create a sign-in account (with a temporary password).</summary>
    public static bool CreatesAccounts(IdentityProviderKind kind) => kind == IdentityProviderKind.Keycloak;

    /// <summary>The kind named in configuration (<c>Access__Provider</c>), or null for anything else.</summary>
    public static IdentityProviderKind? Parse(string? name) => name switch
    {
        "keycloak" => IdentityProviderKind.Keycloak,
        "entra-external-id" => IdentityProviderKind.EntraExternalId,
        _ => null,
    };

    /// <summary>The name <see cref="Parse"/> reads.</summary>
    public static string Name(IdentityProviderKind kind) => kind switch
    {
        IdentityProviderKind.Keycloak => "keycloak",
        IdentityProviderKind.EntraExternalId => "entra-external-id",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown provider kind."),
    };
}

/// <summary>
/// Rule <c>invitation-binding-v1</c> (D-64): how an Invited entry becomes the entry of the person who signs in. After binding only issuer
/// and subject identify them; the address is never looked at again.
/// <list type="bullet">
/// <item><see cref="BindingMode.Subject"/>: only the subject the worker recorded. No claim about an address binds anything.</item>
/// <item><see cref="BindingMode.VerifiedAddress"/>: the address claim, and only with proof that the provider verified it — a claim of the
/// token that says so, or the operator's statement that this provider puts none but verified addresses in the claim. Without proof an
/// address is a text the signed-in person may have chosen, and it binds nothing.</item>
/// </list>
/// </summary>
public static class InvitationBinding
{
    public const string Version = "invitation-binding-v1";

    public static bool BindsBySubject(BindingMode mode) => mode == BindingMode.Subject;

    /// <summary>The normalised address this token may bind an invitation with, or null.</summary>
    public static string? TrustedAddress(BindingMode mode, string? addressClaim, string? verifiedClaim, bool providerVerifiesAddress)
    {
        if (mode != BindingMode.VerifiedAddress) return null;
        var proven = providerVerifiesAddress || string.Equals(verifiedClaim, "true", StringComparison.OrdinalIgnoreCase);
        return proven ? ListAddress.Normalise(addressClaim) : null;
    }
}

/// <summary>An e-mail address as the user list stores and compares it: trimmed, lower case, at most 254 characters (rule first-admin-v1's shape).</summary>
public static class ListAddress
{
    public static string? Normalise(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var address = text.Trim().ToLowerInvariant();
        return Ops.FirstAdminRules.IsEmail(address) ? address : null;
    }
}

/// <summary>What recording an address on an entry that may lack one comes to.</summary>
public enum AddressVerdict
{
    /// <summary>The entry has an address: it is never replaced.</summary>
    Unchanged,

    /// <summary>Nobody on the list holds the address: it is recorded.</summary>
    Record,

    /// <summary>An unused invitation for the same person holds it: that invitation goes, the entry gets the address.</summary>
    ReplaceInvitation,

    /// <summary>Another entry holds it that is not provably the same person: nothing changes.</summary>
    Conflict,
}

/// <summary>The entry that holds an address already: its status, whether it is bound to an identity, and the account it waits for.</summary>
public sealed record AddressHolder(UserStatus Status, bool Bound, string? Subject);

/// <summary>
/// Rule <c>list-address-v1</c> (D-60, ADR 0021): the address of an entry that has none — an account adopted from before the user list —
/// when the provider or a developer names it. An address on the list is unique, so it may already be held:
/// <list type="bullet">
/// <item>by nobody: recorded;</item>
/// <item>by an invitation nobody has used, for no account yet or for this entry's own account: the same person was invited while their
/// address was unknown. The invitation is removed and the entry gets the address — one entry per person;</item>
/// <item>by anything else — a bound entry, an invitation that waits for another account: left alone. An address never moves an identity,
/// and a person with access is never removed for one.</item>
/// </list>
/// An address recorded this way is for reading and for refusing a second invitation; it never binds a sign-in (rule invitation-binding-v1
/// binds only invitations that hold no identity).
/// </summary>
public static class ListAddressRecord
{
    public const string Version = "list-address-v1";

    public static AddressVerdict Decide(bool hasAddress, string? subject, AddressHolder? holder)
    {
        if (hasAddress) return AddressVerdict.Unchanged;
        if (holder is null) return AddressVerdict.Record;
        var unused = holder.Status == UserStatus.Invited && !holder.Bound;
        var samePerson = holder.Subject is null || string.Equals(holder.Subject, subject, StringComparison.Ordinal);
        return unused && samePerson ? AddressVerdict.ReplaceInvitation : AddressVerdict.Conflict;
    }
}

/// <summary>
/// Rule <c>temporary-password-v1</c>: the one-time password an invited person gets where the installation creates the account (Keycloak, no
/// mail server needed). 20 characters from 32 that cannot be mistaken for each other (no 0/O, no 1/I), in groups of five: 100 bits from the
/// operating system's generator. The provider asks for a new password at the first sign-in.
/// </summary>
public static class TemporaryPassword
{
    public const string Version = "temporary-password-v1";
    public const string Alphabet = "23456789ABCDEFGHJKLMNPQRSTUVWXYZ";

    public static int EntropyBytes => 20;

    public static string From(ReadOnlySpan<byte> entropy)
    {
        if (entropy.Length != EntropyBytes) throw new ArgumentException($"Exactly {EntropyBytes} random bytes.", nameof(entropy));
        var text = new char[EntropyBytes + 3];
        var at = 0;
        for (var i = 0; i < EntropyBytes; i++)
        {
            if (i > 0 && i % 5 == 0) text[at++] = '-';
            text[at++] = Alphabet[entropy[i] & 31];
        }

        return new string(text);
    }
}

/// <summary>The names roles, statuses and rights are stored and shown under.</summary>
public static class AccessNames
{
    public static string Of(AccessRole role) => role switch
    {
        AccessRole.User => "user",
        AccessRole.DataManager => "data-manager",
        AccessRole.Administrator => "administrator",
        // Stryker disable once String : the message is for the developer; the exception type is the behaviour.
        _ => throw new ArgumentOutOfRangeException(nameof(role), role, "Unknown role."),
    };

    public static string Of(UserStatus status) => status switch
    {
        UserStatus.Invited => "invited",
        UserStatus.Active => "active",
        UserStatus.Disabled => "disabled",
        // Stryker disable once String : the message is for the developer; the exception type is the behaviour.
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Unknown status."),
    };

    public static string Of(AccessRight right) => right switch
    {
        AccessRight.UseApp => "use-app",
        AccessRight.ManageUsers => "manage-users",
        AccessRight.ChangeSettings => "change-settings",
        AccessRight.RunDataUpdates => "run-data-updates",
        AccessRight.RunMaintenance => "run-maintenance",
        AccessRight.SeeAudit => "see-audit",
        AccessRight.HandleDeletedAccounts => "handle-deleted-accounts",
        // Stryker disable once String : the message is for the developer; the exception type is the behaviour.
        _ => throw new ArgumentOutOfRangeException(nameof(right), right, "Unknown right."),
    };

    public static AccessRole? ParseRole(string? name) => name switch
    {
        "user" => AccessRole.User,
        "data-manager" => AccessRole.DataManager,
        "administrator" => AccessRole.Administrator,
        _ => null,
    };

    public static UserStatus? ParseStatus(string? name) => name switch
    {
        "invited" => UserStatus.Invited,
        "active" => UserStatus.Active,
        "disabled" => UserStatus.Disabled,
        _ => null,
    };
}
