using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Sonstellation.Api.Authorization;

namespace Sonstellation.Integration.Tests;

/// <summary>ADR 0004 §4 (Critical tier, MC/DC): authenticated × role in the roles claim, each condition shown to decide on its own.</summary>
public sealed class AdminPolicyTests
{
    [Theory]
    [InlineData(true, "roles", "sonstellation-admin", true)]   // both true
    [InlineData(false, "roles", "sonstellation-admin", false)] // authentication alone flips it
    [InlineData(true, "roles", "offline_access", false)]       // role value alone flips it
    [InlineData(true, "realm_roles", "sonstellation-admin", false)] // claim type alone flips it
    [InlineData(true, "roles", "SONSTELLATION-ADMIN", false)]  // exact, case-sensitive match
    public void Admin_needs_an_authenticated_identity_and_the_exact_role_in_roles(bool authenticated, string claim, string value, bool expected) =>
        Assert.Equal(expected, AdminPolicy.IsSatisfiedBy(TestTokens.Principal(authenticated, new Claim(claim, value))));

    [Fact]
    public void Any_one_of_several_roles_is_enough_and_no_identity_is_never_admin()
    {
        Assert.True(AdminPolicy.IsSatisfiedBy(TestTokens.Principal(true, new Claim("roles", "a"), new Claim("roles", "sonstellation-admin"))));
        Assert.False(AdminPolicy.IsSatisfiedBy(new ClaimsPrincipal()));
        Assert.Throws<ArgumentNullException>(() => AdminPolicy.IsSatisfiedBy(null!));
    }

    [Fact]
    public void The_current_user_adapter_maps_sub_iss_name_and_role_only_when_authenticated()
    {
        var context = new DefaultHttpContext
        {
            User = TestTokens.Principal(true, new Claim("sub", "s-1"), new Claim("iss", "https://kc.test/realms/s"), new Claim("preferred_username", "maintainer"),
                new Claim("roles", "sonstellation-admin")),
        };
        var user = new ClaimsCurrentUser(new Accessor(context), new AccessClaims("email", null));
        Assert.Equal((true, "s-1", "https://kc.test/realms/s", "maintainer", true), (user.IsAuthenticated, user.Subject, user.Issuer, user.Name, user.HasBreakGlassRole));

        context.User = TestTokens.Principal(false, new Claim("sub", "s-1"), new Claim("iss", "https://kc.test/realms/s"), new Claim("preferred_username", "maintainer"),
            new Claim("roles", "sonstellation-admin"));
        Assert.Equal((false, (string?)null, (string?)null, (string?)null, false), (user.IsAuthenticated, user.Subject, user.Issuer, user.Name, user.HasBreakGlassRole));

        context.User = TestTokens.Principal(true, new Claim("roles", "offline_access"));
        Assert.Equal((true, (string?)null, (string?)null, (string?)null, false), (user.IsAuthenticated, user.Subject, user.Issuer, user.Name, user.HasBreakGlassRole));

        context.User = new ClaimsPrincipal();
        Assert.False(user.IsAuthenticated);

        var none = new ClaimsCurrentUser(new Accessor(null), new AccessClaims("email", null));
        Assert.Equal((false, (string?)null, (string?)null, (string?)null, false), (none.IsAuthenticated, none.Subject, none.Issuer, none.Name, none.HasBreakGlassRole));
    }

    /// <summary>Rule invitation-binding-v1's inputs: the configured claims as they are, one value or nothing, and only of a validated token.</summary>
    [Fact]
    public void The_address_and_its_proof_come_from_the_configured_claims_of_a_validated_token_only()
    {
        var context = new DefaultHttpContext { User = TestTokens.Principal(true, new Claim("email", "ann@example.org"), new Claim("email_verified", "true")) };

        var named = new ClaimsCurrentUser(new Accessor(context), new AccessClaims("email", "email_verified"));
        Assert.Equal(("ann@example.org", "true"), (named.Address, named.AddressProof));

        // No verified-claim name configured: there is no proof, whatever the token says.
        var unnamed = new ClaimsCurrentUser(new Accessor(context), new AccessClaims("email", null));
        Assert.Equal(("ann@example.org", (string?)null), (unnamed.Address, unnamed.AddressProof));

        // Another claim name: the default one is not read.
        Assert.Null(new ClaimsCurrentUser(new Accessor(context), new AccessClaims("emails", "email_verified")).Address);

        // A claim that is there twice proves nothing.
        context.User = TestTokens.Principal(true, new Claim("email", "ann@example.org"), new Claim("email", "bob@example.org"),
            new Claim("email_verified", "true"), new Claim("email_verified", "false"));
        Assert.Equal(((string?)null, (string?)null), (named.Address, named.AddressProof));

        // Not validated: nothing.
        context.User = TestTokens.Principal(false, new Claim("email", "ann@example.org"), new Claim("email_verified", "true"));
        Assert.Equal(((string?)null, (string?)null), (named.Address, named.AddressProof));
    }

    [Theory]
    [InlineData(null, null, "email", null)]
    [InlineData(" ", " ", "email", null)]
    [InlineData(" emails ", " email_verified ", "emails", "email_verified")]
    public void The_claim_names_are_configuration_with_no_proof_claim_by_default(string? address, string? verified, string expectedAddress, string? expectedVerified)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Access:AddressClaim"] = address,
            ["Access:AddressVerifiedClaim"] = verified,
        }).Build();

        Assert.Equal(new AccessClaims(expectedAddress, expectedVerified), AccessClaims.FromConfiguration(configuration));
    }

    [Theory]
    [InlineData(null, null, Sonstellation.Domain.Access.IdentityProviderKind.Keycloak, false)]
    [InlineData("keycloak", "true", Sonstellation.Domain.Access.IdentityProviderKind.Keycloak, true)]
    [InlineData(" entra-external-id ", null, Sonstellation.Domain.Access.IdentityProviderKind.EntraExternalId, false)]
    [InlineData("entra-external-id", "true", Sonstellation.Domain.Access.IdentityProviderKind.EntraExternalId, true)]
    // The keys present in .env with nothing after them: not set.
    [InlineData("", "", Sonstellation.Domain.Access.IdentityProviderKind.Keycloak, false)]
    [InlineData("entra-external-id", " False ", Sonstellation.Domain.Access.IdentityProviderKind.EntraExternalId, false)]
    public void The_provider_kind_is_configuration_and_never_trusts_the_address_claim_by_default(
        string? provider, string? verifies, Sonstellation.Domain.Access.IdentityProviderKind expected, bool expectedVerifies)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Access:Provider"] = provider,
            ["Access:ProviderVerifiesAddress"] = verifies,
        }).Build();

        Assert.Equal(new Sonstellation.Application.Access.AccessSettings(expected, expectedVerifies), AuthenticationSetup.AccessSettingsFrom(configuration));
    }

    [Fact]
    public void An_unknown_provider_kind_stops_the_start_instead_of_picking_a_binding_rule()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Access:Provider"] = "entra" }).Build();

        Assert.Throws<InvalidOperationException>(() => AuthenticationSetup.AccessSettingsFrom(configuration));
    }

    [Fact]
    public void A_statement_about_verified_addresses_that_is_not_true_or_false_stops_the_start()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Access:ProviderVerifiesAddress"] = "yes" }).Build();

        Assert.Throws<InvalidOperationException>(() => AuthenticationSetup.AccessSettingsFrom(configuration));
    }

    [Theory]
    [InlineData(true, null, false)]
    [InlineData(false, null, true)]
    [InlineData(false, "false", false)]
    public void With_an_authority_the_metadata_comes_from_it_over_https_outside_development(bool development, string? requireHttps, bool expected)
    {
        var settings = new Dictionary<string, string?> { ["Authentication:Authority"] = "https://id.example/realms/sonstellation" };
        if (requireHttps is not null) settings["Authentication:RequireHttpsMetadata"] = requireHttps;
        var services = new ServiceCollection().AddLogging();

        Assert.True(services.AddSonstellationAuthentication(new ConfigurationBuilder().AddInMemoryCollection(settings).Build(), development));
        var options = services.BuildServiceProvider().GetRequiredService<IOptionsMonitor<JwtBearerOptions>>().Get(JwtBearerDefaults.AuthenticationScheme);
        Assert.Equal("https://id.example/realms/sonstellation", options.Authority);
        Assert.Equal(expected, options.RequireHttpsMetadata);
        Assert.Equal("sonstellation-api", options.Audience);
        Assert.False(options.MapInboundClaims);
        Assert.Equal(TimeSpan.FromSeconds(60), options.TokenValidationParameters.ClockSkew);
    }

    [Fact]
    public void A_configured_audience_replaces_the_default()
    {
        var services = new ServiceCollection().AddLogging();
        services.AddSonstellationAuthentication(new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["Authentication:Audience"] = "other-api" }).Build(), isDevelopment: true);

        var options = services.BuildServiceProvider().GetRequiredService<IOptionsMonitor<JwtBearerOptions>>().Get(JwtBearerDefaults.AuthenticationScheme);
        Assert.Equal(("other-api", "other-api"), (options.Audience, options.TokenValidationParameters.ValidAudience));
    }

    [Fact]
    public void Without_an_authority_nothing_is_fetched_and_the_caller_is_told()
    {
        var services = new ServiceCollection().AddLogging();

        Assert.False(services.AddSonstellationAuthentication(new ConfigurationBuilder().Build(), isDevelopment: false));
        Assert.Null(services.BuildServiceProvider().GetRequiredService<IOptionsMonitor<JwtBearerOptions>>()
            .Get(JwtBearerDefaults.AuthenticationScheme).Authority);
    }

    // HttpContextAccessor shares its context through an AsyncLocal across instances; a stub keeps each case on its own.
    private sealed class Accessor(HttpContext? context) : IHttpContextAccessor
    {
        public HttpContext? HttpContext { get; set; } = context;
    }
}
