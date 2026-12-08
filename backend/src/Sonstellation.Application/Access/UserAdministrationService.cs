using System.Text.Json;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Access;
using Sonstellation.Domain.Admin;
using Sonstellation.Domain.Ops;
using Sonstellation.Domain.Personal;

namespace Sonstellation.Application.Access;

/// <summary>An entry as the screen "Users and rights" shows it: with what the guards would refuse, so the screen can leave those actions out.</summary>
public sealed record ListedUser(UserEntry Entry, bool IsYou, bool IsLastAdministrator);

public sealed record UserListView(IReadOnlyList<ListedUser> Users, IdentityProviderKind Provider);

public abstract record InviteResult
{
    private InviteResult() { }

    public sealed record Invalid(string Field, string Code) : InviteResult;

    public sealed record AlreadyListed : InviteResult;

    /// <summary>
    /// <paramref name="TemporaryPassword"/> is set only where the installation creates the sign-in account. It is returned to the inviting
    /// administrator once and exists nowhere else in clear text: the worker gets it encrypted, and it is wiped when its job ends.
    /// </summary>
    public sealed record Invited(UserEntry Entry, string? TemporaryPassword) : InviteResult;
}

public abstract record ReissueResult
{
    private ReissueResult() { }

    public sealed record NotFound : ReissueResult;

    /// <summary>The entry is no invitation any more, or this installation creates no accounts.</summary>
    public sealed record NotApplicable : ReissueResult;

    public sealed record Reissued(UserEntry Entry, string TemporaryPassword) : ReissueResult;
}

/// <summary>The public payload of an invite-account job: which entry it is for. No address, no secret.</summary>
public sealed record InviteJobPayload(Guid EntryId)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    public static InviteJobPayload? FromJson(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<InviteJobPayload>(json, Json) is { } payload && payload.EntryId != Guid.Empty ? payload : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

/// <summary>The secret payload of an invite-account job; only ever stored encrypted (ADR 0018 §5) and wiped when the job ends.</summary>
public sealed record InviteSecret(string Email, string TemporaryPassword)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    public static InviteSecret FromJson(string json) =>
        JsonSerializer.Deserialize<InviteSecret>(json, Json) is { Email.Length: > 0, TemporaryPassword.Length: > 0 } secret ? secret
            : throw new JobFailedException(JobErrorCodes.ConfigurationMissing, "The invitation payload is incomplete.");

    /// <summary>Never print the password.</summary>
    public override string ToString() => "InviteSecret { *** }";
}

/// <summary>
/// The screen "Users and rights" (D-60): list, invite, change a role, disable and enable, remove. Every use case asks for the right
/// <see cref="AccessRight.ManageUsers"/> first; every change is decided by rule access-guard-v1 under the list's lock and audited in the
/// same transaction (who, when, old → new; the entry's id, never the address, never a password).
/// </summary>
public sealed class UserAdministrationService(
    IAccessStore store, ICallerAccess access, ICurrentUser user, AccessSettings settings, IJobQueue queue, IJobPayloadProtector protector,
    ISecretGenerator secrets, TimeProvider time, IIdGenerator ids)
{
    /// <summary>Data Protection purpose of an invitation's payload (ADR 0018 §5).</summary>
    public const string InvitePurpose = "access.invite";

    public static class Fields
    {
        public const string Email = "email";
        public const string Role = "role";
    }

    public async Task<UserListView> ListAsync(CancellationToken cancellationToken)
    {
        await access.RequireAsync(AccessRight.ManageUsers, cancellationToken).ConfigureAwait(false);
        // Rule first-admin-run-v1's lifetime also holds for an invitation: a temporary password does not wait in the queue past its hour.
        // The screen asks for the list while it is open, so this is where it is enforced when no worker comes.
        await queue.WipeWaitingSecretsAsync(time.GetUtcNow() - FirstAdminRun.PayloadLifetime, cancellationToken).ConfigureAwait(false);
        var entries = await store.ListAsync(cancellationToken).ConfigureAwait(false);
        var me = Identity();
        var administrators = entries.Count(IsActiveAdministrator);
        return new UserListView(
            [.. entries.Select(e => new ListedUser(e, e.Is(me), IsActiveAdministrator(e) && administrators == 1))], settings.Provider);
    }

    public async Task<InviteResult> InviteAsync(string? email, string? role, CancellationToken cancellationToken)
    {
        var actor = await access.RequireAsync(AccessRight.ManageUsers, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(email)) return new InviteResult.Invalid(Fields.Email, "required");
        if (ListAddress.Normalise(email) is not { } address) return new InviteResult.Invalid(Fields.Email, "invalid");
        if (AccessNames.ParseRole(role) is not { } chosen) return new InviteResult.Invalid(Fields.Role, "invalid");

        var creates = IdentityProviders.CreatesAccounts(settings.Provider);
        var at = time.GetUtcNow();
        var entry = new UserEntry(ids.NewId(), address, UserStatus.Invited, chosen, null, null, creates ? AccountState.Pending : AccountState.None, null,
            actor.Display, at, null);
        var audit = AuditEntry.UserList(ids.NewId(), at, actor, AuditAction.UserInvited, entry.Id, null, AccessNames.Of(chosen));
        if (await store.AddAsync(entry, audit, cancellationToken).ConfigureAwait(false) is not { } added) return new InviteResult.AlreadyListed();
        if (!creates) return new InviteResult.Invited(added, null);

        // The entry is on the list; if the job cannot be queued now, "new temporary password" queues another.
        var password = await EnqueueAccountAsync(added, address, actor, cancellationToken).ConfigureAwait(false);
        return new InviteResult.Invited(added, password);
    }

    /// <summary>A new temporary password for an invitation: the old one was lost, or the worker could not create the account.</summary>
    public async Task<ReissueResult> ReissueAsync(Guid id, CancellationToken cancellationToken)
    {
        var actor = await access.RequireAsync(AccessRight.ManageUsers, cancellationToken).ConfigureAwait(false);
        if (await store.GetAsync(id, cancellationToken).ConfigureAwait(false) is not { } entry) return new ReissueResult.NotFound();
        // A linked account keeps the password its owner chose: there is none to issue (see InviteAccountJobRunner).
        if (!IdentityProviders.CreatesAccounts(settings.Provider) || entry.Status != UserStatus.Invited || entry.Email is null
            || entry.Account == AccountState.Linked)
        {
            return new ReissueResult.NotApplicable();
        }

        var audit = AuditEntry.UserList(ids.NewId(), time.GetUtcNow(), actor, AuditAction.UserPasswordReissued, entry.Id, null, null);
        // Under the row's own check: an invitation that was bound or removed a moment ago gets no new password.
        if (!await store.MarkAccountPendingAsync(id, audit, cancellationToken).ConfigureAwait(false)) return new ReissueResult.NotApplicable();
        var password = await EnqueueAccountAsync(entry, entry.Email, actor, cancellationToken).ConfigureAwait(false);
        return new ReissueResult.Reissued(entry with { Account = AccountState.Pending, AccountError = null }, password);
    }

    public Task<EntryChangeResult> SetRoleAsync(Guid id, AccessRole role, CancellationToken cancellationToken) =>
        ChangeAsync(id, AccessChange.SetRole, role, cancellationToken);

    public Task<EntryChangeResult> DisableAsync(Guid id, CancellationToken cancellationToken) => ChangeAsync(id, AccessChange.Disable, null, cancellationToken);

    public Task<EntryChangeResult> EnableAsync(Guid id, CancellationToken cancellationToken) => ChangeAsync(id, AccessChange.Enable, null, cancellationToken);

    public Task<EntryChangeResult> RemoveAsync(Guid id, CancellationToken cancellationToken) => ChangeAsync(id, AccessChange.Remove, null, cancellationToken);

    private async Task<EntryChangeResult> ChangeAsync(Guid id, AccessChange change, AccessRole? newRole, CancellationToken cancellationToken)
    {
        var actor = await access.RequireAsync(AccessRight.ManageUsers, cancellationToken).ConfigureAwait(false);
        var me = Identity();
        return await store.ChangeAsync(id, change == AccessChange.Remove, (entry, otherAdministrators) =>
        {
            // The guards first, on the row as it is under the lock: nobody's own access, never the last active administrator.
            switch (AccessGuard.Check(entry.Is(me), entry.Status, entry.Role, change, newRole, otherAdministrators))
            {
                case GuardVerdict.OwnAccess:
                    return EntryChangePlan.Refused(EntryChangeOutcome.OwnAccess, entry);
                case GuardVerdict.LastAdministrator:
                    return EntryChangePlan.Refused(EntryChangeOutcome.LastAdministrator, entry);
                default:
                    break;
            }

            var at = time.GetUtcNow();
            AuditEntry Audit(AuditAction action, string? old, string? @new) => AuditEntry.UserList(ids.NewId(), at, actor, action, entry.Id, old, @new);
            switch (change)
            {
                case AccessChange.SetRole when newRole is { } role:
                    return role == entry.Role
                        ? EntryChangePlan.Refused(EntryChangeOutcome.Unchanged, entry)
                        : new EntryChangePlan(EntryChangeOutcome.Changed, entry.Status, role,
                            Audit(AuditAction.UserRoleChanged, AccessNames.Of(entry.Role), AccessNames.Of(role)));
                case AccessChange.Disable:
                    return Move(entry, UserListEvent.Disable, UserStatus.Disabled, Audit(AuditAction.UserDisabled, AccessNames.Of(entry.Status),
                        AccessNames.Of(UserStatus.Disabled)));
                case AccessChange.Enable:
                    return Move(entry, UserListEvent.Enable, UserStatus.Active, Audit(AuditAction.UserEnabled, AccessNames.Of(entry.Status),
                        AccessNames.Of(UserStatus.Active)));
                case AccessChange.Remove:
                    return new EntryChangePlan(EntryChangeOutcome.Changed, entry.Status, entry.Role,
                        Audit(AuditAction.UserRemoved, $"{AccessNames.Of(entry.Role)}, {AccessNames.Of(entry.Status)}", null));
                default:
                    return EntryChangePlan.Refused(EntryChangeOutcome.NotApplicable, entry);
            }
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Rule user-list-v1: the move when the list goes that way, "unchanged" when it is there already, else not applicable.</summary>
    private static EntryChangePlan Move(UserEntry entry, UserListEvent what, UserStatus target, AuditEntry audit)
    {
        if (entry.Status == target) return EntryChangePlan.Refused(EntryChangeOutcome.Unchanged, entry);
        return UserList.Next(entry.Status, what) is { } next
            ? new EntryChangePlan(EntryChangeOutcome.Changed, next, entry.Role, audit)
            : EntryChangePlan.Refused(EntryChangeOutcome.NotApplicable, entry);
    }

    private async Task<string> EnqueueAccountAsync(UserEntry entry, string address, Actor actor, CancellationToken cancellationToken)
    {
        var password = TemporaryPassword.From(secrets.NewBytes(TemporaryPassword.EntropyBytes));
        var secret = protector.Protect(InvitePurpose, new InviteSecret(address, password).ToJson());
        await queue.EnqueueControlAsync(new NewJob(new JobPlan(0, JobKind.InviteAccount, null), new InviteJobPayload(entry.Id).ToJson(), secret),
            actor.Display, null, cancellationToken).ConfigureAwait(false);
        return password;
    }

    private static bool IsActiveAdministrator(UserEntry entry) => entry.Status == UserStatus.Active && entry.Role == AccessRole.Administrator;

    private OidcIdentity? Identity() => user.IsAuthenticated ? OidcIdentity.From(user.Issuer, user.Subject) : null;
}
