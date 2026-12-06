using Sonstellation.Application.Ports;
using Sonstellation.Domain.Personal;

namespace Sonstellation.Application.Personal;

/// <summary>Raised when a personal use case runs without a signed-in caller: the domain check behind the <c>SignedIn</c> policy (ADR 0004 §5).</summary>
public sealed class SignInRequiredException() : Exception("A signed-in user is required.");

/// <summary>The signed-in caller as the personal layer knows them (FR-090).</summary>
public sealed record SignedInAccount(UserId Id, DateTimeOffset CreatedAt, bool IsAdministrator);

/// <summary>FR-090: the caller's account. The first signed-in request creates it (issuer + subject only, NFR-06).</summary>
public sealed class PersonalAccountService(IPersonalAccountStore accounts, ICurrentUser user, TimeProvider time, IIdGenerator ids)
{
    public async Task<SignedInAccount> GetMeAsync(CancellationToken cancellationToken)
    {
        var account = await RequireAccountAsync(cancellationToken).ConfigureAwait(false);
        return new SignedInAccount(account.Id, account.CreatedAt, user.IsAdministrator);
    }

    /// <summary>The caller's account, created when missing; <see cref="SignInRequiredException"/> without a valid identity.</summary>
    public async Task<User> RequireAccountAsync(CancellationToken cancellationToken)
    {
        var identity = user.IsAuthenticated ? OidcIdentity.From(user.Issuer, user.Subject) : null;
        if (identity is null) throw new SignInRequiredException();
        return await accounts.EnsureAsync(identity, ids.NewId(), time.GetUtcNow(), cancellationToken).ConfigureAwait(false);
    }
}
