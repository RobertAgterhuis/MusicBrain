using Sonstellation.Application.Access;
using Sonstellation.Application.Ops;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Access;
using Sonstellation.Domain.Ops;

namespace Sonstellation.Application.Tests;

/// <summary>
/// Slice 4.9: the worker's side of an invitation. The account's subject is what the first sign-in is bound by, so an account somebody else
/// made is linked only when the provider verified its address; the temporary password is never logged and never used after its hour.
/// </summary>
public sealed class InviteAccountJobRunnerTests
{
    // A made-up value in the shape of rule temporary-password-v1 (four groups of five); no credential of anything.
    private static readonly string Password = string.Join('-', "AAAAA", "BBBBB", "CCCCC", "DDDDD");
    private static readonly DateTimeOffset Queued = new(2026, 12, 8, 9, 0, 0, TimeSpan.Zero);
    private readonly FakeAccessStore _store = new();
    private readonly Accounts _accounts = new();
    private readonly SetupServiceTests.Protector _protector = new();
    private DateTimeOffset _now = Queued.AddSeconds(5);

    [Fact]
    public async Task No_account_yet_it_is_created_with_the_temporary_password_and_its_subject_recorded()
    {
        var entry = Invited();
        var lease = Lease(entry);

        await Runner().RunAsync(lease, default);

        Assert.Equal([("a@example.org", Password, entry.Id)], _accounts.Created);
        Assert.Empty(_accounts.PasswordsSet);
        var after = _store.Get(entry.Id);
        Assert.Equal((UserStatus.Invited, "kc-new", AccountState.Created, (string?)null, (string?)null),
            (after.Status, after.Subject, after.Account, after.AccountError, after.Issuer));
        Assert.Equal(["find-user", "create-user", "done"], lease.Steps);
        Assert.All(lease.Log, line =>
        {
            Assert.DoesNotContain(Password, line, StringComparison.Ordinal);
            Assert.DoesNotContain("example.org", line, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task The_account_made_for_this_invitation_gets_the_new_temporary_password()
    {
        var entry = Invited();
        _accounts.Existing = new InvitationAccount("kc-old", entry.Id, AddressVerified: false);

        await Runner().RunAsync(Lease(entry), default);

        Assert.Empty(_accounts.Created);
        Assert.Equal([("kc-old", Password)], _accounts.PasswordsSet);
        Assert.Equal(("kc-old", AccountState.Created), (_store.Get(entry.Id).Subject, _store.Get(entry.Id).Account));
    }

    /// <summary>Somebody who was removed and is invited again: the administrator never gets a password for the account that person has used.</summary>
    [Theory]
    [InlineData(true, AccountState.Linked)]
    [InlineData(false, AccountState.Failed)]
    public async Task An_account_made_for_an_earlier_entry_never_gets_a_password_from_a_new_invitation(bool verified, AccountState expected)
    {
        var entry = Invited();
        _accounts.Existing = new InvitationAccount("kc-used", Guid.NewGuid(), verified);

        if (verified) await Runner().RunAsync(Lease(entry), default);
        else await Assert.ThrowsAsync<JobFailedException>(() => Runner().RunAsync(Lease(entry), default));

        Assert.Empty(_accounts.PasswordsSet);
        Assert.Empty(_accounts.Created);
        Assert.Equal(expected, _store.Get(entry.Id).Account);
    }

    [Fact]
    public async Task Somebody_elses_account_with_a_verified_address_is_linked_and_its_password_left_alone()
    {
        var entry = Invited();
        _accounts.Existing = new InvitationAccount("kc-theirs", null, AddressVerified: true);

        await Runner().RunAsync(Lease(entry), default);

        Assert.Empty(_accounts.Created);
        Assert.Empty(_accounts.PasswordsSet);
        Assert.Equal(("kc-theirs", AccountState.Linked), (_store.Get(entry.Id).Subject, _store.Get(entry.Id).Account));
    }

    [Fact]
    public async Task Somebody_elses_account_with_an_unverified_address_is_never_linked()
    {
        var entry = Invited();
        _accounts.Existing = new InvitationAccount("kc-anybody", null, AddressVerified: false);

        var failed = await Assert.ThrowsAsync<JobFailedException>(() => Runner().RunAsync(Lease(entry), default));

        Assert.Equal(JobErrorCodes.AccountNotVerified, failed.ErrorCode);
        Assert.Empty(_accounts.PasswordsSet);
        var after = _store.Get(entry.Id);
        Assert.Equal(((string?)null, AccountState.Failed, "account_not_verified"), (after.Subject, after.Account, after.AccountError));
    }

    [Fact]
    public async Task An_account_made_between_the_lookup_and_the_create_is_judged_as_what_it_is()
    {
        var entry = Invited();
        _accounts.CreateConflictsWith = new InvitationAccount("kc-raced", null, AddressVerified: false);

        var failed = await Assert.ThrowsAsync<JobFailedException>(() => Runner().RunAsync(Lease(entry), default));

        Assert.Equal(JobErrorCodes.AccountNotVerified, failed.ErrorCode);
        Assert.Null(_store.Get(entry.Id).Subject);
    }

    [Theory]
    [InlineData(UserStatus.Active)]
    [InlineData(UserStatus.Disabled)]
    [InlineData(null)]
    public async Task An_invitation_that_is_gone_or_used_creates_nothing_and_reads_no_payload(UserStatus? status)
    {
        var entry = Invited();
        if (status is { } s) _store.Entries[0] = entry with { Status = s };
        else _store.Entries.Clear();
        var lease = Lease(entry);

        var failed = await Assert.ThrowsAsync<JobFailedException>(() => Runner().RunAsync(lease, default));

        Assert.Equal(JobErrorCodes.InvitationGone, failed.ErrorCode);
        Assert.False(lease.PayloadRead);
        Assert.Equal(0, _accounts.Finds);
        if (status is not null) Assert.Equal(AccountState.Pending, _store.Entries[0].Account); // not marked failed: it is no invitation any more
    }

    [Fact]
    public async Task An_entry_removed_while_the_account_was_made_ends_as_gone()
    {
        var entry = Invited();
        _accounts.OnCreate = _store.Entries.Clear;

        var failed = await Assert.ThrowsAsync<JobFailedException>(() => Runner().RunAsync(Lease(entry), default));

        Assert.Equal(JobErrorCodes.InvitationGone, failed.ErrorCode);
    }

    [Theory]
    [InlineData(true)]
    // Also when the provider does not vouch for the address: the account is on the list by its subject, nothing is linked by address here.
    [InlineData(false)]
    public async Task An_account_that_already_has_an_entry_ends_as_one_entry_that_now_shows_its_address(bool verified)
    {
        // Adopted from before the list, no address — so the screen could not refuse the invitation as "already listed".
        var adopted = _store.Add(null, UserStatus.Disabled, AccessRole.DataManager, "https://kc.test", "kc-theirs");
        var entry = _store.Add("a@example.org", UserStatus.Invited, AccessRole.Administrator, account: AccountState.Pending);
        _accounts.Existing = new InvitationAccount("kc-theirs", null, verified);
        var lease = Lease(entry);

        var failed = await Assert.ThrowsAsync<JobFailedException>(() => Runner().RunAsync(lease, default));

        Assert.Equal("already_listed", failed.ErrorCode);
        // One entry: the person's own, with the role and status it had — an invitation never re-enables or promotes somebody on the side.
        var only = Assert.Single(_store.Entries);
        Assert.Equal((adopted.Id, "a@example.org", UserStatus.Disabled, AccessRole.DataManager, "kc-theirs"),
            (only.Id, only.Email, only.Status, only.Role, only.Subject));
        // The existing account is not touched: no account made, no password set.
        Assert.Empty(_accounts.Created);
        Assert.Empty(_accounts.PasswordsSet);
        Assert.All(lease.Log, line => Assert.DoesNotContain("example.org", line, StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_entry_for_the_account_that_appears_while_the_job_runs_is_folded_when_the_account_is_recorded()
    {
        var entry = Invited();
        _accounts.Existing = new InvitationAccount("kc-theirs", null, AddressVerified: true);
        // Between the job's look at the list and its record: the account's own entry arrives (a developer command, a restored backup).
        _store.BeforeRecordAccount = () => _store.Add(null, UserStatus.Active, AccessRole.User, "https://kc.test", "kc-theirs");

        var failed = await Assert.ThrowsAsync<JobFailedException>(() => Runner().RunAsync(Lease(entry), default));

        Assert.Equal("already_listed", failed.ErrorCode);
        var only = Assert.Single(_store.Entries);
        Assert.Equal(("a@example.org", UserStatus.Active, "kc-theirs"), (only.Email, only.Status, only.Subject));
    }

    [Fact]
    public async Task An_account_made_for_this_very_invitation_is_never_taken_for_somebody_elses_entry()
    {
        var entry = Invited();
        _accounts.Existing = new InvitationAccount("kc-own", entry.Id, AddressVerified: true);

        await Runner().RunAsync(Lease(entry), default);

        Assert.DoesNotContain(_store.Calls, call => call.StartsWith("fold:", StringComparison.Ordinal));
        Assert.Equal(("kc-own", AccountState.Created), (_store.Get(entry.Id).Subject, _store.Get(entry.Id).Account));
    }

    [Fact]
    public async Task A_password_that_waited_more_than_an_hour_is_not_even_decrypted()
    {
        var entry = Invited();
        var lease = Lease(entry);
        _now = Queued + FirstAdminRun.PayloadLifetime + TimeSpan.FromSeconds(1);

        var failed = await Assert.ThrowsAsync<JobFailedException>(() => Runner().RunAsync(lease, default));

        Assert.Equal(JobErrorCodes.PayloadExpired, failed.ErrorCode);
        Assert.False(lease.PayloadRead);
        Assert.Equal(0, _accounts.Finds);
        Assert.Equal((AccountState.Failed, "payload_expired"), (_store.Get(entry.Id).Account, _store.Get(entry.Id).AccountError));
    }

    [Fact]
    public async Task A_wiped_payload_fails_as_expired()
    {
        var entry = Invited();

        var failed = await Assert.ThrowsAsync<JobFailedException>(() => Runner().RunAsync(Lease(entry, secret: false), default));

        Assert.Equal(JobErrorCodes.PayloadExpired, failed.ErrorCode);
    }

    [Fact]
    public async Task A_payload_for_another_address_than_the_entry_is_not_used()
    {
        var entry = Invited();

        var failed = await Assert.ThrowsAsync<JobFailedException>(() => Runner().RunAsync(Lease(entry, address: "other@example.org"), default));

        Assert.Equal(JobErrorCodes.ConfigurationMissing, failed.ErrorCode);
        Assert.Equal(0, _accounts.Finds);
    }

    [Fact]
    public async Task A_job_without_an_entry_id_fails_before_anything()
    {
        var lease = new FakeLease("{}", null);

        var failed = await Assert.ThrowsAsync<JobFailedException>(() => Runner().RunAsync(lease, default));

        Assert.Equal(JobErrorCodes.ConfigurationMissing, failed.ErrorCode);
        Assert.Null(InviteJobPayload.FromJson("not json"));
        Assert.Null(InviteJobPayload.FromJson("""{"entryId":"00000000-0000-0000-0000-000000000000"}"""));
    }

    [Fact]
    public async Task A_refusal_of_the_provider_is_the_jobs_error_code_and_the_entrys()
    {
        var entry = Invited();
        _accounts.FindFails = new IdentityAdminException(JobErrorCodes.IdentityUnavailable, "Keycloak did not answer.");

        var failed = await Assert.ThrowsAsync<JobFailedException>(() => Runner().RunAsync(Lease(entry), default));

        Assert.Equal(JobErrorCodes.IdentityUnavailable, failed.ErrorCode);
        Assert.Equal((AccountState.Failed, JobErrorCodes.IdentityUnavailable), (_store.Get(entry.Id).Account, _store.Get(entry.Id).AccountError));
    }

    [Fact]
    public void The_runner_is_for_invite_account_jobs_which_may_queue_side_by_side()
    {
        Assert.Equal(JobKind.InviteAccount, Runner().Kind);
        Assert.Equal(JobLane.Control, JobLanes.Of(JobKind.InviteAccount));
        Assert.False(JobLanes.OneAtATime(JobKind.InviteAccount));
        Assert.True(JobLanes.OneAtATime(JobKind.FirstAdmin));
        Assert.True(JobLanes.OneAtATime(JobKind.Probe));
        Assert.False(JobLanes.OneAtATime(JobKind.Import));
    }

    private UserEntry Invited() => _store.Add("a@example.org", UserStatus.Invited, AccessRole.User, account: AccountState.Pending);

    private InviteAccountJobRunner Runner() => new(_accounts, _protector, _store, new Clock(() => _now));

    private FakeLease Lease(UserEntry entry, bool secret = true, string address = "a@example.org") =>
        new(new InviteJobPayload(entry.Id).ToJson(),
            secret ? _protector.Protect(UserAdministrationService.InvitePurpose, new InviteSecret(address, Password).ToJson()) : null);

    private sealed class Clock(Func<DateTimeOffset> now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now();
    }

    private sealed class Accounts : IInvitationAccounts
    {
        public InvitationAccount? Existing { get; set; }

        public InvitationAccount? CreateConflictsWith { get; set; }

        public IdentityAdminException? FindFails { get; set; }

        public Action? OnCreate { get; set; }

        public int Finds { get; private set; }

        public List<(string Address, string Password, Guid EntryId)> Created { get; } = [];

        public List<(string Id, string Password)> PasswordsSet { get; } = [];

        public Task<InvitationAccount?> FindAsync(string address, CancellationToken cancellationToken)
        {
            Finds++;
            return FindFails is null ? Task.FromResult(Existing) : throw FindFails;
        }

        public bool Issues(string issuer) => true;

        public Task<string?> FindAddressAsync(string subject, CancellationToken cancellationToken) => Task.FromResult<string?>(null);

        public Task<string> CreateAsync(string address, string temporaryPassword, Guid entryId, CancellationToken cancellationToken)
        {
            if (CreateConflictsWith is not null)
            {
                Existing = CreateConflictsWith;
                throw new IdentityAdminException(JobErrorCodes.UserExists, "exists");
            }

            Created.Add((address, temporaryPassword, entryId));
            OnCreate?.Invoke();
            return Task.FromResult("kc-new");
        }

        public Task SetTemporaryPasswordAsync(string accountId, string temporaryPassword, CancellationToken cancellationToken)
        {
            PasswordsSet.Add((accountId, temporaryPassword));
            return Task.CompletedTask;
        }
    }

    private sealed class FakeLease(string payload, byte[]? secret) : IJobLease
    {
        public JobRecord Job { get; } = new(Guid.NewGuid(), Guid.NewGuid(), 0, JobKind.InviteAccount, null, JobState.Running, null, [], 0, null, 0, 1, null,
            "Admin", Queued, Queued.AddSeconds(5), null, null, null, payload, null);

        public List<string> Steps { get; } = [];

        public List<string> Log { get; } = [];

        public bool PayloadRead { get; private set; }

        public Task<byte[]?> ReadEncryptedPayloadAsync(CancellationToken cancellationToken)
        {
            PayloadRead = true;
            return Task.FromResult(secret);
        }

        public Task<LeaseStatus> HeartbeatAsync(CancellationToken cancellationToken) => Task.FromResult(LeaseStatus.Held);

        public Task ReportAsync(JobProgress progress, CancellationToken cancellationToken)
        {
            Steps.Add(progress.Step);
            return Task.CompletedTask;
        }

        public Task StepDoneAsync(string stepName, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task SetResultAsync(string result, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task LogAsync(JobLogLevel level, string message, CancellationToken cancellationToken)
        {
            Log.Add(message);
            return Task.CompletedTask;
        }

        public Task CompleteAsync(JobOutcome outcome, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task ReleaseAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
