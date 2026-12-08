using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.IdentityModel.Tokens;
using Sonstellation.Application.Access;
using Sonstellation.Domain.Access;

namespace Sonstellation.Api.Authorization;

internal static class AuthenticationSetup
{
    /// <summary>
    /// ADR 0004 §2: the API is a resource server only. Issuer, audience, signature (JWKS from the authority) and lifetime are validated with at
    /// most 60 s clock skew; claim names stay as issued (<c>sub</c>, <c>roles</c>). No provider-specific code: the authority is configuration.
    /// Without an authority every token fails validation, so everything but the open endpoints (health, shared maps, setup) answers 401.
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
        // D-60 / D-64 (ADR 0021): the user list is the gate. Every endpoint names a right (RequireRight) or says it is open (Open); one that
        // names nothing is refused by the fallback policy.
        services.AddSingleton(AccessClaims.FromConfiguration(configuration));
        services.AddSingleton(AccessSettingsFrom(configuration));
        services.AddScoped<ICallerAccess, CallerAccessResolver>();
        services.AddScoped<IAuthorizationHandler, RightHandler>();
        services.AddSingleton<IAuthorizationMiddlewareResultHandler, AccessResultHandler>();
        services.AddAuthorizationBuilder()
            .AddPolicy(AccessAuthorizationExtensions.AuthenticatedPolicy, p => p.RequireAuthenticatedUser())
            .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().AddRequirements(new NothingNamedRequirement()).Build());
        return !string.IsNullOrWhiteSpace(authority);
    }

    /// <summary>
    /// <c>Access__Provider</c>: <c>keycloak</c> (default: the worker creates invited accounts, an invitation is bound by the account's subject)
    /// or <c>entra-external-id</c> (the provider's own sign-up; an invitation is bound by a verified address). <c>Access__ProviderVerifiesAddress</c>
    /// is the operator's statement that the address claim only ever holds an address the provider verified (default false). An unknown
    /// provider name stops the start: a typo must not silently pick a binding rule.
    /// </summary>
    internal static AccessSettings AccessSettingsFrom(IConfiguration configuration)
    {
        var name = configuration["Access:Provider"];
        var provider = string.IsNullOrWhiteSpace(name) ? IdentityProviderKind.Keycloak
            : IdentityProviders.Parse(name.Trim())
              ?? throw new InvalidOperationException("Access__Provider must be keycloak or entra-external-id (ADR 0021).");
        // An empty value (the key present in .env, nothing after it) is "not set"; anything but true or false stops the start.
        var statement = configuration["Access:ProviderVerifiesAddress"];
        var verifies = !string.IsNullOrWhiteSpace(statement)
            && (bool.TryParse(statement.Trim(), out var stated) ? stated
                : throw new InvalidOperationException("Access__ProviderVerifiesAddress must be true or false (ADR 0021)."));
        return new AccessSettings(provider, verifies);
    }
}
