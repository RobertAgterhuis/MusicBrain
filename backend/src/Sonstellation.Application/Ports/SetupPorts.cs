namespace Sonstellation.Application.Ports;

// Slice 4.2 (D-51 refined, ADR 0018 "Slice 4.2"): the worker creates the first administrator in the identity provider with a credential that
// can manage users of the application's realm and nothing else, and gives that access up as soon as the account exists. The worker never holds
// the identity provider's bootstrap administrator; the API holds no identity-provider credential at all (D-42).

/// <summary>A user in the identity provider: its id, and the setup job that created it (null for any account setup did not create).</summary>
public sealed record IdentityUser(string Id, string? SetupJob);

/// <summary>The identity provider's admin API, as far as setup needs it (Keycloak admin REST API in the worker).</summary>
public interface IIdentityAdmin
{
    /// <summary>The user with exactly this user name, or null.</summary>
    Task<IdentityUser?> FindByUserNameAsync(string userName, CancellationToken cancellationToken);

    /// <summary>
    /// Creates an enabled user with a verified e-mail address equal to the user name, a non-temporary password and the setup-job marker, in one
    /// request (a password the policy refuses leaves no user behind). Returns the new id.
    /// </summary>
    Task<string> CreateUserAsync(string userName, string password, Guid setupJob, CancellationToken cancellationToken);

    /// <summary>Sets a non-temporary password (an adopted user gets the password of the latest request).</summary>
    Task SetPasswordAsync(string userId, string password, CancellationToken cancellationToken);

    /// <summary>Grants the administrator realm role; granting it twice is harmless.</summary>
    Task GrantAdminRoleAsync(string userId, CancellationToken cancellationToken);

    /// <summary>
    /// Takes away the setup credential's own rights in the identity provider and checks that a fresh token is refused. Harmless when they are
    /// gone already. Throws <c>setup_access_not_revoked</c> when the credential can still manage users afterwards.
    /// </summary>
    Task RevokeSetupAccessAsync(CancellationToken cancellationToken);
}

/// <summary>A refusal or failure of the identity provider, with a stable code (<c>user_exists</c>, <c>password_policy</c>, <c>identity_unavailable</c>, <c>identity_refused</c>).</summary>
public sealed class IdentityAdminException(string errorCode, string message) : Exception(message)
{
    public string ErrorCode { get; } = errorCode;
}
