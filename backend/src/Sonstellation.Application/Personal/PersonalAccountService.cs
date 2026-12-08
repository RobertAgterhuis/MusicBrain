using Sonstellation.Application.Access;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Access;
using Sonstellation.Domain.Personal;

namespace Sonstellation.Application.Personal;

/// <summary>Raised when a personal use case runs without a signed-in caller: the domain check behind the <c>SignedIn</c> policy (ADR 0004 §5).</summary>
public sealed class SignInRequiredException() : Exception("A signed-in user is required.");

/// <summary>The signed-in caller as the personal layer knows them (FR-090), with what the user list lets them do (D-60).</summary>
public sealed record SignedInAccount(UserId Id, DateTimeOffset CreatedAt, CallerAccess Access)
{
    /// <summary>Whether the caller has every right: the Administrator role of the user list, or the break-glass account.</summary>
    public bool IsAdministrator => Access.Has(AccessRight.ManageUsers);
}

/// <summary>
/// FR-090: the caller's account. The first request of someone on the user list creates it (issuer + subject only, NFR-06). Being signed in is
/// not enough (D-64: the list is the gate): every personal use case comes through <see cref="RequireAccountAsync"/>, which asks for the right
/// <see cref="AccessRight.UseApp"/> — so no account, and no row at all, is ever made for somebody who is not on the list.
/// </summary>
public sealed class PersonalAccountService(IPersonalAccountStore accounts, ICurrentUser user, ICallerAccess access, TimeProvider time, IIdGenerator ids)
{
    public async Task<SignedInAccount> GetMeAsync(CancellationToken cancellationToken)
    {
        var account = await RequireAccountAsync(cancellationToken).ConfigureAwait(false);
        return new SignedInAccount(account.Id, account.CreatedAt, await access.GetAsync(cancellationToken).ConfigureAwait(false));
    }

    /// <summary>
    /// The caller's account, created when missing; <see cref="SignInRequiredException"/> without a valid identity,
    /// <see cref="AccessDeniedException"/> for a caller the user list gives no access.
    /// </summary>
    public async Task<User> RequireAccountAsync(CancellationToken cancellationToken)
    {
        var identity = user.IsAuthenticated ? OidcIdentity.From(user.Issuer, user.Subject) : null;
        if (identity is null) throw new SignInRequiredException();
        await access.RequireAsync(AccessRight.UseApp, cancellationToken).ConfigureAwait(false);
        return await accounts.EnsureAsync(identity, ids.NewId(), time.GetUtcNow(), cancellationToken).ConfigureAwait(false);
    }
}
