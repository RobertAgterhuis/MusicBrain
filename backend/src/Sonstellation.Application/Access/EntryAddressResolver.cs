using Sonstellation.Application.Ports;
using Sonstellation.Domain.Ops;

namespace Sonstellation.Application.Access;

/// <summary>What a look at the entries without an address came to.</summary>
public enum AddressResolutionCheck
{
    /// <summary>Nothing was looked at: it is not time yet, or the matter is settled for this process.</summary>
    NotDue,

    /// <summary>The list was read and the provider asked where needed.</summary>
    Looked,

    /// <summary>The worker has no access to a provider that could be asked (no invitations client configured): it does not look again.</summary>
    NothingToAsk,

    /// <summary>The provider could not be asked; tried again after <see cref="EntryAddressResolver.RetryInterval"/>.</summary>
    Failed,
}

/// <param name="Check">What the look came to.</param>
/// <param name="Recorded">Entries that got their address in this look.</param>
/// <param name="Unknown">Entries that still have none: the account is gone or carries no address, or somebody else's entry holds it.</param>
/// <param name="ErrorCode">Why the provider could not be asked, when it could not.</param>
public sealed record AddressResolution(AddressResolutionCheck Check, int Recorded = 0, int Unknown = 0, string? ErrorCode = null);

/// <summary>
/// Slice 4.9 (D-60, ADR 0021 "Addresses of adopted entries"): an account from before the user list was adopted without an address — the
/// application never kept one. Where the installation's own provider knows the account (Keycloak), the worker asks it by the account's id,
/// through the invitations client (the realm's users and nothing else), and records the address under rule list-address-v1. The API cannot
/// do it: it holds no provider credential (D-42).
/// <para>
/// The worker's control loop asks this between jobs, like <c>SetupAccessRevoker</c>: at once when the worker starts — which is when an
/// upgraded installation first runs this code — and then every <see cref="LookInterval"/>, so an address added at the provider later still
/// arrives. A look is one read of the list and one request per bound entry of this realm without an address (at most
/// <see cref="MaxPerLook"/>); nothing is written for an entry that stays unknown, so a look is safe to repeat. One instance per worker
/// process; not thread-safe (one control loop).
/// </para>
/// </summary>
public sealed class EntryAddressResolver(IAccessStore store, IInvitationAccounts accounts, TimeProvider time)
{
    /// <summary>Who the audit rows name: no person acts here.</summary>
    public const string RecordedBy = "worker";

    public const int MaxPerLook = 200;

    public static readonly TimeSpan LookInterval = TimeSpan.FromHours(1);

    public static readonly TimeSpan RetryInterval = TimeSpan.FromMinutes(5);

    private bool _settled;
    private DateTimeOffset _nextLook = DateTimeOffset.MinValue;

    public async Task<AddressResolution> RunIfDueAsync(CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        if (_settled || now < _nextLook) return new AddressResolution(AddressResolutionCheck.NotDue);
        // First, so that whatever goes wrong below — the database too — is not tried again at every turn of the worker's loop.
        _nextLook = now + RetryInterval;

        // Bound entries only: an invitation without an address does not exist on the screen, and the subject of an entry bound by another
        // issuer is no id of an account here.
        var missing = (await store.ListAsync(cancellationToken).ConfigureAwait(false))
            .Where(e => e is { Email: null, Issuer: not null, Subject: not null } && accounts.Issues(e.Issuer))
            .Take(MaxPerLook)
            .ToList();
        var (recorded, unknown) = (0, 0);
        try
        {
            foreach (var entry in missing)
            {
                var address = await accounts.FindAddressAsync(entry.Subject!, cancellationToken).ConfigureAwait(false);
                var written = address is null ? AddressRecorded.Conflict
                    : await store.RecordAddressAsync(entry.Id, address, RecordedBy, now, cancellationToken).ConfigureAwait(false);
                if (written is AddressRecorded.Recorded or AddressRecorded.InvitationReplaced) recorded++;
                else if (written is AddressRecorded.Conflict) unknown++;
            }
        }
        catch (JobFailedException missingAccess) when (missingAccess.ErrorCode == JobErrorCodes.ConfigurationMissing)
        {
            _settled = true;
            return new AddressResolution(AddressResolutionCheck.NothingToAsk, recorded, unknown);
        }
        catch (JobFailedException failed)
        {
            return new AddressResolution(AddressResolutionCheck.Failed, recorded, unknown, failed.ErrorCode);
        }
        catch (IdentityAdminException failed)
        {
            return new AddressResolution(AddressResolutionCheck.Failed, recorded, unknown, failed.ErrorCode);
        }

        _nextLook = now + LookInterval;
        return new AddressResolution(AddressResolutionCheck.Looked, recorded, unknown);
    }
}
