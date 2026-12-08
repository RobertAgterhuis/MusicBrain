using System.Text;
using Sonstellation.Application.Access;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Access;
using Sonstellation.Domain.Admin;
using Sonstellation.Domain.Ops;

namespace Sonstellation.Application.Tests;

/// <summary>
/// The screen "Users and rights" (D-60): only with the right to manage users, the guards decide under the list's lock, every change is
/// audited by entry id without an address or a password, and a temporary password exists in clear text only in the answer to the inviter.
/// </summary>
public sealed class UserAdministrationServiceTests
{
    private const string Issuer = "https://kc.test/realms/s";
    private static readonly DateTimeOffset Now = new(2026, 12, 8, 9, 0, 0, TimeSpan.Zero);
    private readonly FakeAccessStore _store = new();
    private readonly Queue _queue = new();
    private readonly SetupServiceTests.Protector _protector = new();
    private readonly Caller _me = new("admin-sub");

    [Theory]
    [InlineData(AccessRole.User)]
    [InlineData(AccessRole.DataManager)]
    [InlineData(null)]
    public async Task Every_use_case_needs_the_right_to_manage_users(AccessRole? role)
    {
        var target = _store.Add("a@example.org", UserStatus.Active, AccessRole.User, Issuer, "a");
        var s = Service(role: role);

        await Assert.ThrowsAsync<AccessDeniedException>(() => s.ListAsync(default));
        await Assert.ThrowsAsync<AccessDeniedException>(() => s.InviteAsync("new@example.org", "user", default));
        await Assert.ThrowsAsync<AccessDeniedException>(() => s.ReissueAsync(target.Id, default));
        await Assert.ThrowsAsync<AccessDeniedException>(() => s.SetRoleAsync(target.Id, AccessRole.Administrator, default));
        await Assert.ThrowsAsync<AccessDeniedException>(() => s.DisableAsync(target.Id, default));
        await Assert.ThrowsAsync<AccessDeniedException>(() => s.EnableAsync(target.Id, default));
        await Assert.ThrowsAsync<AccessDeniedException>(() => s.RemoveAsync(target.Id, default));

        Assert.Equal([target], _store.Entries);
        Assert.Empty(_store.Audit);
        Assert.Empty(_queue.Enqueued);
        Assert.Equal(0, _queue.Wipes);
    }

    [Fact]
    public async Task The_list_marks_the_caller_and_the_last_active_administrator_and_wipes_passwords_that_waited_too_long()
    {
        var me = _store.Add("me@example.org", UserStatus.Active, AccessRole.Administrator, Issuer, "admin-sub");
        _store.Add("off@example.org", UserStatus.Disabled, AccessRole.Administrator, Issuer, "off");
        _store.Add("u@example.org", UserStatus.Active, AccessRole.User, Issuer, "u");

        var view = await Service().ListAsync(default);

        Assert.Equal(IdentityProviderKind.Keycloak, view.Provider);
        Assert.Equal([(me.Id, true, true), (_store.Entries[1].Id, false, false), (_store.Entries[2].Id, false, false)],
            view.Users.Select(u => (u.Entry.Id, u.IsYou, u.IsLastAdministrator)));
        Assert.Equal(Now - FirstAdminRun.PayloadLifetime, _queue.WipedBefore);

        _store.Add("two@example.org", UserStatus.Active, AccessRole.Administrator, Issuer, "two");
        Assert.DoesNotContain((await Service().ListAsync(default)).Users, u => u.IsLastAdministrator);
    }

    [Fact]
    public async Task An_invitation_lists_the_normalised_address_queues_the_account_and_shows_the_temporary_password_once()
    {
        var result = Assert.IsType<InviteResult.Invited>(await Service().InviteAsync("  New.Person@Example.ORG ", "data-manager", default));

        var entry = Assert.Single(_store.Entries);
        Assert.Equal(entry, result.Entry);
        Assert.Equal(("new.person@example.org", UserStatus.Invited, AccessRole.DataManager, (string?)null, (string?)null, AccountState.Pending, "Admin", Now),
            (entry.Email, entry.Status, entry.Role, entry.Issuer, entry.Subject, entry.Account, entry.InvitedBy, entry.CreatedAt));
        Assert.Equal("23456-789AB-CDEFG-HJKLM", result.TemporaryPassword);

        var audit = Assert.Single(_store.Audit);
        Assert.Equal((AuditAction.UserInvited, $"user:{entry.Id}", "admin-sub", (string?)null, "data-manager"),
            (audit.Action, audit.Target, audit.Actor.Subject, audit.OldValue, audit.NewValue));

        // The job names the entry and nothing else; the address and the password travel encrypted, under the invitation's own purpose.
        var (job, by, jobAudit) = Assert.Single(_queue.Enqueued);
        Assert.Equal((JobKind.InviteAccount, $$"""{"entryId":"{{entry.Id}}"}""", "Admin", (AuditEntry?)null), (job.Plan.Kind, job.Payload, by, jobAudit));
        Assert.DoesNotContain("example", job.Payload, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Encoding.UTF8.GetBytes(result.TemporaryPassword!), job.EncryptedPayload!);
        Assert.Equal(new InviteSecret("new.person@example.org", "23456-789AB-CDEFG-HJKLM"),
            InviteSecret.FromJson(_protector.Unprotect(UserAdministrationService.InvitePurpose, job.EncryptedPayload!)));
        Assert.DoesNotContain("23456", new InviteSecret("a@example.org", "23456-789AB-CDEFG-HJKLM").ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Where_the_provider_has_its_own_sign_up_the_entry_is_the_invitation_no_account_no_password()
    {
        var result = Assert.IsType<InviteResult.Invited>(
            await Service(new AccessSettings(IdentityProviderKind.EntraExternalId, false)).InviteAsync("a@example.org", "user", default));

        Assert.Null(result.TemporaryPassword);
        Assert.Equal(AccountState.None, Assert.Single(_store.Entries).Account);
        Assert.Empty(_queue.Enqueued);
    }

    [Theory]
    [InlineData(null, "user", "email", "required")]
    [InlineData("  ", "user", "email", "required")]
    [InlineData("not-an-address", "user", "email", "invalid")]
    [InlineData("a@example.org", "owner", "role", "invalid")]
    [InlineData("a@example.org", null, "role", "invalid")]
    public async Task An_invitation_with_a_bad_address_or_role_changes_nothing(string? email, string? role, string field, string code)
    {
        Assert.Equal(new InviteResult.Invalid(field, code), await Service().InviteAsync(email, role, default));
        Assert.Empty(_store.Entries);
        Assert.Empty(_queue.Enqueued);
    }

    [Fact]
    public async Task An_address_that_is_on_the_list_is_not_invited_again_in_any_spelling()
    {
        _store.Add("a@example.org", UserStatus.Disabled, AccessRole.User, Issuer, "a");

        Assert.IsType<InviteResult.AlreadyListed>(await Service().InviteAsync("A@EXAMPLE.org", "administrator", default));
        Assert.Single(_store.Entries);
        Assert.Empty(_store.Audit);
        Assert.Empty(_queue.Enqueued);
    }

    [Fact]
    public async Task A_new_temporary_password_is_only_for_an_invitation_and_is_audited_without_it()
    {
        var invited = _store.Add("a@example.org", UserStatus.Invited, AccessRole.User, null, "kc-1", AccountState.Failed);
        var active = _store.Add("b@example.org", UserStatus.Active, AccessRole.User, Issuer, "b");
        var adopted = _store.Add(null, UserStatus.Invited, AccessRole.User);
        var linked = _store.Add("c@example.org", UserStatus.Invited, AccessRole.User, null, "kc-3", AccountState.Linked);

        var reissued = Assert.IsType<ReissueResult.Reissued>(await Service().ReissueAsync(invited.Id, default));

        Assert.Equal("23456-789AB-CDEFG-HJKLM", reissued.TemporaryPassword);
        Assert.Equal(AccountState.Pending, _store.Get(invited.Id).Account);
        var audit = Assert.Single(_store.Audit);
        Assert.Equal((AuditAction.UserPasswordReissued, $"user:{invited.Id}", (string?)null, (string?)null), (audit.Action, audit.Target, audit.OldValue, audit.NewValue));
        Assert.Equal(JobKind.InviteAccount, Assert.Single(_queue.Enqueued).Job.Plan.Kind);

        Assert.IsType<ReissueResult.NotApplicable>(await Service().ReissueAsync(active.Id, default));
        Assert.IsType<ReissueResult.NotApplicable>(await Service().ReissueAsync(adopted.Id, default));
        Assert.IsType<ReissueResult.NotApplicable>(await Service().ReissueAsync(linked.Id, default)); // its owner's password is not ours to replace
        Assert.IsType<ReissueResult.NotFound>(await Service().ReissueAsync(Guid.NewGuid(), default));
        Assert.IsType<ReissueResult.NotApplicable>(
            await Service(new AccessSettings(IdentityProviderKind.EntraExternalId, false)).ReissueAsync(invited.Id, default));
        Assert.Single(_queue.Enqueued);
        Assert.Single(_store.Audit);
    }

    [Fact]
    public async Task A_role_change_is_stored_and_audited_old_to_new_and_the_same_role_writes_nothing()
    {
        var target = _store.Add("a@example.org", UserStatus.Active, AccessRole.User, Issuer, "a");

        var changed = await Service().SetRoleAsync(target.Id, AccessRole.DataManager, default);

        Assert.Equal((EntryChangeOutcome.Changed, AccessRole.DataManager), (changed.Outcome, _store.Get(target.Id).Role));
        var audit = Assert.Single(_store.Audit);
        Assert.Equal((AuditAction.UserRoleChanged, $"user:{target.Id}", "user", "data-manager", "admin-sub", Now),
            (audit.Action, audit.Target, audit.OldValue, audit.NewValue, audit.Actor.Subject, audit.At));

        Assert.Equal(EntryChangeOutcome.Unchanged, (await Service().SetRoleAsync(target.Id, AccessRole.DataManager, default)).Outcome);
        Assert.Single(_store.Audit);
        Assert.Equal(EntryChangeOutcome.NotFound, (await Service().SetRoleAsync(Guid.NewGuid(), AccessRole.User, default)).Outcome);
    }

    [Fact]
    public async Task Disable_and_enable_follow_the_list_and_are_audited()
    {
        var active = _store.Add("a@example.org", UserStatus.Active, AccessRole.User, Issuer, "a");
        var invited = _store.Add("b@example.org", UserStatus.Invited, AccessRole.User);

        Assert.Equal(EntryChangeOutcome.NotApplicable, (await Service().EnableAsync(invited.Id, default)).Outcome);
        Assert.Equal(EntryChangeOutcome.Unchanged, (await Service().EnableAsync(active.Id, default)).Outcome);
        Assert.Empty(_store.Audit);

        Assert.Equal(EntryChangeOutcome.Changed, (await Service().DisableAsync(active.Id, default)).Outcome);
        Assert.Equal(EntryChangeOutcome.Unchanged, (await Service().DisableAsync(active.Id, default)).Outcome);
        Assert.Equal(UserStatus.Disabled, _store.Get(active.Id).Status);
        Assert.Equal(EntryChangeOutcome.Changed, (await Service().EnableAsync(active.Id, default)).Outcome);
        Assert.Equal(UserStatus.Active, _store.Get(active.Id).Status);

        // Rule user-list-v1: an invitation is removed, not disabled.
        Assert.Equal(EntryChangeOutcome.NotApplicable, (await Service().DisableAsync(invited.Id, default)).Outcome);
        Assert.Equal(UserStatus.Invited, _store.Get(invited.Id).Status);

        Assert.Equal([(AuditAction.UserDisabled, "active", "disabled"), (AuditAction.UserEnabled, "disabled", "active")],
            _store.Audit.Select(a => (a.Action, a.OldValue!, a.NewValue!)));
    }

    [Fact]
    public async Task Removing_takes_the_entry_away_and_the_audit_keeps_its_role_and_status_but_no_address()
    {
        var target = _store.Add("a@example.org", UserStatus.Active, AccessRole.DataManager, Issuer, "a");

        Assert.Equal(EntryChangeOutcome.Changed, (await Service().RemoveAsync(target.Id, default)).Outcome);

        Assert.Empty(_store.Entries);
        var audit = Assert.Single(_store.Audit);
        Assert.Equal((AuditAction.UserRemoved, $"user:{target.Id}", "data-manager, active", (string?)null), (audit.Action, audit.Target, audit.OldValue, audit.NewValue));
        Assert.DoesNotContain("example", audit.Target + audit.OldValue, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Nobody_changes_their_own_role_or_status_or_removes_themselves()
    {
        var me = _store.Add("me@example.org", UserStatus.Active, AccessRole.Administrator, Issuer, "admin-sub");
        _store.Add("two@example.org", UserStatus.Active, AccessRole.Administrator, Issuer, "two");
        var s = Service();

        Assert.Equal(EntryChangeOutcome.OwnAccess, (await s.SetRoleAsync(me.Id, AccessRole.User, default)).Outcome);
        Assert.Equal(EntryChangeOutcome.OwnAccess, (await s.DisableAsync(me.Id, default)).Outcome);
        Assert.Equal(EntryChangeOutcome.OwnAccess, (await s.RemoveAsync(me.Id, default)).Outcome);

        Assert.Equal(me, _store.Get(me.Id));
        Assert.Empty(_store.Audit);
    }

    [Fact]
    public async Task The_last_active_administrator_is_never_demoted_disabled_or_removed_not_even_by_the_break_glass_account()
    {
        var last = _store.Add("last@example.org", UserStatus.Active, AccessRole.Administrator, Issuer, "last");
        _store.Add("off@example.org", UserStatus.Disabled, AccessRole.Administrator, Issuer, "off");
        _store.Add("invited@example.org", UserStatus.Invited, AccessRole.Administrator);
        var breakGlass = Service(); // the caller has no entry of their own

        Assert.Equal(EntryChangeOutcome.LastAdministrator, (await breakGlass.SetRoleAsync(last.Id, AccessRole.DataManager, default)).Outcome);
        Assert.Equal(EntryChangeOutcome.LastAdministrator, (await breakGlass.DisableAsync(last.Id, default)).Outcome);
        Assert.Equal(EntryChangeOutcome.LastAdministrator, (await breakGlass.RemoveAsync(last.Id, default)).Outcome);
        Assert.Equal(last, _store.Get(last.Id));
        Assert.Empty(_store.Audit);

        // With a second active administrator the first can go.
        _store.Add("two@example.org", UserStatus.Active, AccessRole.Administrator, Issuer, "two");
        Assert.Equal(EntryChangeOutcome.Changed, (await breakGlass.SetRoleAsync(last.Id, AccessRole.User, default)).Outcome);
    }

    private UserAdministrationService Service(AccessSettings? settings = null, AccessRole? role = AccessRole.Administrator) =>
        new(_store, TestAccess.Of(_me, role), _me, settings ?? AccessSettings.Default, _queue, _protector, new Counting(), new FixedTime(Now), new Ids());

    private sealed record Caller(string Subject) : ICurrentUser
    {
        public bool IsAuthenticated => true;

        public string? Issuer => UserAdministrationServiceTests.Issuer;

        public string? Name => "Admin";

        string? ICurrentUser.Subject => Subject;
    }

    /// <summary>Bytes 0, 1, 2, …: the temporary password of the domain test.</summary>
    private sealed class Counting : ISecretGenerator
    {
        public byte[] NewBytes(int count) => [.. Enumerable.Range(0, count).Select(i => (byte)i)];
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class Ids : IIdGenerator
    {
        public Guid NewId() => Guid.NewGuid();
    }

    private sealed class Queue : IJobQueue
    {
        public List<(NewJob Job, string RequestedBy, AuditEntry? Audit)> Enqueued { get; } = [];

        public int Wipes { get; private set; }

        public DateTimeOffset? WipedBefore { get; private set; }

        public Task<Guid?> EnqueueControlAsync(NewJob job, string requestedBy, AuditEntry? audit, CancellationToken cancellationToken)
        {
            Enqueued.Add((job, requestedBy, audit));
            return Task.FromResult<Guid?>(Guid.NewGuid());
        }

        public Task<int> WipeWaitingSecretsAsync(DateTimeOffset queuedBefore, CancellationToken cancellationToken)
        {
            Wipes++;
            WipedBefore = queuedBefore;
            return Task.FromResult(0);
        }

        public Task<Guid?> EnqueueChainAsync(IReadOnlyList<NewJob> jobs, string requestedBy, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IJobLease?> ClaimAsync(string workerId, TimeSpan lease, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IJobLease?> ClaimInLaneAsync(string workerId, TimeSpan lease, JobLane lane, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<JobRecord>> ListUnfinishedAsync(JobLane lane, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<JobRecord>> ListRecentInLaneAsync(int chains, JobLane lane, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<JobRecord?> GetLatestAsync(JobKind kind, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<int> ApplyCancelRequestsAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<CancelRequest> RequestCancelAsync(Guid jobId, AuditEntry audit, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<int> PruneFinishedAsync(DateTimeOffset olderThan, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<JobRecord?> GetAsync(Guid jobId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<JobRecord>> ListRecentAsync(int chains, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<JobRecord>> GetChainAsync(Guid chainId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<JobLogLine>> GetLogAsync(Guid jobId, int lines, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
