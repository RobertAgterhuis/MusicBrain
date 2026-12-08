using System.Security.Claims;

namespace Sonstellation.Api.Authorization;

/// <summary>
/// The break-glass account (ADR 0004 §4 as amended by ADR 0021): a validated token that carries the provider's role
/// <c>sonstellation-admin</c> in its <c>roles</c> claim counts as Administrator whatever the user list says, so an installation whose list
/// has no administrator left can be repaired. Nothing else is decided by a role in a token (D-60). The predicate is pure, so its conditions
/// (authenticated × role present) are tested one by one (Critical tier, MC/DC).
/// </summary>
public static class AdminPolicy
{
    public const string Role = "sonstellation-admin";
    public const string RolesClaim = "roles";

    public static bool IsSatisfiedBy(ClaimsPrincipal user)
    {
        ArgumentNullException.ThrowIfNull(user);
        return user.Identity?.IsAuthenticated == true
            && user.FindAll(RolesClaim).Any(c => string.Equals(c.Value, Role, StringComparison.Ordinal));
    }
}

/// <summary>
/// The claims an invitation may be bound by where the provider kind binds by address (rule invitation-binding-v1): names only, set by the
/// installation's configuration (<c>Access__AddressClaim</c>, <c>Access__AddressVerifiedClaim</c>). No verified-claim name = no proof.
/// </summary>
public sealed record AccessClaims(string Address, string? AddressVerified)
{
    public const string DefaultAddress = "email";

    public static AccessClaims FromConfiguration(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var address = configuration["Access:AddressClaim"];
        var verified = configuration["Access:AddressVerifiedClaim"];
        return new AccessClaims(string.IsNullOrWhiteSpace(address) ? DefaultAddress : address.Trim(), string.IsNullOrWhiteSpace(verified) ? null : verified.Trim());
    }
}

/// <summary>ADR 0004 §3: the application layer sees <see cref="Application.Ports.ICurrentUser"/>, never a <see cref="ClaimsPrincipal"/>.</summary>
internal sealed class ClaimsCurrentUser(IHttpContextAccessor accessor, AccessClaims claims) : Application.Ports.ICurrentUser
{
    private ClaimsPrincipal? User => accessor.HttpContext?.User;

    public bool IsAuthenticated => User?.Identity?.IsAuthenticated == true;

    public string? Subject => IsAuthenticated ? User!.FindFirst("sub")?.Value : null;

    public string? Issuer => IsAuthenticated ? User!.FindFirst("iss")?.Value : null;

    public string? Name => IsAuthenticated ? User!.FindFirst("preferred_username")?.Value : null;

    public bool HasBreakGlassRole => User is { } user && AdminPolicy.IsSatisfiedBy(user);

    /// <summary>One value or none: a token that carries the claim twice proves nothing.</summary>
    public string? Address => IsAuthenticated ? Single(claims.Address) : null;

    public string? AddressProof => IsAuthenticated && claims.AddressVerified is { } name ? Single(name) : null;

    private string? Single(string claim) => User!.FindAll(claim).Take(2).ToList() is [var only] ? only.Value : null;
}
