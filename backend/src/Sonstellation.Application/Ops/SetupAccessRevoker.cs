using Sonstellation.Application.Ports;
using Sonstellation.Domain.Ops;

namespace Sonstellation.Application.Ops;

/// <summary>What a look at the setup access came to.</summary>
public enum SetupAccessCheck
{
    /// <summary>Nothing was looked at: it is not time yet, or the matter is settled for this process.</summary>
    NotDue,

    /// <summary>Setup is not completed: the worker still needs its access for the first administrator.</summary>
    SetupOpen,

    /// <summary>The access is gone (now, or it was already).</summary>
    Revoked,

    /// <summary>The worker has no identity-provider credentials configured: it holds no access to give up.</summary>
    NothingToRevoke,

    /// <summary>The access could not be given up or checked; tried again after <see cref="SetupAccessRevoker.RetryInterval"/>.</summary>
    Failed,
}

public sealed record SetupAccessOutcome(SetupAccessCheck Check, string? ErrorCode = null);

/// <summary>
/// ADR 0018 "Review of 4.2" (S-M2, C-L9): the setup client's rights in the identity provider end with setup, not only with a first-admin job
/// that succeeded. The worker's control loop asks this between jobs: once the installation is completed — finished on the setup screen,
/// adopted, or completed while the worker was down — it gives the access up and checks that it is gone, and keeps trying while that fails.
/// The API cannot do it: it holds no identity-provider credential (D-42). One instance per worker process; not thread-safe (one control loop).
/// </summary>
public sealed class SetupAccessRevoker(IInstallationStore installation, IIdentityAdmin identity, TimeProvider time)
{
    /// <summary>How often the phase is read while setup is open (one small read; the control loop itself idles for a second).</summary>
    public static readonly TimeSpan OpenInterval = TimeSpan.FromSeconds(5);

    public static readonly TimeSpan RetryInterval = TimeSpan.FromMinutes(5);

    private bool _settled;
    private DateTimeOffset _nextLook = DateTimeOffset.MinValue;

    public async Task<SetupAccessOutcome> RunIfDueAsync(CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        if (_settled || now < _nextLook) return new SetupAccessOutcome(SetupAccessCheck.NotDue);
        if ((await installation.GetAsync(cancellationToken).ConfigureAwait(false)).Phase != InstallationPhase.Completed)
        {
            _nextLook = now + OpenInterval;
            return new SetupAccessOutcome(SetupAccessCheck.SetupOpen);
        }

        try
        {
            await identity.RevokeSetupAccessAsync(cancellationToken).ConfigureAwait(false);
            _settled = true;
            return new SetupAccessOutcome(SetupAccessCheck.Revoked);
        }
        catch (JobFailedException missing) when (missing.ErrorCode == JobErrorCodes.ConfigurationMissing)
        {
            _settled = true;
            return new SetupAccessOutcome(SetupAccessCheck.NothingToRevoke);
        }
        catch (JobFailedException failed)
        {
            _nextLook = now + RetryInterval;
            return new SetupAccessOutcome(SetupAccessCheck.Failed, failed.ErrorCode);
        }
        catch (IdentityAdminException failed)
        {
            _nextLook = now + RetryInterval;
            return new SetupAccessOutcome(SetupAccessCheck.Failed, failed.ErrorCode);
        }
    }
}
