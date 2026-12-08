using System.Text.Json;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Access;
using Sonstellation.Domain.Ops;

namespace Sonstellation.Application.Ops;

/// <summary>The first-admin job's result: the identity provider's user id (not a secret; never the e-mail address or password).</summary>
public sealed record FirstAdminResult(string UserId)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public string ToJson() => JsonSerializer.Serialize(this, Json);
}

/// <summary>
/// D-51 / ADR 0018 §5: creates the first administrator in the identity provider from the job's encrypted payload. Idempotent: the user is created
/// with a marker naming the setup job, so a resumed or repeated run adopts a user setup made (and sets the latest password on it); an existing
/// account without the marker is never taken over (<c>user_exists</c>: the setup screen asks for another address). The payload is wiped when the
/// job ends, whatever the outcome (the lease's CompleteAsync). Rule first-admin-run-v1: once the account has its role it is recorded on the
/// installation, and only then the worker gives up its own access to the identity provider (the setup client's rights are removed and a fresh
/// token is checked to be refused). A job that finds the record — a run cut off after it, a retry after the access could not be given up, a
/// retry after it was given up but the job did not get to report — never touches the identity provider's users: it only repeats the giving
/// up and needs no payload. A failed attempt before the record keeps the access, so another address can be tried. A payload that waited longer
/// than the rule allows is not used (<c>payload_expired</c>). After setup is completed the job creates nothing (<c>setup_closed</c>).
/// </summary>
public sealed class FirstAdminJobRunner(
    IIdentityAdmin identity, IJobPayloadProtector protector, IInstallationStore installation, IAccessStore list, IIdGenerator ids, TimeProvider time) : IJobRunner
{
    public const string AccountStep = "account";

    /// <summary>Who the user list names as the one who listed the first administrator.</summary>
    public const string ListedBy = "setup";

    public JobKind Kind => JobKind.FirstAdmin;

    public async Task RunAsync(IJobLease lease, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        var state = await installation.GetAsync(cancellationToken).ConfigureAwait(false);
        var work = FirstAdminRun.Decide(state.Phase == InstallationPhase.Completed, state.AdminCreatedAt is not null);
        if (work == FirstAdminWork.Refuse)
        {
            throw new JobFailedException(JobErrorCodes.SetupClosed, "Setup is completed: administrators are appointed on the screen Users and rights now.");
        }

        try
        {
            if (work == FirstAdminWork.CreateThenRevoke)
            {
                var payload = await ReadPayloadAsync(lease, cancellationToken).ConfigureAwait(false);
                await lease.ReportAsync(new JobProgress("find-user"), cancellationToken).ConfigureAwait(false);
                var userId = await EnsureUserAsync(lease, payload, cancellationToken).ConfigureAwait(false);
                await lease.ReportAsync(new JobProgress("grant-role"), cancellationToken).ConfigureAwait(false);
                // Slice 4.9 (D-60): the first administrator is whoever setup creates — an entry of the user list with the Administrator
                // role, bound to this account's subject at their first sign-in. No role in Keycloak: that one is the break-glass account's.
                await list.EnsureListedAsync(ListAddress.Normalise(payload.Email), userId, AccessRole.Administrator, ListedBy, ids.NewId(), time.GetUtcNow(),
                    cancellationToken).ConfigureAwait(false);
                await lease.SetResultAsync(new FirstAdminResult(userId).ToJson(), cancellationToken).ConfigureAwait(false);
                // The record first: from here on no job needs the access again, whatever happens to this one.
                await installation.RecordAdminCreatedAsync(cancellationToken).ConfigureAwait(false);
                await lease.LogAsync(JobLogLevel.Info, "The administrator account is ready: sign in with its e-mail address and password.", cancellationToken)
                    .ConfigureAwait(false);
                await lease.StepDoneAsync(AccountStep, cancellationToken).ConfigureAwait(false);
            }

            await lease.ReportAsync(new JobProgress("revoke-access"), cancellationToken).ConfigureAwait(false);
            await identity.RevokeSetupAccessAsync(cancellationToken).ConfigureAwait(false);
            await lease.LogAsync(JobLogLevel.Info, "Setup gave up its access to Keycloak: it can no longer create or change accounts.", cancellationToken)
                .ConfigureAwait(false);
            await lease.ReportAsync(new JobProgress("done"), cancellationToken).ConfigureAwait(false);
        }
        catch (IdentityAdminException refused)
        {
            throw new JobFailedException(refused.ErrorCode, refused.Message);
        }
    }

    private async Task<FirstAdminPayload> ReadPayloadAsync(IJobLease lease, CancellationToken cancellationToken)
    {
        // Checked before the payload is read: an expired password is not even decrypted.
        if (FirstAdminRun.PayloadExpired(lease.Job.CreatedAt, time.GetUtcNow()))
        {
            throw new JobFailedException(JobErrorCodes.PayloadExpired,
                "The account waited more than an hour for the worker, so its password was not kept. Enter the administrator account again.");
        }

        var ciphertext = await lease.ReadEncryptedPayloadAsync(cancellationToken).ConfigureAwait(false)
            ?? throw new JobFailedException(JobErrorCodes.ConfigurationMissing, "The first-admin job has no payload (it is wiped once a job ends).");
        return FirstAdminPayload.FromJson(protector.Unprotect(SetupService.FirstAdminPurpose, ciphertext));
    }

    private async Task<string> EnsureUserAsync(IJobLease lease, FirstAdminPayload payload, CancellationToken cancellationToken)
    {
        var existing = await identity.FindByUserNameAsync(payload.Email, cancellationToken).ConfigureAwait(false);
        if (existing is null)
        {
            await lease.ReportAsync(new JobProgress("create-user"), cancellationToken).ConfigureAwait(false);
            try
            {
                var id = await identity.CreateUserAsync(payload.Email, payload.Password, lease.Job.Id, cancellationToken).ConfigureAwait(false);
                await lease.LogAsync(JobLogLevel.Info, "Created the administrator account in Keycloak.", cancellationToken).ConfigureAwait(false);
                return id;
            }
            catch (IdentityAdminException conflict) when (conflict.ErrorCode == JobErrorCodes.UserExists)
            {
                // Created between our lookup and the create (a second worker, or a click in the Keycloak console): decide on what is there now.
                existing = await identity.FindByUserNameAsync(payload.Email, cancellationToken).ConfigureAwait(false)
                    ?? throw new JobFailedException(JobErrorCodes.IdentityUnavailable, "Keycloak reported the user as existing but does not list it.");
            }
        }

        if (existing.SetupJob is null)
        {
            throw new JobFailedException(JobErrorCodes.UserExists,
                "An account with this e-mail address already exists and setup did not create it; it is left alone. Choose another address.");
        }

        // Ours from an earlier attempt: adopt it with the latest password.
        await lease.ReportAsync(new JobProgress("set-password"), cancellationToken).ConfigureAwait(false);
        await identity.SetPasswordAsync(existing.Id, payload.Password, cancellationToken).ConfigureAwait(false);
        await lease.LogAsync(JobLogLevel.Info, "The account setup created earlier is used again, with the latest password.", cancellationToken)
            .ConfigureAwait(false);
        return existing.Id;
    }
}
