using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Sonstellation.Integration.Tests;

/// <summary>ADR 0004 follow-up: integration tests mint access tokens with a test key instead of running Keycloak.</summary>
public static class TestTokens
{
    public const string Issuer = "https://keycloak.test/realms/sonstellation";
    public const string Audience = "sonstellation-api";

    public static readonly RsaSecurityKey Key = new(RSA.Create(2048)) { KeyId = "test-key" };
    private static readonly RsaSecurityKey OtherKey = new(RSA.Create(2048)) { KeyId = "test-key" };

    public static string Admin(string subject = "admin-sub", string name = "maintainer") => Create(subject, name, ["sonstellation-admin"]);

    public static string User(string subject = "user-sub") => Create(subject, "someone", ["offline_access"]);

    public static string Create(
        string subject, string? name, IReadOnlyList<string> roles, string issuer = Issuer, string audience = Audience,
        TimeSpan? lifetime = null, bool otherKey = false, string rolesClaim = "roles", Dictionary<string, object>? claims = null)
    {
        var now = DateTime.UtcNow;
        claims = new Dictionary<string, object>(claims ?? []) { ["sub"] = subject, [rolesClaim] = roles.ToArray() };
        if (name is not null) claims["preferred_username"] = name;
        var expires = now + (lifetime ?? TimeSpan.FromMinutes(5));
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = issuer,
            Audience = audience,
            Claims = claims,
            IssuedAt = expires < now ? expires.AddMinutes(-10) : now,
            NotBefore = expires < now ? expires.AddMinutes(-10) : now,
            Expires = expires,
            SigningCredentials = new SigningCredentials(otherKey ? OtherKey : Key, SecurityAlgorithms.RsaSha256),
        });
    }

    public static ClaimsPrincipal Principal(bool authenticated, params Claim[] claims) =>
        new(new ClaimsIdentity(claims, authenticated ? "Bearer" : null));
}
