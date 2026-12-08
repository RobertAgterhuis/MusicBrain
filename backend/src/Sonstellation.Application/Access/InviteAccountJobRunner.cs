using Sonstellation.Application.Ops;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Access;
using Sonstellation.Domain.Ops;

namespace Sonstellation.Application.Access;

/// <summary>
/// Slice 4.9 (D-60, ADR 0021): the sign-in account of an invited person, where the installation creates it (Keycloak). The worker does this,
/// through the lasting client that may manage the realm's users and nothing else; the API holds no such credential (D-42).
/// <list type="bullet">
/// <item>No account with that address: it is created with the temporary password of the job's encrypted payload and marked with the entry.</item>
/// <item>The account made for this very invitation (a repeated run, a new temporary password): it gets the new temporary password.</item>
/// <item>An account that has an entry on the list already (one adopted without an address, so the screen could not refuse): the invitation
/// is removed and that entry gets the address — one entry per person; the job ends as <c>already_listed</c> and the account is not touched.</item>
/// <item>Any other account whose address the provider has verified — also one made for an earlier, removed entry: the entry is linked to it; its password is left alone.</item>
/// <item>Any other account with an unverified address: never linked (<c>account_not_verified</c>) — it could be anybody's.</item>
/// </list>
/// In every successful case the account's subject is recorded on the entry: that subject, and nothing a token claims about an address, is
/// what binds the first sign-in (rule invitation-binding-v1). The payload is wiped when the job ends, whatever the outcome; one that waited
/// longer than rule first-admin-run-v1 allows is not used. Neither the address nor the password is logged.
/// </summary>
public sealed class InviteAccountJobRunner(IInvitationAccounts accounts, IJobPayloadProtector protector, IAccessStore store, TimeProvider time) : IJobRunner
{
    public const string AlreadyListed = "already_listed";

    public JobKind Kind => JobKind.InviteAccount;

    public async Task RunAsync(IJobLease lease, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        var target = InviteJobPayload.FromJson(lease.Job.Payload)
            ?? throw new JobFailedException(JobErrorCodes.ConfigurationMissing, "The invitation job does not name an entry.");
        var entry = await store.GetAsync(target.EntryId, cancellationToken).ConfigureAwait(false);
        if (entry is not { Status: UserStatus.Invited, Email: { } address }) throw Gone();

        try
        {
            // Checked before the payload is read: an expired password is not even decrypted.
            if (FirstAdminRun.PayloadExpired(lease.Job.CreatedAt, time.GetUtcNow()))
            {
                throw new JobFailedException(JobErrorCodes.PayloadExpired,
                    "The invitation waited more than an hour for the worker, so its temporary password was not kept. Issue a new one.");
            }

            var ciphertext = await lease.ReadEncryptedPayloadAsync(cancellationToken).ConfigureAwait(false)
                ?? throw new JobFailedException(JobErrorCodes.PayloadExpired, "The invitation job has no payload any more. Issue a new temporary password.");
            var secret = InviteSecret.FromJson(protector.Unprotect(UserAdministrationService.InvitePurpose, ciphertext));
            // The payload was made for this entry's address; anything else is not this invitation's secret.
            if (!string.Equals(secret.Email, address, StringComparison.Ordinal))
            {
                throw new JobFailedException(JobErrorCodes.ConfigurationMissing, "The invitation payload is for another address than the entry.");
            }

            await lease.ReportAsync(new JobProgress("find-user"), cancellationToken).ConfigureAwait(false);
            var (accountId, state) = await EnsureAccountAsync(lease, entry.Id, address, secret.TemporaryPassword, cancellationToken).ConfigureAwait(false);
            switch (await store.RecordAccountAsync(entry.Id, accountId, state, cancellationToken).ConfigureAwait(false))
            {
                case AccountRecorded.InvitationGone:
                    throw Gone();
                case AccountRecorded.AlreadyListed:
                    // The account's own entry arrived between the look below and this record: fold now.
                    await store.FoldDuplicateInvitationAsync(entry.Id, accountId, address, EntryAddressResolver.RecordedBy, time.GetUtcNow(), cancellationToken)
                        .ConfigureAwait(false);
                    throw Listed();
                default:
                    break;
            }

            await lease.ReportAsync(new JobProgress("done"), cancellationToken).ConfigureAwait(false);
        }
        catch (IdentityAdminException refused)
        {
            await store.RecordAccountFailureAsync(entry.Id, refused.ErrorCode, CancellationToken.None).ConfigureAwait(false);
            throw new JobFailedException(refused.ErrorCode, refused.Message);
        }
        catch (JobFailedException failed) when (failed.ErrorCode != JobErrorCodes.InvitationGone)
        {
            await store.RecordAccountFailureAsync(entry.Id, failed.ErrorCode, CancellationToken.None).ConfigureAwait(false);
            throw;
        }
    }

    private async Task<(string AccountId, AccountState State)> EnsureAccountAsync(
        IJobLease lease, Guid entryId, string address, string temporaryPassword, CancellationToken cancellationToken)
    {
        var existing = await accounts.FindAsync(address, cancellationToken).ConfigureAwait(false);
        if (existing is null)
        {
            await lease.ReportAsync(new JobProgress("create-user"), cancellationToken).ConfigureAwait(false);
            try
            {
                var id = await accounts.CreateAsync(address, temporaryPassword, entryId, cancellationToken).ConfigureAwait(false);
                await lease.LogAsync(JobLogLevel.Info, "Created the sign-in account with a temporary password.", cancellationToken).ConfigureAwait(false);
                return (id, AccountState.Created);
            }
            catch (IdentityAdminException conflict) when (conflict.ErrorCode == JobErrorCodes.UserExists)
            {
                // Created between the lookup and the create: decide on what is there now.
                existing = await accounts.FindAsync(address, cancellationToken).ConfigureAwait(false)
                    ?? throw new JobFailedException(JobErrorCodes.IdentityUnavailable, "Keycloak reported the account as existing but does not list it.");
            }
        }

        // Only the account made for this very invitation gets a new password. An account made for an earlier entry — somebody who was on the
        // list, was removed and is invited again — has a password of its owner's choosing by now and personal data behind it: handing the
        // inviting administrator a password for it would let them sign in as that person. It is linked like anybody else's account.
        if (existing.CreatedFor == entryId)
        {
            await lease.ReportAsync(new JobProgress("set-password"), cancellationToken).ConfigureAwait(false);
            await accounts.SetTemporaryPasswordAsync(existing.Id, temporaryPassword, cancellationToken).ConfigureAwait(false);
            await lease.LogAsync(JobLogLevel.Info, "The sign-in account made for this invitation got a new temporary password.", cancellationToken)
                .ConfigureAwait(false);
            return (existing.Id, AccountState.Created);
        }

        // Before anything is said about the address: is this account on the list already? Then the person was invited while their entry
        // showed no address (adopted from before the list), and the screen could not refuse. One entry per person: this invitation goes,
        // the entry that is theirs gets the address, and the account — theirs, with their password — is not touched.
        if (await store.FoldDuplicateInvitationAsync(entryId, existing.Id, address, EntryAddressResolver.RecordedBy, time.GetUtcNow(), cancellationToken)
            .ConfigureAwait(false))
        {
            throw Listed();
        }

        if (!existing.AddressVerified)
        {
            throw new JobFailedException(JobErrorCodes.AccountNotVerified,
                "A sign-in account with this address exists that this installation did not create and whose address is not verified; it is left alone.");
        }

        await lease.LogAsync(JobLogLevel.Info, "A sign-in account with this verified address existed already; the invitation is linked to it and its password is unchanged.",
            cancellationToken).ConfigureAwait(false);
        return (existing.Id, AccountState.Linked);
    }

    private static JobFailedException Listed() =>
        new(AlreadyListed, "This person is on the user list already: the invitation was removed, their entry now shows the address, and no account was created or changed.");

    private static JobFailedException Gone() =>
        new(JobErrorCodes.InvitationGone, "The invitation was removed or used in the meantime; no account was created or changed.");
}
