using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Access;
using Sonstellation.Domain.Admin;
using Sonstellation.Domain.Personal;
using Sonstellation.Infrastructure.Access;
using Sonstellation.Infrastructure.Admin;
using Sonstellation.Infrastructure.Ops;
using Sonstellation.Infrastructure.Personal;

namespace Sonstellation.Integration.Tests;

/// <summary>
/// The user list on a real PostgreSQL (D-60, ADR 0021): the promises of <see cref="IAccessStore"/> as the in-memory fake of the application
/// tests keeps them, the audit row in the same transaction, and what the database keeps by itself whoever writes (trigger
/// <c>access.user_entry_guard</c>, the check constraints).
/// </summary>
[Trait("Category", "Docker")]
public sealed class AccessStoreTests(CatalogDatabase database) : IClassFixture<CatalogDatabase>, IAsyncLifetime
{
    private const string Issuer = "https://id.example/realms/sonstellation";
    private static readonly DateTimeOffset At = new(2026, 12, 8, 10, 0, 0, TimeSpan.Zero);
    private static readonly Actor Admin = new("admin-sub", "an administrator");

    private PostgresAccessStore Store => new(database.Services.GetRequiredService<NpgsqlDataSource>());

    public async Task InitializeAsync()
    {
        await using var scope = database.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<AdminDbContext>().Database.MigrateAsync();
        await ExecuteAsync("ALTER TABLE access.user_entry DISABLE TRIGGER user_entry_guard; DELETE FROM access.user_entry; ALTER TABLE access.user_entry ENABLE TRIGGER user_entry_guard; DELETE FROM admin.audit;");
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task An_invitation_is_added_once_per_address_with_its_audit_row()
    {
        var entry = Invitation("ann@example.org", AccessRole.DataManager);

        Assert.Equal(entry, await Store.AddAsync(entry, Audit(AuditAction.UserInvited, entry.Id, null, "data-manager"), default));
        Assert.Null(await Store.AddAsync(Invitation("ann@example.org", AccessRole.User), Audit(AuditAction.UserInvited, Guid.NewGuid(), null, "user"), default));

        Assert.Equal(entry, await Store.GetAsync(entry.Id, default));
        Assert.Equal([$"UserInvited|user:{entry.Id}||data-manager"], await AuditAsync());
    }

    [Fact]
    public async Task A_first_sign_in_by_subject_activates_the_invitation_once_and_takes_the_issuer()
    {
        var entry = await Store.EnsureListedAsync("ann@example.org", "kc-ann", AccessRole.User, "setup", Guid.NewGuid(), At, default);
        var ann = Identities.Of(Issuer, "kc-ann");
        Assert.Equal(entry.Id, (await Store.FindForCallerAsync(ann, includeUnboundSubject: true, default))!.Id);
        Assert.Null(await Store.FindForCallerAsync(ann, includeUnboundSubject: false, default)); // a provider that binds by address never matches a bare subject

        // Two first requests at once: one binds, the other finds nothing left to bind.
        var both = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ =>
            Store.ActivateBySubjectAsync(ann, At.AddMinutes(1), Audit(AuditAction.UserFirstSignIn, Guid.Empty, "invited", "active"), default)));

        var bound = Assert.Single(both, b => b is not null)!;
        Assert.Equal((entry.Id, UserStatus.Active, Issuer, "kc-ann", At.AddMinutes(1)), (bound.Id, bound.Status, bound.Issuer!, bound.Subject!, bound.ActivatedAt!.Value));
        Assert.Equal([$"UserFirstSignIn|user:{entry.Id}|invited|active"], await AuditAsync()); // one row, aimed at the entry it turned out to be
        Assert.Equal(bound, await Store.FindForCallerAsync(ann, includeUnboundSubject: false, default));
        // The same subject from another issuer is somebody else.
        Assert.Null(await Store.FindForCallerAsync(Identities.Of("https://other.example", "kc-ann"), includeUnboundSubject: true, default));
    }

    [Fact]
    public async Task A_first_sign_in_by_address_binds_only_an_invitation_that_holds_no_subject_yet()
    {
        var open = Invitation("ann@example.org", AccessRole.User, AccountState.None);
        await Store.AddAsync(open, Audit(AuditAction.UserInvited, open.Id, null, "user"), default);
        await Store.EnsureListedAsync("bob@example.org", "kc-bob", AccessRole.User, "setup", Guid.NewGuid(), At, default);

        // An invitation the worker already tied to an account is that account's: an address claim does not take it.
        Assert.Null(await Store.BindByAddressAsync("bob@example.org", Identities.Of(Issuer, "somebody-else"), At, Audit(AuditAction.UserFirstSignIn, Guid.Empty, "invited", "active"), default));
        Assert.Null(await Store.BindByAddressAsync("nobody@example.org", Identities.Of(Issuer, "s-1"), At, Audit(AuditAction.UserFirstSignIn, Guid.Empty, "invited", "active"), default));

        var bound = await Store.BindByAddressAsync("ann@example.org", Identities.Of(Issuer, "s-ann"), At, Audit(AuditAction.UserFirstSignIn, Guid.Empty, "invited", "active"), default);

        Assert.Equal((open.Id, UserStatus.Active, Issuer, "s-ann"), (bound!.Id, bound.Status, bound.Issuer!, bound.Subject!));
        // Bound once: nobody else binds it afterwards, and the same person binds no second invitation.
        Assert.Null(await Store.BindByAddressAsync("ann@example.org", Identities.Of(Issuer, "s-other"), At, Audit(AuditAction.UserFirstSignIn, Guid.Empty, "invited", "active"), default));
        var second = Invitation("ann.second@example.org", AccessRole.Administrator, AccountState.None);
        await Store.AddAsync(second, Audit(AuditAction.UserInvited, second.Id, null, "administrator"), default);
        Assert.Null(await Store.BindByAddressAsync("ann.second@example.org", Identities.Of(Issuer, "s-ann"), At, Audit(AuditAction.UserFirstSignIn, Guid.Empty, "invited", "active"), default));
    }

    [Fact]
    public async Task A_change_is_decided_on_the_row_under_the_lock_with_the_other_administrators_counted_and_audited_with_it()
    {
        var first = await ActiveAsync("ann@example.org", "kc-ann", AccessRole.Administrator);
        var second = await ActiveAsync("bob@example.org", "kc-bob", AccessRole.Administrator);
        var seen = new List<int>();

        var changed = await Store.ChangeAsync(first.Id, remove: false, (entry, others) =>
        {
            seen.Add(others);
            return new EntryChangePlan(EntryChangeOutcome.Changed, entry.Status, AccessRole.User, Audit(AuditAction.UserRoleChanged, entry.Id, "administrator", "user"));
        }, default);
        var refused = await Store.ChangeAsync(second.Id, remove: false, (entry, others) =>
        {
            seen.Add(others);
            return EntryChangePlan.Refused(EntryChangeOutcome.LastAdministrator, entry);
        }, default);

        Assert.Equal([1, 0], seen);
        Assert.Equal((EntryChangeOutcome.Changed, AccessRole.User), (changed.Outcome, changed.Entry!.Role));
        Assert.Equal((EntryChangeOutcome.LastAdministrator, AccessRole.Administrator), (refused.Outcome, (await Store.GetAsync(second.Id, default))!.Role));
        Assert.Equal(EntryChangeOutcome.NotFound, (await Store.ChangeAsync(Guid.NewGuid(), false, (_, _) => throw new InvalidOperationException("no row, no decision"), default)).Outcome);
        Assert.Contains($"UserRoleChanged|user:{first.Id}|administrator|user", await AuditAsync());

        var removed = await Store.ChangeAsync(first.Id, remove: true, (entry, _) =>
            new EntryChangePlan(EntryChangeOutcome.Changed, entry.Status, entry.Role, Audit(AuditAction.UserRemoved, entry.Id, "user, active", null)), default);
        Assert.Equal(EntryChangeOutcome.Changed, removed.Outcome);
        Assert.Null(await Store.GetAsync(first.Id, default));
    }

    /// <summary>The trigger is the second line: a decision that would be wrong is still refused, and nothing of it is kept — no audit row either.</summary>
    [Theory]
    [InlineData("demote")]
    [InlineData("disable")]
    [InlineData("remove")]
    public async Task The_database_keeps_the_last_active_administrator_even_when_the_rule_above_it_would_not(string what)
    {
        var only = await ActiveAsync("ann@example.org", "kc-ann", AccessRole.Administrator);
        await ActiveAsync("bob@example.org", "kc-bob", AccessRole.DataManager);
        await Store.EnsureListedAsync("carol@example.org", "kc-carol", AccessRole.Administrator, "setup", Guid.NewGuid(), At, default); // invited: not active yet
        var before = await AuditAsync();

        var result = await Store.ChangeAsync(only.Id, what == "remove", (entry, _) => new EntryChangePlan(EntryChangeOutcome.Changed,
            what == "disable" ? UserStatus.Disabled : entry.Status, what == "demote" ? AccessRole.User : entry.Role,
            Audit(AuditAction.UserRoleChanged, entry.Id, "x", "y")), default);

        Assert.Equal(EntryChangeOutcome.LastAdministrator, result.Outcome);
        Assert.Equal((UserStatus.Active, AccessRole.Administrator), ((await Store.GetAsync(only.Id, default))!.Status, (await Store.GetAsync(only.Id, default))!.Role));
        Assert.Equal(before, await AuditAsync());
        // And for anybody who writes the table directly.
        var direct = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(what switch
        {
            "demote" => $"UPDATE access.user_entry SET role = 'user' WHERE id = '{only.Id}'",
            "disable" => $"UPDATE access.user_entry SET status = 'disabled' WHERE id = '{only.Id}'",
            _ => $"DELETE FROM access.user_entry WHERE id = '{only.Id}'",
        }));
        Assert.Equal(PostgresAccessStore.LastAdministratorState, direct.SqlState);
    }

    [Fact]
    public async Task Two_administrators_cannot_remove_each_other_at_the_same_moment()
    {
        var ann = await ActiveAsync("ann@example.org", "kc-ann", AccessRole.Administrator);
        var bob = await ActiveAsync("bob@example.org", "kc-bob", AccessRole.Administrator);
        EntryChangePlan Demote(UserEntry entry, int others) => others == 0
            ? EntryChangePlan.Refused(EntryChangeOutcome.LastAdministrator, entry)
            : new EntryChangePlan(EntryChangeOutcome.Changed, entry.Status, AccessRole.User, Audit(AuditAction.UserRoleChanged, entry.Id, "administrator", "user"));

        var results = await Task.WhenAll(Store.ChangeAsync(ann.Id, false, Demote, default), Store.ChangeAsync(bob.Id, false, Demote, default));

        Assert.Equal([EntryChangeOutcome.Changed, EntryChangeOutcome.LastAdministrator], results.Select(r => r.Outcome).Order());
        Assert.Equal(1L, await database.ScalarAsync<long>("SELECT count(*) FROM access.user_entry WHERE status = 'active' AND role = 'administrator'"));
    }

    [Fact]
    public async Task A_bound_identity_never_changes_and_the_shape_of_an_entry_is_checked_by_the_database()
    {
        var ann = await ActiveAsync("ann@example.org", "kc-ann", AccessRole.User);

        foreach (var sql in new[]
                 {
                     $"UPDATE access.user_entry SET subject = 'kc-mallory' WHERE id = '{ann.Id}'", // somebody's entry pointed at another account
                     $"UPDATE access.user_entry SET issuer = 'https://evil.example' WHERE id = '{ann.Id}'",
                     $"UPDATE access.user_entry SET id = gen_random_uuid() WHERE id = '{ann.Id}'",
                     $"UPDATE access.user_entry SET status = 'invited' WHERE id = '{ann.Id}'", // active needs an identity, invited has no issuer
                     $"UPDATE access.user_entry SET role = 'owner' WHERE id = '{ann.Id}'",
                     $"UPDATE access.user_entry SET email = 'Ann@Example.org' WHERE id = '{ann.Id}'", // only the normalised form
                     "INSERT INTO access.user_entry (id, email, status, role, account, created_at) VALUES (gen_random_uuid(), 'ann@example.org', 'invited', 'user', 'none', now())",
                     "INSERT INTO access.user_entry (id, status, role, issuer, subject, account, created_at) VALUES (gen_random_uuid(), 'invited', 'user', 'i', 's', 'none', now())",
                     "INSERT INTO access.user_entry (id, status, role, account, created_at) VALUES (gen_random_uuid(), 'active', 'user', 'none', now())",
                     $"INSERT INTO access.user_entry (id, status, role, issuer, subject, account, created_at) VALUES (gen_random_uuid(), 'active', 'user', '{Issuer}', 'kc-ann', 'none', now())",
                 })
        {
            var refused = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(sql));
            Assert.Contains(refused.SqlState, new[] { PostgresErrorCodes.CheckViolation, PostgresErrorCodes.UniqueViolation });
        }

        Assert.Equal(ann, await Store.GetAsync(ann.Id, default));
    }

    [Fact]
    public async Task Leaving_removes_the_callers_own_entry_unless_they_are_the_last_active_administrator()
    {
        var ann = await ActiveAsync("ann@example.org", "kc-ann", AccessRole.Administrator);
        var bob = await ActiveAsync("bob@example.org", "kc-bob", AccessRole.User);

        Assert.Equal(GuardVerdict.LastAdministrator, await Store.CheckLeavingAsync(Identities.Of(Issuer, "kc-ann"), default));
        Assert.Equal(GuardVerdict.LastAdministrator, await Store.RemoveOwnAsync(Identities.Of(Issuer, "kc-ann"), default));
        Assert.NotNull(await Store.GetAsync(ann.Id, default));

        Assert.Equal(GuardVerdict.Allowed, await Store.CheckLeavingAsync(Identities.Of(Issuer, "kc-bob"), default));
        Assert.Equal(GuardVerdict.Allowed, await Store.RemoveOwnAsync(Identities.Of(Issuer, "kc-bob"), default));
        Assert.Null(await Store.GetAsync(bob.Id, default));
        Assert.Equal(GuardVerdict.Allowed, await Store.RemoveOwnAsync(Identities.Of(Issuer, "kc-bob"), default)); // not on the list: nothing to keep
    }

    [Fact]
    public async Task The_worker_records_the_account_of_an_invitation_that_is_still_there_and_nobody_elses()
    {
        var entry = Invitation("ann@example.org", AccessRole.User);
        await Store.AddAsync(entry, Audit(AuditAction.UserInvited, entry.Id, null, "user"), default);
        var taken = await ActiveAsync("bob@example.org", "kc-bob", AccessRole.User);

        // The account found for this address is already somebody's entry: never two entries for one sign-in account.
        Assert.Equal(AccountRecorded.AlreadyListed, await Store.RecordAccountAsync(entry.Id, "kc-bob", AccountState.Linked, default));
        await Store.RecordAccountFailureAsync(entry.Id, "account_not_verified", default);
        Assert.Equal((AccountState.Failed, "account_not_verified"), ((await Store.GetAsync(entry.Id, default))!.Account, (await Store.GetAsync(entry.Id, default))!.AccountError));

        Assert.True(await Store.MarkAccountPendingAsync(entry.Id, Audit(AuditAction.UserPasswordReissued, entry.Id, null, null), default));
        Assert.Equal(AccountRecorded.Recorded, await Store.RecordAccountAsync(entry.Id, "kc-ann", AccountState.Created, default));
        var recorded = await Store.GetAsync(entry.Id, default);
        Assert.Equal((UserStatus.Invited, "kc-ann", (string?)null, AccountState.Created, (string?)null),
            (recorded!.Status, recorded.Subject!, recorded.Issuer, recorded.Account, recorded.AccountError));

        // Once it is somebody's (or gone), the worker changes nothing and no password is reissued.
        Assert.False(await Store.MarkAccountPendingAsync(taken.Id, Audit(AuditAction.UserPasswordReissued, taken.Id, null, null), default));
        Assert.Equal(AccountRecorded.InvitationGone, await Store.RecordAccountAsync(taken.Id, "kc-other", AccountState.Created, default));
        Assert.Equal(AccountRecorded.InvitationGone, await Store.RecordAccountAsync(Guid.NewGuid(), "kc-nobody", AccountState.Created, default));
        Assert.Equal(taken, await Store.GetAsync(taken.Id, default));
    }

    [Fact]
    public async Task Listing_an_account_never_lowers_a_role_and_never_touches_a_bound_identity()
    {
        var invited = Invitation("ann@example.org", AccessRole.User);
        await Store.AddAsync(invited, Audit(AuditAction.UserInvited, invited.Id, null, "user"), default);

        // The invitation for this address takes the account's subject and the higher role.
        var listed = await Store.EnsureListedAsync("ann@example.org", "kc-ann", AccessRole.Administrator, "setup", Guid.NewGuid(), At, default);
        Assert.Equal((invited.Id, AccessRole.Administrator, "kc-ann", AccountState.Created), (listed.Id, listed.Role, listed.Subject!, listed.Account));

        await Store.ActivateBySubjectAsync(Identities.Of(Issuer, "kc-ann"), At, Audit(AuditAction.UserFirstSignIn, Guid.Empty, "invited", "active"), default);
        var again = await Store.EnsureListedAsync("ann@example.org", "kc-ann", AccessRole.User, "setup", Guid.NewGuid(), At, default);

        Assert.Equal((invited.Id, AccessRole.Administrator, UserStatus.Active, Issuer, "kc-ann"), (again.Id, again.Role, again.Status, again.Issuer!, again.Subject!));
        Assert.Single(await Store.ListAsync(default));
        // The raise is on record as whoever listed the account; asking for what already is writes nothing.
        Assert.Equal(
            new[] { $"{Admin.Subject}|UserInvited|user:{invited.Id}||user", $"setup|UserRoleChanged|user:{invited.Id}|user|administrator", $"{Admin.Subject}|UserFirstSignIn|user:{invited.Id}|invited|active" }.Order(StringComparer.Ordinal),
            (await AuditWithActorAsync()).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Listing_an_account_that_is_not_on_the_list_is_on_record_by_entry_id_never_by_address_or_subject()
    {
        var listed = await Store.EnsureListedAsync("ann@example.org", "kc-ann", AccessRole.Administrator, "setup", Guid.NewGuid(), At, default);

        Assert.Equal([$"setup|UserInvited|user:{listed.Id}||administrator"], await AuditWithActorAsync());
        Assert.Equal(At.UtcDateTime, await database.ScalarAsync<DateTime>("SELECT at FROM admin.audit"));
        Assert.Equal("setup", await database.ScalarAsync<string>("SELECT actor_name FROM admin.audit"));
    }

    // --- list-address-v1 ----------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task An_address_is_recorded_once_on_an_entry_that_has_none_with_an_audit_row_that_names_no_address()
    {
        var adopted = await ActiveAsync(null, "kc-ann", AccessRole.DataManager);

        Assert.Equal(AddressRecorded.Recorded, await Store.RecordAddressAsync(adopted.Id, "ann@example.org", "worker", At.AddMinutes(1), default));
        Assert.Equal(AddressRecorded.Unchanged, await Store.RecordAddressAsync(adopted.Id, "other@example.org", "worker", At.AddMinutes(2), default));
        Assert.Equal(AddressRecorded.Gone, await Store.RecordAddressAsync(Guid.NewGuid(), "nobody@example.org", "worker", At, default));

        // Everything else about the entry is as it was: an address moves no identity, role or status.
        Assert.Equal(adopted with { Email = "ann@example.org" }, await Store.GetAsync(adopted.Id, default));
        Assert.Equal([$"worker|UserAddressRecorded|user:{adopted.Id}||"], (await AuditWithActorAsync()).Where(row => row.StartsWith("worker|", StringComparison.Ordinal)));
        Assert.Equal(0L, await database.ScalarAsync<long>("SELECT count(*) FROM admin.audit WHERE (coalesce(old_value, '') || coalesce(new_value, '') || target) ~ 'example'"));
    }

    [Fact]
    public async Task An_unused_invitation_for_the_same_person_gives_way_to_their_own_entry()
    {
        var adopted = await ActiveAsync(null, "kc-ann", AccessRole.User);
        var noAccountYet = Invitation("ann@example.org", AccessRole.Administrator);
        await Store.AddAsync(noAccountYet, Audit(AuditAction.UserInvited, noAccountYet.Id, null, "administrator"), default);

        Assert.Equal(AddressRecorded.InvitationReplaced, await Store.RecordAddressAsync(adopted.Id, "ann@example.org", "worker", At, default));

        // One entry, the person's own, with the role it had: an invitation promotes nobody on the side.
        Assert.Equal([adopted with { Email = "ann@example.org" }], await Store.ListAsync(default));
        Assert.Equal(
            new[] { $"worker|UserRemoved|user:{noAccountYet.Id}|administrator, invited|", $"worker|UserAddressRecorded|user:{adopted.Id}||" }.Order(StringComparer.Ordinal),
            (await AuditWithActorAsync()).Where(row => row.StartsWith("worker|", StringComparison.Ordinal)).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task An_address_held_by_somebody_else_is_not_recorded_and_nobody_is_removed()
    {
        var adopted = await ActiveAsync(null, "kc-ann", AccessRole.User);
        var bound = await ActiveAsync("ann@example.org", "kc-other", AccessRole.User);
        var waiting = Invitation("waiting@example.org", AccessRole.User);
        await Store.AddAsync(waiting, Audit(AuditAction.UserInvited, waiting.Id, null, "user"), default);
        Assert.Equal(AccountRecorded.Recorded, await Store.RecordAccountAsync(waiting.Id, "kc-waiting", AccountState.Linked, default));

        Assert.Equal(AddressRecorded.Conflict, await Store.RecordAddressAsync(adopted.Id, "ann@example.org", "worker", At, default));
        Assert.Equal(AddressRecorded.Conflict, await Store.RecordAddressAsync(adopted.Id, "waiting@example.org", "worker", At, default));

        Assert.Null((await Store.GetAsync(adopted.Id, default))!.Email);
        Assert.Equal(bound, await Store.GetAsync(bound.Id, default));
        Assert.NotNull(await Store.GetAsync(waiting.Id, default));
        Assert.Equal(3, (await Store.ListAsync(default)).Count);
        Assert.DoesNotContain(await AuditWithActorAsync(), row => row.StartsWith("worker|", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("kc-ann")]
    public async Task An_invitation_for_an_account_that_has_an_entry_is_folded_into_that_entry(string? invitationSubject)
    {
        var adopted = await ActiveAsync(null, "kc-ann", AccessRole.User);
        await ExecuteAsync($"UPDATE access.user_entry SET status = 'disabled' WHERE id = '{adopted.Id}'");
        var invitation = Invitation("ann@example.org", AccessRole.Administrator);
        await Store.AddAsync(invitation, Audit(AuditAction.UserInvited, invitation.Id, null, "administrator"), default);
        if (invitationSubject is not null) await ExecuteAsync($"UPDATE access.user_entry SET subject = '{invitationSubject}' WHERE id = '{invitation.Id}'");

        Assert.True(await Store.FoldDuplicateInvitationAsync(invitation.Id, "kc-ann", "ann@example.org", "worker", At, default));
        // Safe to repeat: the invitation is gone, the address is there.
        Assert.True(await Store.FoldDuplicateInvitationAsync(invitation.Id, "kc-ann", "ann@example.org", "worker", At, default));

        var only = Assert.Single(await Store.ListAsync(default));
        Assert.Equal((adopted.Id, "ann@example.org", UserStatus.Disabled, AccessRole.User, Issuer, "kc-ann"),
            (only.Id, only.Email, only.Status, only.Role, only.Issuer, only.Subject));
        Assert.Equal(
            new[] { $"worker|UserRemoved|user:{invitation.Id}|administrator, invited|", $"worker|UserAddressRecorded|user:{adopted.Id}||" }.Order(StringComparer.Ordinal),
            (await AuditWithActorAsync()).Where(row => row.StartsWith("worker|", StringComparison.Ordinal)).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Folding_changes_nothing_when_no_other_entry_holds_the_account_and_never_removes_a_bound_entry()
    {
        var invitation = Invitation("ann@example.org", AccessRole.User);
        await Store.AddAsync(invitation, Audit(AuditAction.UserInvited, invitation.Id, null, "user"), default);
        Assert.False(await Store.FoldDuplicateInvitationAsync(invitation.Id, "kc-ann", "ann@example.org", "worker", At, default));
        Assert.NotNull(await Store.GetAsync(invitation.Id, default));

        // The id of a bound entry in place of an invitation's: the entry stays; the account's own entry keeps the address it has.
        var bob = await ActiveAsync("bob@example.org", "kc-bob", AccessRole.User);
        var ann = await ActiveAsync("ann.own@example.org", "kc-ann", AccessRole.User);
        Assert.True(await Store.FoldDuplicateInvitationAsync(bob.Id, "kc-ann", "ann@example.org", "worker", At, default));
        Assert.Equal(bob, await Store.GetAsync(bob.Id, default));
        Assert.Equal(ann, await Store.GetAsync(ann.Id, default));
        Assert.NotNull(await Store.GetAsync(invitation.Id, default));
    }

    [Fact]
    public async Task Listing_an_account_by_its_subject_fills_the_address_its_entry_lacks_and_removes_the_invitation_sent_meanwhile()
    {
        var adopted = await ActiveAsync(null, "kc-ann", AccessRole.User);
        var invitation = Invitation("ann@example.org", AccessRole.User);
        await Store.AddAsync(invitation, Audit(AuditAction.UserInvited, invitation.Id, null, "user"), default);

        var listed = await Store.EnsureListedAsync("ann@example.org", "kc-ann", AccessRole.User, "developer command", Guid.NewGuid(), At, default);

        Assert.Equal(adopted with { Email = "ann@example.org" }, listed);
        Assert.Equal([listed], await Store.ListAsync(default));
        Assert.Equal(
            new[] { $"developer command|UserRemoved|user:{invitation.Id}|user, invited|", $"developer command|UserAddressRecorded|user:{adopted.Id}||" }.Order(StringComparer.Ordinal),
            (await AuditWithActorAsync()).Where(row => row.StartsWith("developer", StringComparison.Ordinal)).Order(StringComparer.Ordinal));

        // An address somebody else's entry holds is left where it is; the entry stays without one.
        var other = await ActiveAsync(null, "kc-bob", AccessRole.User);
        Assert.Null((await Store.EnsureListedAsync("ann@example.org", "kc-bob", AccessRole.User, "developer command", Guid.NewGuid(), At, default)).Email);
        Assert.Equal(other, await Store.GetAsync(other.Id, default));
    }

    [Fact]
    public async Task The_list_shows_administrators_first_then_by_address_and_entries_without_an_address_last()
    {
        await ActiveAsync("zoe@example.org", "kc-zoe", AccessRole.Administrator);
        await ActiveAsync("bob@example.org", "kc-bob", AccessRole.User);
        await ActiveAsync("ann@example.org", "kc-ann", AccessRole.DataManager);
        await ActiveAsync(null, "kc-old", AccessRole.User);

        Assert.Equal(["zoe@example.org", "ann@example.org", "bob@example.org", null], (await Store.ListAsync(default)).Select(e => e.Email));
    }

    private static UserEntry Invitation(string email, AccessRole role, AccountState account = AccountState.Pending) =>
        new(Guid.NewGuid(), email, UserStatus.Invited, role, null, null, account, null, Admin.Display, At, null);

    private async Task<UserEntry> ActiveAsync(string? email, string subject, AccessRole role)
    {
        await Store.EnsureListedAsync(email, subject, role, "setup", Guid.NewGuid(), At, default);
        return (await Store.ActivateBySubjectAsync(Identities.Of(Issuer, subject), At, Audit(AuditAction.UserFirstSignIn, Guid.Empty, "invited", "active"), default))!;
    }

    private static AuditEntry Audit(AuditAction action, Guid entry, string? old, string? @new) => AuditEntry.UserList(Guid.NewGuid(), At, Admin, action, entry, old, @new);

    /// <summary>What administrators and callers did. Listing an account (setup, the developer command) has its own test.</summary>
    private Task<List<string>> AuditAsync() => AuditRowsAsync("", "WHERE actor_subject <> 'setup'");

    private Task<List<string>> AuditWithActorAsync() => AuditRowsAsync("actor_subject || '|' || ", "");

    private async Task<List<string>> AuditRowsAsync(string prefix, string where)
    {
        await using var connection = new NpgsqlConnection(database.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            $"SELECT {prefix}action || '|' || target || '|' || coalesce(old_value, '') || '|' || coalesce(new_value, '') FROM admin.audit {where} ORDER BY at, id", connection);
        await using var reader = await command.ExecuteReaderAsync();
        var rows = new List<string>();
        while (await reader.ReadAsync()) rows.Add(reader.GetString(0));
        return rows;
    }

    private async Task ExecuteAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(database.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }
}

internal static class Identities
{
    public static OidcIdentity Of(string issuer, string subject) => OidcIdentity.From(issuer, subject) ?? throw new ArgumentException("Not an identity.");
}

/// <summary>
/// Migration <c>UserList</c> on an installation that existed before the list (D-60): nobody is locked out. Everybody with an account is on
/// the list as an active User; the administrator setup created is Administrator — on their entry when they have signed in, as an invitation
/// bound to their account when not; and a new database gets an empty list.
/// </summary>
[Trait("Category", "Docker")]
public sealed class UserListMigrationTests : IAsyncLifetime
{
    private readonly CatalogDatabase _database = new();

    public Task InitializeAsync() => _database.InitializeAsync();

    public Task DisposeAsync() => _database.DisposeAsync();

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Everybody_with_an_account_is_adopted_and_setups_administrator_keeps_the_role(bool administratorHasSignedIn)
    {
        await using var scope = _database.Services.CreateAsyncScope();
        var admin = scope.ServiceProvider.GetRequiredService<AdminDbContext>();
        await admin.GetInfrastructure().GetRequiredService<IMigrator>().MigrateAsync("RemoveInstallationAiKey");
        await scope.ServiceProvider.GetRequiredService<PersonalDbContext>().Database.MigrateAsync();
        await scope.ServiceProvider.GetRequiredService<OpsDbContext>().Database.MigrateAsync();
        await ExecuteAsync($$"""
            INSERT INTO personal.user_account (id, issuer, subject, created_at) VALUES
                (gen_random_uuid(), 'https://id.example/realms/s', 'kc-user', '2026-12-01T10:00:00Z'),
                (gen_random_uuid(), 'https://other.example/realms/s', 'kc-user', '2026-12-02T10:00:00Z')
                {{(administratorHasSignedIn ? ", (gen_random_uuid(), 'https://id.example/realms/s', 'kc-first-admin', '2026-12-03T10:00:00Z')" : "")}};
            INSERT INTO ops.job (id, chain_id, chain_order, kind, state, completed_steps, bytes_done, rows, attempt, requested_by, created_at, payload) VALUES
                ('00000000-0000-0000-0000-000000000001', gen_random_uuid(), 0, 'first-admin', 'queued', '{}', 0, 0, 0, 'setup', now(), '{}'),
                ('00000000-0000-0000-0000-000000000002', gen_random_uuid(), 0, 'first-admin', 'queued', '{}', 0, 0, 0, 'setup', now(), '{}'),
                ('00000000-0000-0000-0000-000000000003', gen_random_uuid(), 0, 'first-admin', 'queued', '{}', 0, 0, 0, 'setup', now(), '{}'),
                ('00000000-0000-0000-0000-000000000004', gen_random_uuid(), 0, 'probe', 'queued', '{}', 0, 0, 0, 'setup', now(), '{}');
            -- A failed attempt, the one that made the account, a later one that found setup's account on record (no result), and another kind.
            UPDATE ops.job SET state = 'failed', finished_at = now() WHERE id = '00000000-0000-0000-0000-000000000001';
            UPDATE ops.job SET state = 'succeeded', finished_at = now(), result = '{"userId":"kc-first-admin"}' WHERE id = '00000000-0000-0000-0000-000000000002';
            UPDATE ops.job SET state = 'succeeded', finished_at = now() + interval '1 minute' WHERE id = '00000000-0000-0000-0000-000000000003';
            UPDATE ops.job SET state = 'succeeded', finished_at = now(), result = '{"userId":"kc-not-an-admin"}' WHERE id = '00000000-0000-0000-0000-000000000004';
            """);

        await admin.Database.MigrateAsync();

        var entries = await ListAsync("SELECT coalesce(issuer, '-') || '|' || subject || '|' || status || '|' || role || '|' || account || '|' || coalesce(email, '-') || '|' || coalesce(invited_by, '-') FROM access.user_entry ORDER BY subject, issuer");
        Assert.Equal(
            administratorHasSignedIn
                ?
                [
                    "https://id.example/realms/s|kc-first-admin|active|administrator|none|-|-",
                    "https://id.example/realms/s|kc-user|active|user|none|-|-",
                    "https://other.example/realms/s|kc-user|active|user|none|-|-",
                ]
                :
                [
                    "-|kc-first-admin|invited|administrator|created|-|setup",
                    "https://id.example/realms/s|kc-user|active|user|none|-|-",
                    "https://other.example/realms/s|kc-user|active|user|none|-|-",
                ],
            entries);
        // On record (FR-110): one row per adopted entry, by entry id with the role it got — never an issuer, a subject or an address.
        const string adoptions = """
            SELECT a.actor_subject || '|' || a.actor_name || '|' || e.subject || '|' || coalesce(a.old_value, '-') || '|' || a.new_value
            FROM admin.audit a JOIN access.user_entry e ON a.target = 'user:' || e.id::text
            WHERE a.action = 'UserAdopted' ORDER BY e.subject, e.issuer
            """;
        Assert.Equal(
            ["migration|migration|kc-first-admin|-|administrator", "migration|migration|kc-user|-|user", "migration|migration|kc-user|-|user"],
            await ListAsync(adoptions));
        Assert.Equal(3L, await _database.ScalarAsync<long>("SELECT count(*) FROM admin.audit WHERE action LIKE 'User%'"));
        Assert.Equal(0L, await _database.ScalarAsync<long>(
            "SELECT count(*) FROM admin.audit WHERE concat_ws(' ', actor_subject, actor_name, target, old_value, new_value) ~ 'kc-|example'"));
        // An adopted entry is as old as the account it stands for.
        Assert.Equal(new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc),
            await _database.ScalarAsync<DateTime>("SELECT activated_at FROM access.user_entry WHERE issuer = 'https://id.example/realms/s' AND subject = 'kc-user'"));

        // The invitation is theirs at the first sign-in, through the store as the API uses it.
        if (!administratorHasSignedIn)
        {
            var store = new PostgresAccessStore(_database.Services.GetRequiredService<NpgsqlDataSource>());
            var bound = await store.ActivateBySubjectAsync(Identities.Of("https://id.example/realms/s", "kc-first-admin"), DateTimeOffset.UtcNow,
                AuditEntry.UserList(Guid.NewGuid(), DateTimeOffset.UtcNow, new Actor("kc-first-admin", null), AuditAction.UserFirstSignIn, Guid.Empty, "invited", "active"), default);
            Assert.Equal((UserStatus.Active, AccessRole.Administrator), (bound!.Status, bound.Role));
        }

        // Once: a later start adopts nobody again (EF records the migration) — the adoption is "who was here when the list arrived", not
        // "whoever has an account row". Somebody an administrator removed stays removed, and an account row that appears afterwards
        // gives its owner nothing.
        await ExecuteAsync("""
            DELETE FROM access.user_entry WHERE role = 'user';
            INSERT INTO personal.user_account (id, issuer, subject, created_at) VALUES (gen_random_uuid(), 'https://id.example/realms/s', 'kc-later', now());
            """);
        var before = await ListAsync("SELECT id::text || role || status FROM access.user_entry ORDER BY id");
        await admin.Database.MigrateAsync();
        Assert.Equal(before, await ListAsync("SELECT id::text || role || status FROM access.user_entry ORDER BY id"));
        Assert.Equal(0L, await _database.ScalarAsync<long>("SELECT count(*) FROM access.user_entry WHERE role = 'user' OR subject = 'kc-later'"));
        Assert.Equal(3L, await _database.ScalarAsync<long>("SELECT count(*) FROM admin.audit WHERE action = 'UserAdopted'"));
        Assert.Empty(await admin.Database.GetPendingMigrationsAsync());
    }

    [Fact]
    public async Task A_new_database_gets_an_empty_list_and_an_installation_without_a_first_admin_job_gets_no_administrator()
    {
        await using var scope = _database.Services.CreateAsyncScope();
        // The order of a first start: the admin schema before personal and ops exist.
        await scope.ServiceProvider.GetRequiredService<AdminDbContext>().Database.MigrateAsync();

        Assert.Equal(0L, await _database.ScalarAsync<long>("SELECT count(*) FROM access.user_entry"));
    }

    [Fact]
    public async Task An_installation_from_before_setup_has_users_and_no_administrator_until_the_break_glass_account_appoints_one()
    {
        await using var scope = _database.Services.CreateAsyncScope();
        var admin = scope.ServiceProvider.GetRequiredService<AdminDbContext>();
        await admin.GetInfrastructure().GetRequiredService<IMigrator>().MigrateAsync("RemoveInstallationAiKey");
        await scope.ServiceProvider.GetRequiredService<PersonalDbContext>().Database.MigrateAsync();
        await scope.ServiceProvider.GetRequiredService<OpsDbContext>().Database.MigrateAsync();
        await ExecuteAsync("INSERT INTO personal.user_account (id, issuer, subject, created_at) VALUES (gen_random_uuid(), 'https://id.example/realms/s', 'kc-user', now())");

        await admin.Database.MigrateAsync();

        Assert.Equal(["active|user"], await ListAsync("SELECT status || '|' || role FROM access.user_entry"));
    }

    private async Task ExecuteAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(_database.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    private async Task<List<string>> ListAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(_database.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync();
        var values = new List<string>();
        while (await reader.ReadAsync()) values.Add(reader.GetString(0));
        return values;
    }
}
