using Sonstellation.Application.Ports;
using Sonstellation.Domain.Access;
using Sonstellation.Domain.Admin;
using Sonstellation.Domain.Personal;

namespace Sonstellation.Application.Tests;

/// <summary>The user list in memory, with the behaviour the port promises (the Postgres store is tested against the same promises).</summary>
internal sealed class FakeAccessStore : IAccessStore
{
    public List<UserEntry> Entries { get; } = [];

    public List<AuditEntry> Audit { get; } = [];

    public List<string> Calls { get; } = [];

    /// <summary>Runs once inside the next <see cref="ActivateBySubjectAsync"/>, before it looks: a concurrent request or an administrator.</summary>
    public Action? BeforeActivate { get; set; }

    public UserEntry Add(
        string? email, UserStatus status, AccessRole role, string? issuer = null, string? subject = null, AccountState account = AccountState.None)
    {
        var entry = new UserEntry(Guid.NewGuid(), email, status, role, issuer, subject, account, null, null, DateTimeOffset.UnixEpoch, null);
        Entries.Add(entry);
        return entry;
    }

    public UserEntry Get(Guid id) => Entries.Single(e => e.Id == id);

    public Task<UserEntry?> FindForCallerAsync(OidcIdentity identity, bool includeUnboundSubject, CancellationToken cancellationToken)
    {
        Calls.Add($"find:{includeUnboundSubject}");
        return Task.FromResult(Entries.FirstOrDefault(e => e.Is(identity))
            ?? (includeUnboundSubject ? Entries.FirstOrDefault(e => Unbound(e, identity.Subject)) : null));
    }

    public Task<UserEntry?> ActivateBySubjectAsync(OidcIdentity identity, DateTimeOffset at, AuditEntry audit, CancellationToken cancellationToken)
    {
        Calls.Add("activate");
        var before = BeforeActivate;
        BeforeActivate = null;
        before?.Invoke();
        var index = Entries.FindIndex(e => Unbound(e, identity.Subject));
        if (index < 0) return Task.FromResult<UserEntry?>(null);
        Entries[index] = Entries[index] with { Status = UserStatus.Active, Issuer = identity.Issuer, ActivatedAt = at };
        Audit.Add(audit with { Target = AuditEntry.UserTarget(Entries[index].Id) });
        return Task.FromResult<UserEntry?>(Entries[index]);
    }

    public Task<UserEntry?> BindByAddressAsync(string address, OidcIdentity identity, DateTimeOffset at, AuditEntry audit, CancellationToken cancellationToken)
    {
        Calls.Add($"bind:{address}");
        var index = Entries.FindIndex(e => e.Status == UserStatus.Invited && e.Subject is null && e.Email == address);
        if (index < 0) return Task.FromResult<UserEntry?>(null);
        Entries[index] = Entries[index] with { Status = UserStatus.Active, Issuer = identity.Issuer, Subject = identity.Subject, ActivatedAt = at };
        Audit.Add(audit with { Target = AuditEntry.UserTarget(Entries[index].Id) });
        return Task.FromResult<UserEntry?>(Entries[index]);
    }

    public Exception? ListFails { get; set; }

    public Task<IReadOnlyList<UserEntry>> ListAsync(CancellationToken cancellationToken) =>
        ListFails is null ? Task.FromResult<IReadOnlyList<UserEntry>>([.. Entries]) : Task.FromException<IReadOnlyList<UserEntry>>(ListFails);

    public Task<UserEntry?> GetAsync(Guid id, CancellationToken cancellationToken) => Task.FromResult(Entries.FirstOrDefault(e => e.Id == id));

    public Task<UserEntry?> AddAsync(UserEntry entry, AuditEntry audit, CancellationToken cancellationToken)
    {
        if (Entries.Any(e => e.Email == entry.Email)) return Task.FromResult<UserEntry?>(null);
        Entries.Add(entry);
        Audit.Add(audit);
        return Task.FromResult<UserEntry?>(entry);
    }

    public Task<EntryChangeResult> ChangeAsync(Guid id, bool remove, Func<UserEntry, int, EntryChangePlan> decide, CancellationToken cancellationToken)
    {
        var index = Entries.FindIndex(e => e.Id == id);
        if (index < 0) return Task.FromResult(new EntryChangeResult(EntryChangeOutcome.NotFound, null));
        var entry = Entries[index];
        var plan = decide(entry, OtherAdministrators(entry));
        if (plan.Outcome != EntryChangeOutcome.Changed) return Task.FromResult(new EntryChangeResult(plan.Outcome, entry));
        if (remove) Entries.RemoveAt(index);
        else Entries[index] = entry = entry with { Status = plan.Status, Role = plan.Role };
        if (plan.Audit is not null) Audit.Add(plan.Audit);
        return Task.FromResult(new EntryChangeResult(EntryChangeOutcome.Changed, entry));
    }

    public Task<GuardVerdict> RemoveOwnAsync(OidcIdentity identity, CancellationToken cancellationToken)
    {
        Calls.Add("remove-own");
        var verdict = Leaving(identity);
        if (verdict == GuardVerdict.Allowed) Entries.RemoveAll(e => e.Is(identity));
        return Task.FromResult(verdict);
    }

    public Task<GuardVerdict> CheckLeavingAsync(OidcIdentity identity, CancellationToken cancellationToken) => Task.FromResult(Leaving(identity));

    public Task<bool> MarkAccountPendingAsync(Guid id, AuditEntry audit, CancellationToken cancellationToken)
    {
        var index = Entries.FindIndex(e => e.Id == id && e.Status == UserStatus.Invited);
        if (index < 0) return Task.FromResult(false);
        Entries[index] = Entries[index] with { Account = AccountState.Pending, AccountError = null };
        Audit.Add(audit);
        return Task.FromResult(true);
    }

    /// <summary>Runs once inside the next <see cref="RecordAccountAsync"/>, before it looks.</summary>
    public Action? BeforeRecordAccount { get; set; }

    public Task<AccountRecorded> RecordAccountAsync(Guid id, string subject, AccountState state, CancellationToken cancellationToken)
    {
        var before = BeforeRecordAccount;
        BeforeRecordAccount = null;
        before?.Invoke();
        var index = Entries.FindIndex(e => e.Id == id && e.Status == UserStatus.Invited);
        if (index < 0) return Task.FromResult(AccountRecorded.InvitationGone);
        if (Entries.Any(e => e.Id != id && e.Subject == subject)) return Task.FromResult(AccountRecorded.AlreadyListed);
        Entries[index] = Entries[index] with { Subject = subject, Account = state, AccountError = null };
        return Task.FromResult(AccountRecorded.Recorded);
    }

    public Task RecordAccountFailureAsync(Guid id, string errorCode, CancellationToken cancellationToken)
    {
        var index = Entries.FindIndex(e => e.Id == id && e.Status == UserStatus.Invited);
        if (index >= 0) Entries[index] = Entries[index] with { Account = AccountState.Failed, AccountError = errorCode };
        return Task.CompletedTask;
    }

    public Task<AddressRecorded> RecordAddressAsync(Guid id, string address, string recordedBy, DateTimeOffset at, CancellationToken cancellationToken)
    {
        Calls.Add($"address:{id:D}");
        var index = Entries.FindIndex(e => e.Id == id);
        if (index < 0) return Task.FromResult(AddressRecorded.Gone);
        var entry = Entries[index];
        var holder = Entries.FirstOrDefault(e => e.Id != id && e.Email == address);
        var verdict = ListAddressRecord.Decide(entry.Email is not null, entry.Subject,
            holder is null ? null : new AddressHolder(holder.Status, holder.Issuer is not null, holder.Subject));
        if (verdict == AddressVerdict.Unchanged) return Task.FromResult(AddressRecorded.Unchanged);
        if (verdict == AddressVerdict.Conflict) return Task.FromResult(AddressRecorded.Conflict);
        if (holder is not null) Entries.Remove(holder);
        Entries[Entries.FindIndex(e => e.Id == id)] = entry with { Email = address };
        return Task.FromResult(holder is null ? AddressRecorded.Recorded : AddressRecorded.InvitationReplaced);
    }

    public async Task<bool> FoldDuplicateInvitationAsync(
        Guid invitationId, string subject, string address, string foldedBy, DateTimeOffset at, CancellationToken cancellationToken)
    {
        Calls.Add($"fold:{invitationId:D}");
        if (Entries.FirstOrDefault(e => e.Id != invitationId && e.Subject == subject) is not { } listed) return false;
        Entries.RemoveAll(e => e.Id == invitationId && e is { Status: UserStatus.Invited, Issuer: null });
        await RecordAddressAsync(listed.Id, address, foldedBy, at, cancellationToken);
        return true;
    }

    public Task<UserEntry> EnsureListedAsync(
        string? email, string subject, AccessRole role, string listedBy, Guid newId, DateTimeOffset at, CancellationToken cancellationToken)
    {
        var index = Entries.FindIndex(e => e.Subject == subject || (email is not null && e.Email == email));
        if (index < 0)
        {
            Entries.Add(new UserEntry(newId, email, UserStatus.Invited, role, null, subject, AccountState.Created, null, listedBy, at, null));
            return Task.FromResult(Entries[^1]);
        }

        var entry = Entries[index];
        Entries[index] = entry with { Role = (AccessRole)Math.Max((int)entry.Role, (int)role), Subject = entry.Subject ?? subject, Email = entry.Email ?? email };
        return Task.FromResult(Entries[index]);
    }

    private static bool Unbound(UserEntry entry, string subject) => entry is { Status: UserStatus.Invited, Issuer: null } && entry.Subject == subject;

    private int OtherAdministrators(UserEntry entry) =>
        Entries.Count(e => e.Id != entry.Id && e is { Status: UserStatus.Active, Role: AccessRole.Administrator });

    private GuardVerdict Leaving(OidcIdentity identity) =>
        Entries.FirstOrDefault(e => e.Is(identity)) is { } own ? AccessGuard.CheckLeaving(own.Status, own.Role, OtherAdministrators(own)) : GuardVerdict.Allowed;
}
