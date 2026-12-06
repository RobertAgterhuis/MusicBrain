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
            User = TestTokens.Principal(true, new Claim("sub", "s-1"), new Claim("iss", "https://kc.test/realms/s"), new Claim("preferred_username", "robert"),
                new Claim("roles", "sonstellation-admin")),
        };
        var user = new ClaimsCurrentUser(new Accessor(context));
        Assert.Equal((true, "s-1", "https://kc.test/realms/s", "robert", true), (user.IsAuthenticated, user.Subject, user.Issuer, user.Name, user.IsAdministrator));

        context.User = TestTokens.Principal(false, new Claim("sub", "s-1"), new Claim("iss", "https://kc.test/realms/s"), new Claim("preferred_username", "robert"),
            new Claim("roles", "sonstellation-admin"));
        Assert.Equal((false, (string?)null, (string?)null, (string?)null, false), (user.IsAuthenticated, user.Subject, user.Issuer, user.Name, user.IsAdministrator));

        context.User = TestTokens.Principal(true, new Claim("roles", "offline_access"));
        Assert.Equal((true, (string?)null, (string?)null, (string?)null, false), (user.IsAuthenticated, user.Subject, user.Issuer, user.Name, user.IsAdministrator));

        context.User = new ClaimsPrincipal();
        Assert.False(user.IsAuthenticated);

        var none = new ClaimsCurrentUser(new Accessor(null));
        Assert.Equal((false, (string?)null, (string?)null, (string?)null, false), (none.IsAuthenticated, none.Subject, none.Issuer, none.Name, none.IsAdministrator));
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
