using System.Security.Claims;

namespace Sonstellation.Api.Authorization;

/// <summary>
/// ADR 0004 §4: admin endpoints require a validated token that carries the realm role <c>sonstellation-admin</c> in its <c>roles</c> claim. The
/// predicate is pure, so its conditions (authenticated × role present) are tested one by one (Critical tier, MC/DC).
/// </summary>
public static class AdminPolicy
{
    public const string Name = "AdminOnly";
    public const string Role = "sonstellation-admin";
    public const string RolesClaim = "roles";

    public static bool IsSatisfiedBy(ClaimsPrincipal user)
    {
        ArgumentNullException.ThrowIfNull(user);
        return user.Identity?.IsAuthenticated == true
            && user.FindAll(RolesClaim).Any(c => string.Equals(c.Value, Role, StringComparison.Ordinal));
    }
}

/// <summary>ADR 0004 §5 / FR-090: personal endpoints need a validated token of any user; the use case then resolves the account (owner-access-v1).</summary>
public static class SignedInPolicy
{
    public const string Name = "SignedIn";
}

/// <summary>ADR 0004 §3: the application layer sees <see cref="Application.Ports.ICurrentUser"/>, never a <see cref="ClaimsPrincipal"/>.</summary>
internal sealed class ClaimsCurrentUser(IHttpContextAccessor accessor) : Application.Ports.ICurrentUser
{
    private ClaimsPrincipal? User => accessor.HttpContext?.User;

    public bool IsAuthenticated => User?.Identity?.IsAuthenticated == true;

    public string? Subject => IsAuthenticated ? User!.FindFirst("sub")?.Value : null;

    public string? Issuer => IsAuthenticated ? User!.FindFirst("iss")?.Value : null;

    public string? Name => IsAuthenticated ? User!.FindFirst("preferred_username")?.Value : null;

    public bool IsAdministrator => User is { } user && AdminPolicy.IsSatisfiedBy(user);
}
