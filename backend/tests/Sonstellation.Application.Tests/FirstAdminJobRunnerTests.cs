using Sonstellation.Application.Ops;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Access;
using Sonstellation.Domain.Ops;

namespace Sonstellation.Application.Tests;

/// <summary>
/// D-51: the first-admin job creates the account with the setup marker, adopts only an account setup made (with the latest password), never
/// takes over someone else's, and maps the identity provider's refusals to stable codes.
/// </summary>
public sealed class FirstAdminJobRunnerTests
{
    private static readonly SetupServiceTests.Protector Protector = new();
    private readonly Identity _identity = new();
    private readonly Installation _installation = new();

    private static readonly DateTimeOffset Queued = new(2026, 12, 7, 9, 0, 0, TimeSpan.Zero);
    private readonly Microsoft.Extensions.Time.Testing.FakeTimeProvider _time = new(Queued.AddMinutes(1));

    private static Lease LeaseWith(string email = "maintainer@example.org", string password = "correct horse battery", string[]? completedSteps = null) =>
        new(completedSteps ?? [], Protector.Protect(SetupService.FirstAdminPurpose, new FirstAdminPayload(email, password).ToJson()));

    private readonly FakeAccessStore _list = new();

    private FirstAdminJobRunner Runner() => new(_identity, Protector, _installation, _list, new Ids(), _time);

    /// <summary>Slice 4.9: the administrators are the user list's — the accounts (by subject) listed with the Administrator role.</summary>
    private IEnumerable<string> Admins => _list.Entries.Where(e => e.Role == AccessRole.Administrator).Select(e => e.Subject!);

    [Fact]
    public async Task Once_the_account_is_ready_it_is_recorded_and_the_worker_gives_up_its_own_access_to_the_identity_provider()
    {
        var lease = LeaseWith();
        _identity.OnRevoke = () =>
        {
            Assert.True(_installation.AdminRecorded); // recorded before the access goes: a run that dies in between never needs it again
            Assert.Single(_list.Entries); // and on the user list before that
        };

        await Runner().RunAsync(lease, default);

        Assert.Equal(1, _identity.Revocations);
        Assert.Equal(["find-user", "create-user", "grant-role", "revoke-access", "done"], lease.Steps);
        Assert.Equal(["account"], lease.StepsDone);
        Assert.True(_installation.AdminRecorded);
    }

    /// <summary>D-60: the first administrator is whoever setup creates — an invitation with the Administrator role, bound by the account's subject.</summary>
    [Fact]
    public async Task The_first_administrator_goes_on_the_user_list_and_gets_no_role_in_the_identity_provider()
    {
        await Runner().RunAsync(LeaseWith(email: " Maintainer@Example.org "), default);

        var entry = Assert.Single(_list.Entries);
        var account = Assert.Single(_identity.Users).Value;
        Assert.Equal(("maintainer@example.org", UserStatus.Invited, AccessRole.Administrator, (string?)null, account.Id, AccountState.Created, "setup", _time.GetUtcNow()),
            (entry.Email, entry.Status, entry.Role, entry.Issuer, entry.Subject!, entry.Account, entry.InvitedBy, entry.CreatedAt));
        Assert.Equal(0, _identity.RoleGrants);
    }

    [Fact]
    public async Task A_repeated_job_lists_the_first_administrator_once()
    {
        _identity.Users["maintainer@example.org"] = new("kc-1", "correct horse battery", Guid.NewGuid().ToString("D"));
        _list.Add("maintainer@example.org", UserStatus.Invited, AccessRole.Administrator, null, "kc-1", AccountState.Created);

        await Runner().RunAsync(LeaseWith(), default);

        Assert.Single(_list.Entries);
    }

    // Rule first-admin-run-v1, one test per point where a run can be cut off (C-M1).

    [Fact]
    public async Task Cut_off_after_the_account_was_created_the_next_job_adopts_it_grants_the_role_records_and_revokes()
    {
        _identity.Users["maintainer@example.org"] = new("kc-1", "correct horse battery", Guid.NewGuid().ToString("D"));

        await Runner().RunAsync(LeaseWith(), default);

        Assert.Equal((0, 1), (_identity.Creates, _identity.Revocations));
        Assert.Equal(["kc-1"], Admins);
        Assert.True(_installation.AdminRecorded);
    }

    [Fact]
    public async Task Cut_off_after_the_role_was_granted_the_next_job_records_and_revokes_without_a_second_account()
    {
        _identity.Users["maintainer@example.org"] = new("kc-1", "correct horse battery", Guid.NewGuid().ToString("D"));
        _list.Add("maintainer@example.org", UserStatus.Invited, AccessRole.Administrator, null, "kc-1", AccountState.Created);

        await Runner().RunAsync(LeaseWith(), default);

        Assert.Single(_identity.Users);
        Assert.Equal(0, _identity.Creates);
        Assert.True(_installation.AdminRecorded);
        Assert.Equal(1, _identity.Revocations);
    }

    [Fact]
    public async Task Cut_off_after_the_account_was_recorded_the_next_job_only_gives_up_the_access_and_needs_no_password()
    {
        _installation.AdminRecorded = true;
        var lease = new Lease([], null); // the earlier job's payload was wiped when it ended; nothing new was typed

        await Runner().RunAsync(lease, default);

        Assert.Equal((0, 0, 1), (_identity.Lookups, _identity.Creates, _identity.Revocations));
        Assert.Empty(Admins);
        Assert.Equal(["revoke-access", "done"], lease.Steps);
    }

    [Fact]
    public async Task Cut_off_after_the_access_was_given_up_the_next_job_succeeds_without_touching_the_identity_provider_s_users()
    {
        _installation.AdminRecorded = true;
        _identity.Refuse = JobErrorCodes.IdentityRefused; // the access is gone: every call about users would be refused for ever
        _identity.RefuseLookups = true;
        var lease = LeaseWith();

        await Runner().RunAsync(lease, default);

        Assert.Equal((0, 0, 1), (_identity.Lookups, _identity.Creates, _identity.Revocations));
        Assert.Equal(["revoke-access", "done"], lease.Steps);
    }

    [Fact]
    public async Task A_run_resumed_after_the_account_step_only_gives_up_the_access()
    {
        _installation.AdminRecorded = true;
        var lease = LeaseWith(completedSteps: ["account"]);

        await Runner().RunAsync(lease, default);

        Assert.Equal((0, 0, 1), (_identity.Lookups, _identity.Creates, _identity.Revocations));
        Assert.Empty(Admins);
        Assert.Equal(["revoke-access", "done"], lease.Steps);
    }

    [Fact]
    public async Task Access_that_cannot_be_given_up_fails_the_job_but_keeps_the_account_on_record()
    {
        _identity.RefuseRevocation = JobErrorCodes.SetupAccessNotRevoked;
        var lease = LeaseWith();

        var failed = await Assert.ThrowsAsync<JobFailedException>(() => Runner().RunAsync(lease, default));

        Assert.Equal(JobErrorCodes.SetupAccessNotRevoked, failed.ErrorCode);
        Assert.Equal(["account"], lease.StepsDone);
        Assert.True(_installation.AdminRecorded);
        Assert.DoesNotContain("done", lease.Steps);
    }

    [Fact]
    public async Task A_payload_that_waited_more_than_an_hour_for_a_worker_is_not_used()
    {
        _time.SetUtcNow(Queued.AddMinutes(61));
        var lease = LeaseWith();

        var failed = await Assert.ThrowsAsync<JobFailedException>(() => Runner().RunAsync(lease, default));

        Assert.Equal(JobErrorCodes.PayloadExpired, failed.ErrorCode);
        Assert.Equal((0, 0, 0), (_identity.Lookups, _identity.Creates, _identity.Revocations));
        Assert.False(lease.PayloadRead);
        Assert.False(_installation.AdminRecorded);
    }

    [Fact]
    public async Task A_payload_wiped_while_it_waited_fails_as_expired_and_one_missing_in_time_as_configuration()
    {
        _time.SetUtcNow(Queued.AddMinutes(60));
        Assert.Equal(JobErrorCodes.ConfigurationMissing,
            (await Assert.ThrowsAsync<JobFailedException>(() => Runner().RunAsync(new Lease([], null), default))).ErrorCode);

        _time.SetUtcNow(Queued.AddMinutes(61));
        Assert.Equal(JobErrorCodes.PayloadExpired,
            (await Assert.ThrowsAsync<JobFailedException>(() => Runner().RunAsync(new Lease([], null), default))).ErrorCode);
    }

    [Fact]
    public async Task A_failed_account_keeps_the_access_for_the_next_attempt()
    {
        _identity.Users["maintainer@example.org"] = new("kc-1", "their password", null);

        await Assert.ThrowsAsync<JobFailedException>(() => Runner().RunAsync(LeaseWith(), default));

        Assert.Equal(0, _identity.Revocations);
    }

    [Fact]
    public async Task After_setup_completed_no_administrator_is_created_any_more()
    {
        _installation.Phase = InstallationPhase.Completed;
        var lease = LeaseWith();

        var failed = await Assert.ThrowsAsync<JobFailedException>(() => Runner().RunAsync(lease, default));

        Assert.Equal(JobErrorCodes.SetupClosed, failed.ErrorCode);
        Assert.Equal((0, 0, 0), (_identity.Lookups, _identity.Creates, _identity.Revocations));
        Assert.Empty(lease.Steps);
    }

    [Theory]
    [InlineData(InstallationPhase.NotStarted)]
    [InlineData(InstallationPhase.InProgress)]
    public async Task Before_completion_the_account_is_created_in_either_phase(InstallationPhase phase)
    {
        _installation.Phase = phase;

        await Runner().RunAsync(LeaseWith(), default);

        Assert.Single(_identity.Users);
    }

    [Fact]
    public async Task A_new_account_is_created_with_the_marker_and_the_admin_role()
    {
        var lease = LeaseWith();

        await Runner().RunAsync(lease, default);

        var user = Assert.Single(_identity.Users);
        Assert.Equal(("maintainer@example.org", "correct horse battery", lease.Job.Id.ToString("D")), (user.Key, user.Value.Password, user.Value.SetupJob));
        Assert.Equal([user.Value.Id], Admins);
        Assert.Equal($$"""{"userId":"{{user.Value.Id}}"}""", lease.Result);
        Assert.Contains(lease.Steps, s => s == "done");
        Assert.DoesNotContain(lease.Log, l => l.Contains("horse", StringComparison.Ordinal) || l.Contains("maintainer@", StringComparison.Ordinal));
        Assert.Equal(JobKind.FirstAdmin, Runner().Kind);
    }

    [Fact]
    public async Task An_account_setup_made_earlier_is_adopted_with_the_latest_password()
    {
        _identity.Users["maintainer@example.org"] = new("kc-1", "old password here", Guid.NewGuid().ToString("D"));

        await Runner().RunAsync(LeaseWith(password: "a newer password"), default);

        Assert.Equal("a newer password", _identity.Users["maintainer@example.org"].Password);
        Assert.Equal(["kc-1"], Admins);
        Assert.Equal(0, _identity.Creates);
    }

    [Fact]
    public async Task Someone_elses_account_is_never_taken_over()
    {
        _identity.Users["maintainer@example.org"] = new("kc-1", "their password", null);

        var failed = await Assert.ThrowsAsync<JobFailedException>(() => Runner().RunAsync(LeaseWith(), default));

        Assert.Equal(JobErrorCodes.UserExists, failed.ErrorCode);
        Assert.Equal("their password", _identity.Users["maintainer@example.org"].Password);
        Assert.Empty(Admins);
    }

    [Fact]
    public async Task An_account_created_between_lookup_and_create_is_judged_by_its_marker()
    {
        _identity.Sneak = ("maintainer@example.org", new("kc-9", "their password", null));

        var failed = await Assert.ThrowsAsync<JobFailedException>(() => Runner().RunAsync(LeaseWith(), default));
        Assert.Equal(JobErrorCodes.UserExists, failed.ErrorCode);

        _identity.Users.Clear();
        _identity.Sneak = ("maintainer@example.org", new("kc-8", "x", Guid.NewGuid().ToString("D")));
        await Runner().RunAsync(LeaseWith(), default);
        Assert.Equal(["kc-8"], Admins);
    }

    [Fact]
    public async Task A_conflict_for_a_user_that_then_cannot_be_found_is_unavailable()
    {
        _identity.Sneak = ("maintainer@example.org", null);

        var failed = await Assert.ThrowsAsync<JobFailedException>(() => Runner().RunAsync(LeaseWith(), default));

        Assert.Equal(JobErrorCodes.IdentityUnavailable, failed.ErrorCode);
    }

    [Theory]
    [InlineData(JobErrorCodes.PasswordPolicy)]
    [InlineData(JobErrorCodes.IdentityUnavailable)]
    [InlineData(JobErrorCodes.IdentityRefused)]
    public async Task A_refusal_of_the_identity_provider_ends_the_job_with_its_code(string code)
    {
        _identity.Refuse = code;

        var failed = await Assert.ThrowsAsync<JobFailedException>(() => Runner().RunAsync(LeaseWith(), default));

        Assert.Equal(code, failed.ErrorCode);
    }

    [Fact]
    public async Task A_job_without_payload_fails_with_configuration_missing()
    {
        var failed = await Assert.ThrowsAsync<JobFailedException>(() => Runner().RunAsync(new Lease([], null), default));

        Assert.Equal(JobErrorCodes.ConfigurationMissing, failed.ErrorCode);
    }

    [Fact]
    public async Task A_payload_of_another_purpose_does_not_decrypt()
    {
        var lease = new Lease([], Protector.Protect("other.purpose", new FirstAdminPayload("maintainer@example.org", "correct horse battery").ToJson()));

        await Assert.ThrowsAsync<System.Security.Cryptography.CryptographicException>(() => Runner().RunAsync(lease, default));
        Assert.Empty(_identity.Users);
    }

    private sealed record StoredUser(string Id, string Password, string? SetupJob);

    private sealed class Identity : IIdentityAdmin
    {
        public Dictionary<string, StoredUser> Users { get; } = [];
        public int RoleGrants { get; private set; }
        public int Creates { get; private set; }
        public int Lookups { get; private set; }
        public int Revocations { get; private set; }
        public string? Refuse { get; set; }
        public bool RefuseLookups { get; set; }
        public string? RefuseRevocation { get; set; }
        public Action? OnRevoke { get; set; }

        /// <summary>A user that appears right after the lookup (null: the provider claims a conflict but lists nobody).</summary>
        public (string Name, StoredUser? User)? Sneak { get; set; }

        public Task<IdentityUser?> FindByUserNameAsync(string userName, CancellationToken cancellationToken)
        {
            if (RefuseLookups) throw new IdentityAdminException(JobErrorCodes.IdentityRefused, "refused");
            Lookups++;
            return Task.FromResult(Users.TryGetValue(userName, out var u) ? new IdentityUser(u.Id, u.SetupJob) : null);
        }

        public Task RevokeSetupAccessAsync(CancellationToken cancellationToken)
        {
            if (RefuseRevocation is { } code) throw new IdentityAdminException(code, "still allowed");
            OnRevoke?.Invoke();
            Revocations++;
            return Task.CompletedTask;
        }

        public Task<string> CreateUserAsync(string userName, string password, Guid setupJob, CancellationToken cancellationToken)
        {
            if (Refuse is { } code) throw new IdentityAdminException(code, "refused");
            if (Sneak is { } sneak)
            {
                if (sneak.User is not null) Users[sneak.Name] = sneak.User;
                throw new IdentityAdminException(JobErrorCodes.UserExists, "exists");
            }

            Creates++;
            var id = "kc-" + (Users.Count + 1);
            Users[userName] = new StoredUser(id, password, setupJob.ToString("D"));
            return Task.FromResult(id);
        }

        public Task SetPasswordAsync(string userId, string password, CancellationToken cancellationToken)
        {
            var (name, user) = Users.Single(u => u.Value.Id == userId);
            Users[name] = user with { Password = password };
            return Task.CompletedTask;
        }

        public Task GrantAdminRoleAsync(string userId, CancellationToken cancellationToken)
        {
            RoleGrants++;
            return Task.CompletedTask;
        }
    }

    private sealed class Ids : IIdGenerator
    {
        public Guid NewId() => Guid.NewGuid();
    }

    private sealed class Installation : IInstallationStore
    {
        public InstallationPhase Phase { get; set; } = InstallationPhase.InProgress;
        public bool AdminRecorded { get; set; }

        public Task<InstallationState> GetAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new InstallationState(Phase, null, false, AdminRecorded ? Queued : null));

        public Task RecordAdminCreatedAsync(CancellationToken cancellationToken)
        {
            AdminRecorded = true;
            return Task.CompletedTask;
        }

        public Task<bool> WhileOpenAsync(Func<CancellationToken, Task> change, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task MarkInProgressAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<bool> CompleteAsync(Func<CancellationToken, Task<bool>> ready, Sonstellation.Domain.Admin.AuditEntry audit, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<bool> AdoptIfImportedAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<bool> CatalogueImportedAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class Lease(string[] completedSteps, byte[]? secret) : IJobLease
    {
        public JobRecord Job { get; } = new(Guid.NewGuid(), Guid.NewGuid(), 0, JobKind.FirstAdmin, null, JobState.Running, null, completedSteps, 0, null, 0, 1, null,
            "setup", Queued, Queued.AddSeconds(30), null, null, null, "{}", null);

        public List<string> Steps { get; } = [];
        public List<string> Log { get; } = [];
        public List<string> StepsDone { get; } = [];
        public string? Result { get; private set; }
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

        public Task StepDoneAsync(string stepName, CancellationToken cancellationToken)
        {
            StepsDone.Add(stepName);
            return Task.CompletedTask;
        }

        public Task SetResultAsync(string result, CancellationToken cancellationToken)
        {
            Result = result;
            return Task.CompletedTask;
        }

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
