using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;

namespace Sonstellation.Api.Authorization;

internal static class AuthenticationSetup
{
    /// <summary>
    /// ADR 0004 §2: the API is a resource server only. Issuer, audience, signature (JWKS from the authority) and lifetime are validated with at
    /// most 60 s clock skew; claim names stay as issued (<c>sub</c>, <c>roles</c>). No provider-specific code: the authority is configuration.
    /// Without an authority every token fails validation, so the anonymous catalog still works and admin endpoints answer 401.
    /// </summary>
    public static bool AddSonstellationAuthentication(this IServiceCollection services, IConfiguration configuration, bool isDevelopment)
    {
        var authority = configuration["Authentication:Authority"];
        var audience = configuration["Authentication:Audience"] ?? "sonstellation-api";
        services.AddHttpContextAccessor();
        services.AddScoped<Application.Ports.ICurrentUser, ClaimsCurrentUser>();
        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(o =>
        {
            o.MapInboundClaims = false;
            o.Audience = audience;
            if (!string.IsNullOrWhiteSpace(authority))
            {
                o.Authority = authority;
                // Local Keycloak speaks http; anywhere else the metadata must come over https.
                o.RequireHttpsMetadata = configuration.GetValue("Authentication:RequireHttpsMetadata", !isDevelopment);
            }

            o.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidateAudience = true,
                ValidAudience = audience,
                ValidateLifetime = true,
                RequireExpirationTime = true,
                ValidateIssuerSigningKey = true,
                RequireSignedTokens = true,
                ClockSkew = TimeSpan.FromSeconds(60),
                NameClaimType = "sub",
                RoleClaimType = AdminPolicy.RolesClaim,
            };
        });
        services.AddAuthorizationBuilder()
            .AddPolicy(AdminPolicy.Name, p => p.RequireAuthenticatedUser().RequireAssertion(ctx => AdminPolicy.IsSatisfiedBy(ctx.User)))
            .AddPolicy(SignedInPolicy.Name, p => p.RequireAuthenticatedUser());
        return !string.IsNullOrWhiteSpace(authority);
    }
}
