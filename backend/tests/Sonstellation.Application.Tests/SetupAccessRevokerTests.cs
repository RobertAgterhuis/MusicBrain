using Microsoft.Extensions.Time.Testing;
using Sonstellation.Application.Ops;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Admin;
using Sonstellation.Domain.Ops;

namespace Sonstellation.Application.Tests;

/// <summary>
/// S-M2 / C-L9 (ADR 0018 "Review of 4.2"): once setup is completed the worker gives up the setup client's rights whether or not a first-admin
/// job ever succeeded (an adopted installation, a job that failed at the revocation), and keeps trying until it has.
/// </summary>
public sealed class SetupAccessRevokerTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 7, 9, 0, 0, TimeSpan.Zero));
    private readonly Installation _installation = new();
    private readonly Identity _identity = new();

    private SetupAccessRevoker Revoker() => new(_installation, _identity, _time);

    [Fact]
    public async Task While_setup_is_open_nothing_is_revoked_and_the_phase_is_read_again_only_after_a_while()
    {
        var revoker = Revoker();

        Assert.Equal(SetupAccessCheck.SetupOpen, (await revoker.RunIfDueAsync(default)).Check);
        Assert.Equal(SetupAccessCheck.NotDue, (await revoker.RunIfDueAsync(default)).Check);
        _time.Advance(SetupAccessRevoker.OpenInterval);
        Assert.Equal(SetupAccessCheck.SetupOpen, (await revoker.RunIfDueAsync(default)).Check);

        Assert.Equal((2, 0), (_installation.Reads, _identity.Revocations));
    }

    [Fact]
    public async Task Once_setup_is_completed_the_access_is_given_up_once_and_never_asked_about_again()
    {
        var revoker = Revoker();
        await revoker.RunIfDueAsync(default);
        _installation.Phase = InstallationPhase.Completed;
        _time.Advance(SetupAccessRevoker.OpenInterval);

        Assert.Equal(SetupAccessCheck.Revoked, (await revoker.RunIfDueAsync(default)).Check);
        _time.Advance(TimeSpan.FromDays(1));
        Assert.Equal(SetupAccessCheck.NotDue, (await revoker.RunIfDueAsync(default)).Check);

        Assert.Equal((2, 1), (_installation.Reads, _identity.Revocations));
    }

    [Fact]
    public async Task An_installation_completed_before_the_worker_started_is_revoked_at_the_first_look()
    {
        _installation.Phase = InstallationPhase.Completed; // adopted, or finished while the worker was down

        Assert.Equal(SetupAccessCheck.Revoked, (await Revoker().RunIfDueAsync(default)).Check);
        Assert.Equal(1, _identity.Revocations);
    }

    [Theory]
    [InlineData(JobErrorCodes.IdentityUnavailable)]
    [InlineData(JobErrorCodes.IdentityRefused)]
    [InlineData(JobErrorCodes.SetupAccessNotRevoked)]
    public async Task A_failed_revocation_is_reported_with_its_code_and_tried_again_after_the_retry_interval(string code)
    {
        _installation.Phase = InstallationPhase.Completed;
        _identity.Fail = new IdentityAdminException(code, "no");
        var revoker = Revoker();

        Assert.Equal(new SetupAccessOutcome(SetupAccessCheck.Failed, code), await revoker.RunIfDueAsync(default));
        _time.Advance(SetupAccessRevoker.RetryInterval - TimeSpan.FromSeconds(1));
        Assert.Equal(SetupAccessCheck.NotDue, (await revoker.RunIfDueAsync(default)).Check);

        _time.Advance(TimeSpan.FromSeconds(1));
        _identity.Fail = null;
        Assert.Equal(SetupAccessCheck.Revoked, (await revoker.RunIfDueAsync(default)).Check);
        Assert.Equal(1, _identity.Revocations);
    }

    [Fact]
    public async Task A_worker_without_identity_provider_credentials_has_nothing_to_revoke()
    {
        _installation.Phase = InstallationPhase.Completed;
        _identity.Fail = new JobFailedException(JobErrorCodes.ConfigurationMissing, "no Keycloak access configured");
        var revoker = Revoker();

        Assert.Equal(SetupAccessCheck.NothingToRevoke, (await revoker.RunIfDueAsync(default)).Check);
        _time.Advance(TimeSpan.FromDays(1));
        Assert.Equal(SetupAccessCheck.NotDue, (await revoker.RunIfDueAsync(default)).Check);
    }

    [Fact]
    public async Task Another_job_failure_is_a_failed_revocation()
    {
        _installation.Phase = InstallationPhase.Completed;
        _identity.Fail = new JobFailedException(JobErrorCodes.Unexpected, "no");

        Assert.Equal(new SetupAccessOutcome(SetupAccessCheck.Failed, JobErrorCodes.Unexpected), await Revoker().RunIfDueAsync(default));
    }

    private sealed class Identity : IIdentityAdmin
    {
        public Exception? Fail { get; set; }
        public int Revocations { get; private set; }

        public Task RevokeSetupAccessAsync(CancellationToken cancellationToken)
        {
            if (Fail is not null) throw Fail;
            Revocations++;
            return Task.CompletedTask;
        }

        public Task<IdentityUser?> FindByUserNameAsync(string userName, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<string> CreateUserAsync(string userName, string password, Guid setupJob, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task SetPasswordAsync(string userId, string password, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task GrantAdminRoleAsync(string userId, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class Installation : IInstallationStore
    {
        public InstallationPhase Phase { get; set; } = InstallationPhase.InProgress;
        public int Reads { get; private set; }

        public Task<InstallationState> GetAsync(CancellationToken cancellationToken)
        {
            Reads++;
            return Task.FromResult(new InstallationState(Phase, null, false, null));
        }

        public Task RecordAdminCreatedAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<bool> WhileOpenAsync(Func<CancellationToken, Task> change, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task MarkInProgressAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<bool> CompleteAsync(Func<CancellationToken, Task<bool>> ready, AuditEntry audit, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<bool> AdoptIfImportedAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<bool> CatalogueImportedAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
