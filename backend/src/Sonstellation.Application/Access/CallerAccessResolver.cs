using Sonstellation.Application.Ports;
using Sonstellation.Domain.Access;
using Sonstellation.Domain.Admin;
using Sonstellation.Domain.Personal;

namespace Sonstellation.Application.Access;

/// <summary>
/// Raised when a use case runs for a caller without the right it needs: the check behind the screen and the endpoint (ADR 0004 §5, ADR
/// 0021). <see cref="NoAccess"/> tells "not on the user list at all" (or disabled) from "on the list, but not for this".
/// </summary>
public sealed class AccessDeniedException(AccessRight right, bool noAccess) : Exception($"The right {AccessNames.Of(right)} is required.")
{
    public AccessRight Right { get; } = right;

    public bool NoAccess { get; } = noAccess;
}

/// <summary>The installation's sign-in provider kind and what it vouches for (configuration <c>Access__*</c>).</summary>
/// <param name="Provider">Decides how an invitation is bound and whether the worker creates accounts (rule invitation-binding-v1).</param>
/// <param name="ProviderVerifiesAddress">
/// The operator's statement that this provider puts only addresses it verified itself into the address claim, and that a signed-in person
/// cannot change it without a new verification. Only read where invitations are bound by address.
/// </param>
public sealed record AccessSettings(IdentityProviderKind Provider, bool ProviderVerifiesAddress)
{
    public static readonly AccessSettings Default = new(IdentityProviderKind.Keycloak, false);
}

/// <summary>What the caller of this request may do, resolved once per request.</summary>
public interface ICallerAccess
{
    Task<CallerAccess> GetAsync(CancellationToken cancellationToken);

    /// <summary>The caller's own entry on the user list, when there is one (the break-glass account may have none).</summary>
    Task<UserEntry?> EntryAsync(CancellationToken cancellationToken);

    /// <summary>The caller as the audit names them, or <see cref="AccessDeniedException"/> when they lack <paramref name="right"/>.</summary>
    Task<Actor> RequireAsync(AccessRight right, CancellationToken cancellationToken);
}

/// <summary>
/// Rules access-v1 and invitation-binding-v1 (D-60, D-64) for the caller of the current request: reads the caller's entry of the user list —
/// on every request, so a disabled or removed user loses access at their next action, not when a cache expires — and binds an invitation at
/// the first sign-in. Critical tier. Scoped: the answer is kept for the request.
/// </summary>
public sealed class CallerAccessResolver(IAccessStore store, ICurrentUser user, AccessSettings settings, TimeProvider time, IIdGenerator ids) : ICallerAccess
{
    private Task<(CallerAccess Access, UserEntry? Entry)>? _resolved;

    public async Task<CallerAccess> GetAsync(CancellationToken cancellationToken) => (await ResolvedAsync(cancellationToken).ConfigureAwait(false)).Access;

    public async Task<UserEntry?> EntryAsync(CancellationToken cancellationToken) => (await ResolvedAsync(cancellationToken).ConfigureAwait(false)).Entry;

    public async Task<Actor> RequireAsync(AccessRight right, CancellationToken cancellationToken)
    {
        var access = await GetAsync(cancellationToken).ConfigureAwait(false);
        if (!access.Has(right) || string.IsNullOrEmpty(user.Subject)) throw new AccessDeniedException(right, noAccess: !access.HasAccess);
        return new Actor(user.Subject, user.Name);
    }

    private Task<(CallerAccess Access, UserEntry? Entry)> ResolvedAsync(CancellationToken cancellationToken) => _resolved ??= ResolveAsync(cancellationToken);

    private async Task<(CallerAccess, UserEntry?)> ResolveAsync(CancellationToken cancellationToken)
    {
        var identity = user.IsAuthenticated ? OidcIdentity.From(user.Issuer, user.Subject) : null;
        if (identity is null) return (CallerAccess.None, null);

        var mode = IdentityProviders.Binding(settings.Provider);
        var bySubject = InvitationBinding.BindsBySubject(mode);
        var entry = await store.FindForCallerAsync(identity, bySubject, cancellationToken).ConfigureAwait(false);
        if (entry is null)
        {
            // Nobody's entry yet: only an address the provider vouches for may claim an invitation, and only where invitations work that way.
            if (InvitationBinding.TrustedAddress(mode, user.Address, user.AddressProof, settings.ProviderVerifiesAddress) is { } address)
            {
                entry = await store.BindByAddressAsync(address, identity, time.GetUtcNow(), FirstSignIn(identity), cancellationToken).ConfigureAwait(false);
            }
        }
        else if (!entry.Is(identity))
        {
            // The invitation the worker made this account for: bound to the token's issuer now. Lost to a concurrent first request, or
            // removed in between: read what is there.
            entry = await store.ActivateBySubjectAsync(identity, time.GetUtcNow(), FirstSignIn(identity), cancellationToken).ConfigureAwait(false)
                ?? await store.FindForCallerAsync(identity, false, cancellationToken).ConfigureAwait(false);
        }

        // Only a bound entry is the caller's: an invitation nobody activated gives nothing.
        var own = entry is not null && entry.Is(identity) ? entry : null;
        return (AccessRules.Resolve(authenticated: true, user.HasBreakGlassRole, own?.Status, own?.Role), own);
    }

    /// <summary>The audit row of a first sign-in; its target (the entry id) is filled in by the store, which knows the entry.</summary>
    private AuditEntry FirstSignIn(OidcIdentity identity) =>
        new(ids.NewId(), time.GetUtcNow(), new Actor(identity.Subject, user.Name), AuditAction.UserFirstSignIn, "user", null, AccessNames.Of(UserStatus.Active));
}
