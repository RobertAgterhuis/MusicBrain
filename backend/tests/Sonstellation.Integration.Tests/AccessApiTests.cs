using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Sonstellation.Api.Authorization;
using Sonstellation.Domain.Access;

namespace Sonstellation.Integration.Tests;

/// <summary>
/// D-60 / D-64 (ADR 0021) through the real API: the user list is the gate. Signing in gives nothing by itself; every endpoint names a right
/// or says why it is open; a role reaches exactly what the matrix gives it; the screen's operations keep their guards and never leak a
/// temporary password anywhere but the one answer.
/// </summary>
[Trait("Category", "Docker")]
public sealed class AccessApiTests : IClassFixture<ApiFactory>
{
    private const string KingsX = "c8f5272e-8a94-4807-9099-70181e92fc46";
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private readonly ApiFactory _factory;
    private readonly WebApplicationFactory<Program> _api;

    public AccessApiTests(ApiFactory factory)
    {
        _factory = factory;
        // Every request here comes from one address; the public window is not what these tests are about.
        _api = factory.WithWebHostBuilder(b => b.UseSetting("RateLimiting:PermitPerMinutePerIp", "100000"));
    }

    public static TheoryData<string> CatalogueReads => new()
    {
        "/api/v1/search?q=king",
        $"/api/v1/artists/{KingsX}",
        $"/api/v1/artists/{KingsX}/neighborhood",
        $"/api/v1/groups/{KingsX}/lineup",
        "/api/v1/catalog/stats",
        "/api/v1/catalog/additions",
        $"/api/v1/paths?from={KingsX}&to={KingsX}",
        $"/api/v1/surprise?from={KingsX}&seed=1",
        "/api/v1/me",
        "/api/v1/me/maps",
    };

    [Theory]
    [MemberData(nameof(CatalogueReads))]
    public async Task Without_a_token_nothing_of_the_application_answers_and_signed_in_is_not_enough(string path)
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(null, "GET", path)).StatusCode);

        // Signed in at the provider, not on the list: no access, said the same way everywhere.
        var stranger = await Send(TestTokens.User(_factory.Stranger()), "GET", path);
        Assert.Equal(HttpStatusCode.Forbidden, stranger.StatusCode);
        Assert.Equal("no_access", await Code(stranger));
        Assert.Equal("no-store", stranger.Headers.CacheControl?.ToString());
    }

    [Theory]
    [InlineData("/health/live", HttpStatusCode.OK)]
    [InlineData("/health/startup", HttpStatusCode.OK)]
    [InlineData("/api/v1/setup/status", HttpStatusCode.OK)]
    [InlineData("/api/v1/shared/maps/AAAAAAAAAAAAAAAAAAAAAA", HttpStatusCode.NotFound)] // D-41: the token is the key; an unknown one is 404, not 401
    public async Task Health_setup_status_and_a_shared_map_answer_anyone(string path, HttpStatusCode expected) =>
        Assert.Equal(expected, (await Send(null, "GET", path)).StatusCode);

    /// <summary>A path without a route says so only to somebody the list lets in; an outsider hears what any closed path answers.</summary>
    [Fact]
    public async Task A_path_without_a_route_is_404_for_a_listed_caller_and_no_oracle_for_anybody_else()
    {
        const string Nowhere = "/api/v1/no-such-thing";
        Assert.Equal(HttpStatusCode.NotFound, (await Send(await ListedAsync(AccessRole.User), "GET", Nowhere)).StatusCode);

        var anonymous = await Send(null, "GET", Nowhere);
        Assert.Equal((HttpStatusCode.Unauthorized, "sign_in_required"), (anonymous.StatusCode, await Code(anonymous)));
        var stranger = await Send(TestTokens.User(_factory.Stranger()), "GET", Nowhere);
        Assert.Equal((HttpStatusCode.Forbidden, "no_access"), (stranger.StatusCode, await Code(stranger)));
    }

    /// <summary>Deny by default, proven on the route table itself: an endpoint added tomorrow without a right is refused, and this test names it.</summary>
    [Fact]
    public void Every_endpoint_names_a_right_or_says_why_it_is_open()
    {
        var endpoints = _api.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>().ToList();
        Assert.True(endpoints.Count > 60, $"only {endpoints.Count} endpoints found");

        var unnamed = endpoints.Where(e => e.Metadata.GetMetadata<RequiredRight>() is null && e.Metadata.GetMetadata<OpenEndpoint>() is null)
            .Select(e => e.RoutePattern.RawText).ToList();
        // The one endpoint for somebody who is signed in and has no access: it tells them so.
        Assert.Equal(["/api/v1/access"], unnamed);

        var open = endpoints.Where(e => e.Metadata.GetMetadata<OpenEndpoint>() is not null).ToList();
        Assert.All(open, e => Assert.False(string.IsNullOrWhiteSpace(e.Metadata.GetMetadata<OpenEndpoint>()!.Why)));
        Assert.All(open, e => Assert.NotNull(e.Metadata.GetMetadata<IAllowAnonymous>()));
        // The contract browser exists in Development only (this host); outside it the two routes are not mapped at all.
        Assert.All(open, e => Assert.Matches("^(/health/|/api/v1/setup/|/api/v1/shared/maps/|/openapi/|/scalar)", e.RoutePattern.RawText!));
        // Nothing is both.
        Assert.DoesNotContain(endpoints, e => e.Metadata.GetMetadata<RequiredRight>() is not null && e.Metadata.GetMetadata<IAllowAnonymous>() is not null);
    }

    /// <summary>The matrix, endpoint by endpoint: whoever lacks the right an endpoint names is refused before it does anything.</summary>
    [Fact]
    public async Task Every_endpoint_refuses_a_caller_whose_role_lacks_its_right_and_a_caller_without_access()
    {
        var tokens = new Dictionary<AccessRole, string>();
        foreach (var role in Enum.GetValues<AccessRole>()) tokens[role] = await ListedAsync(role);
        var stranger = TestTokens.User(_factory.Stranger());
        var checkedPairs = 0;

        foreach (var endpoint in _api.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>())
        {
            if (endpoint.Metadata.GetMetadata<RequiredRight>() is not { } required) continue;
            var path = "/" + string.Join('/', endpoint.RoutePattern.PathSegments.Select(s => string.Concat(s.Parts.Select(p => p switch
            {
                Microsoft.AspNetCore.Routing.Patterns.RoutePatternLiteralPart literal => literal.Content,
                Microsoft.AspNetCore.Routing.Patterns.RoutePatternParameterPart parameter =>
                    parameter.ParameterPolicies.Any(c => c.Content == "guid") ? Guid.NewGuid().ToString("D") : parameter.Name == "documentName" ? "v1" : "x",
                _ => "",
            }))));
            foreach (var method in endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? ["GET"])
            {
                Assert.Equal(HttpStatusCode.Unauthorized, (await Send(null, method, path)).StatusCode);
                var none = await Send(stranger, method, path);
                Assert.True(none.StatusCode == HttpStatusCode.Forbidden && await Code(none) == "no_access", $"{method} {path} for a stranger: {(int)none.StatusCode}");

                foreach (var role in Enum.GetValues<AccessRole>().Where(r => !RightsMatrix.Allows(r, required.Right)))
                {
                    var refused = await Send(tokens[role], method, path);
                    Assert.True(refused.StatusCode == HttpStatusCode.Forbidden && await Code(refused) == "right_required",
                        $"{method} {path} needs {required.Right}; {role} got {(int)refused.StatusCode}");
                    checkedPairs++;
                }
            }
        }

        Assert.True(checkedPairs > 30, $"only {checkedPairs} endpoint × role pairs were refused");
    }

    [Fact]
    public async Task A_data_manager_updates_data_and_maintains_the_database_and_sees_no_users_settings_or_audit()
    {
        var manager = await ListedAsync(AccessRole.DataManager);

        foreach (var allowed in new[] { "/api/v1/admin/data-status", "/api/v1/admin/database", "/api/v1/admin/jobs", "/api/v1/search?q=king" })
        {
            Assert.Equal(HttpStatusCode.OK, (await Send(manager, "GET", allowed)).StatusCode);
        }

        foreach (var refused in new[] { "/api/v1/admin/users", "/api/v1/admin/settings", "/api/v1/admin/credentials", "/api/v1/admin/audit", "/api/v1/admin/account-deletions" })
        {
            var response = await Send(manager, "GET", refused);
            Assert.Equal((HttpStatusCode.Forbidden, "right_required"), (response.StatusCode, await Code(response)));
        }

        var access = await Get(manager, "/api/v1/access");
        Assert.Equal((true, "data-manager"), (access.GetProperty("hasAccess").GetBoolean(), access.GetProperty("role").GetString()));
        Assert.Equal(["use-app", "run-data-updates", "run-maintenance"], access.GetProperty("rights").EnumerateArray().Select(r => r.GetString()));
        var me = await Get(manager, "/api/v1/me");
        Assert.Equal((false, "data-manager", 3), (me.GetProperty("isAdministrator").GetBoolean(), me.GetProperty("role").GetString(), me.GetProperty("rights").GetArrayLength()));
    }

    [Fact]
    public async Task Signing_in_without_being_on_the_list_leaves_no_account_behind()
    {
        // The web tier's sign-in callback asks for /me (which makes the account of a listed caller); a stranger's sign-in makes nothing —
        // so no later upgrade could ever mistake them for somebody who was let in.
        var subject = _factory.Stranger("no-account");
        var token = TestTokens.User(subject);

        foreach (var (method, path) in new[] { ("GET", "/api/v1/me"), ("GET", "/api/v1/access"), ("GET", "/api/v1/me/maps"), ("POST", "/api/v1/me/export"), ("DELETE", "/api/v1/me") })
        {
            var refused = await Send(token, method, path);
            if (path != "/api/v1/access") Assert.Equal((HttpStatusCode.Forbidden, "no_access"), (refused.StatusCode, await Code(refused)));
        }

        Assert.Equal(0L, await _factory.Database.ScalarAsync<long>($"SELECT count(*) FROM personal.user_account WHERE subject = '{subject}'"));
        Assert.Equal(0L, await _factory.Database.ScalarAsync<long>($"SELECT count(*) FROM access.user_entry WHERE subject = '{subject}'"));
        Assert.Equal(0L, await _factory.Database.ScalarAsync<long>($"SELECT count(*) FROM admin.account_deletion WHERE subject = '{subject}'"));
    }

    [Fact]
    public async Task The_first_request_of_an_invited_account_makes_it_active_and_a_disabled_one_is_told_exactly_what_a_stranger_is_told()
    {
        var subject = _factory.Stranger("invited");
        var token = TestTokens.User(subject);
        var entry = await _factory.AccessStore.EnsureListedAsync("first.sign.in@example.org", subject, AccessRole.User, "test", Guid.NewGuid(), DateTimeOffset.UtcNow, default);
        var admin = TestTokens.Admin();

        // /access is the first call the web tier makes: it binds the invitation.
        var access = await Get(token, "/api/v1/access");
        Assert.Equal((true, "user"), (access.GetProperty("hasAccess").GetBoolean(), access.GetProperty("role").GetString()));
        var listed = (await Get(admin, "/api/v1/admin/users")).GetProperty("users").EnumerateArray().Single(u => u.GetProperty("id").GetGuid() == entry.Id);
        Assert.Equal(("active", "user", false), (listed.GetProperty("status").GetString(), listed.GetProperty("role").GetString(), listed.GetProperty("isYou").GetBoolean()));
        Assert.Contains((await Get(admin, "/api/v1/admin/audit?limit=200")).EnumerateArray(),
            a => a.GetProperty("action").GetString() == "user_first_sign_in" && a.GetProperty("target").GetString() == $"user:{entry.Id}");

        Assert.Equal(HttpStatusCode.OK, (await Send(admin, "PUT", $"/api/v1/admin/users/{entry.Id}/status", new { status = "disabled" })).StatusCode);

        var disabled = await Send(token, "GET", "/api/v1/search?q=king");
        var stranger = await Send(TestTokens.User(_factory.Stranger()), "GET", "/api/v1/search?q=king");
        Assert.Equal(HttpStatusCode.Forbidden, disabled.StatusCode);
        Assert.Equal(await Body(stranger), await Body(disabled)); // no oracle: "disabled" and "never heard of you" read the same
        Assert.Equal("""{"hasAccess":false,"role":null,"rights":[]}""", await (await Send(token, "GET", "/api/v1/access")).Content.ReadAsStringAsync());
        Assert.Equal(await (await Send(TestTokens.User(_factory.Stranger()), "GET", "/api/v1/access")).Content.ReadAsStringAsync(),
            await (await Send(token, "GET", "/api/v1/access")).Content.ReadAsStringAsync());

        // A sign-in never switches a disabled user back on; an administrator does.
        Assert.Equal(HttpStatusCode.OK, (await Send(admin, "PUT", $"/api/v1/admin/users/{entry.Id}/status", new { status = "active" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Send(token, "GET", "/api/v1/search?q=king")).StatusCode);

        // Removed: no access, and the address can be invited again.
        Assert.Equal(HttpStatusCode.NoContent, (await Send(admin, "DELETE", $"/api/v1/admin/users/{entry.Id}")).StatusCode);
        Assert.Equal("no_access", await Code(await Send(token, "GET", "/api/v1/search?q=king")));
    }

    [Fact]
    public async Task An_administrator_from_the_list_invites_changes_and_removes_and_every_change_is_audited_without_the_address_or_the_password()
    {
        var administrator = await ListedAsync(AccessRole.Administrator);
        var address = $"invited.{Guid.NewGuid():N}@example.org";

        var invited = await Send(administrator, "POST", "/api/v1/admin/users", new { email = $"  {address.ToUpperInvariant()} ", role = "data-manager" });
        Assert.Equal(HttpStatusCode.Created, invited.StatusCode);
        Assert.Equal("no-store", invited.Headers.CacheControl?.ToString());
        var body = (await invited.Content.ReadFromJsonAsync<JsonElement>(Web))!;
        var user = body.GetProperty("user");
        var id = user.GetProperty("id").GetGuid();
        var password = body.GetProperty("temporaryPassword").GetString()!;
        Assert.Equal((address, "invited", "data-manager", "pending"),
            (user.GetProperty("email").GetString(), user.GetProperty("status").GetString(), user.GetProperty("role").GetString(), user.GetProperty("account").GetString()));
        Assert.Matches("^[2-9A-HJ-NP-Z]{5}(-[2-9A-HJ-NP-Z]{5}){3}$", password); // rule temporary-password-v1: 100 bits

        // The worker's job: the entry in the clear, the address and the password only encrypted.
        var payload = await _factory.Database.ScalarAsync<string>($"SELECT payload::text FROM ops.job WHERE kind = 'invite-account' AND payload ->> 'entryId' = '{id}'");
        Assert.DoesNotContain(address, payload, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(1L, await _factory.Database.ScalarAsync<long>(
            $"SELECT count(*) FROM ops.job WHERE kind = 'invite-account' AND payload ->> 'entryId' = '{id}' AND encrypted_payload IS NOT NULL AND state = 'queued'"));
        Assert.Equal(0L, await _factory.Database.ScalarAsync<long>(
            $"SELECT count(*) FROM ops.job WHERE position('{password}' in coalesce(payload::text, '') || coalesce(result::text, '')) > 0"));
        var encrypted = await _factory.Database.ScalarAsync<byte[]>($"SELECT encrypted_payload FROM ops.job WHERE kind = 'invite-account' AND payload ->> 'entryId' = '{id}'");
        Assert.DoesNotContain(password, System.Text.Encoding.Latin1.GetString(encrypted), StringComparison.Ordinal);
        Assert.DoesNotContain(address, System.Text.Encoding.Latin1.GetString(encrypted), StringComparison.OrdinalIgnoreCase);

        Assert.Equal("already_listed", await Code(await Send(administrator, "POST", "/api/v1/admin/users", new { email = address, role = "user" }), HttpStatusCode.Conflict));
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(administrator, "POST", "/api/v1/admin/users", new { email = "not an address", role = "user" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(administrator, "POST", "/api/v1/admin/users", new { email = "other@example.org", role = "owner" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(administrator, "POST", "/api/v1/admin/users", new { role = "user" })).StatusCode);

        var reissued = await Send(administrator, "POST", $"/api/v1/admin/users/{id}/password");
        Assert.Equal(HttpStatusCode.OK, reissued.StatusCode);
        var second = (await reissued.Content.ReadFromJsonAsync<JsonElement>(Web)).GetProperty("temporaryPassword").GetString()!;
        Assert.NotEqual(password, second);

        var changed = await Send(administrator, "PUT", $"/api/v1/admin/users/{id}/role", new { role = "user" });
        Assert.Equal("user", (await changed.Content.ReadFromJsonAsync<JsonElement>(Web)).GetProperty("role").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(administrator, "PUT", $"/api/v1/admin/users/{id}/role", new { role = "root" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(administrator, "PUT", $"/api/v1/admin/users/{id}/status", new { status = "invited" })).StatusCode);
        // An invitation is removed, not disabled (rule user-list-v1).
        Assert.Equal("not_applicable", await Code(await Send(administrator, "PUT", $"/api/v1/admin/users/{id}/status", new { status = "disabled" }), HttpStatusCode.Conflict));
        Assert.Equal(HttpStatusCode.NoContent, (await Send(administrator, "DELETE", $"/api/v1/admin/users/{id}")).StatusCode);

        // An id that is nobody's — also somebody else's kind of id — is simply not found.
        foreach (var (method, path, content) in new (string, string, object?)[]
                 {
                     ("DELETE", $"/api/v1/admin/users/{id}", null),
                     ("PUT", $"/api/v1/admin/users/{id}/role", new { role = "user" }),
                     ("PUT", $"/api/v1/admin/users/{id}/status", new { status = "disabled" }),
                     ("POST", $"/api/v1/admin/users/{id}/password", null),
                 })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await Send(administrator, method, path, content)).StatusCode);
        }

        var audit = (await Get(administrator, "/api/v1/admin/audit?limit=200")).EnumerateArray().Where(a => a.GetProperty("target").GetString() == $"user:{id}").ToList();
        Assert.Equal(["user_invited", "user_password_reissued", "user_role_changed", "user_removed"], audit.Select(a => a.GetProperty("action").GetString()).Reverse());
        Assert.Equal(("data-manager", "user"), (audit[1].GetProperty("oldValue").GetString(), audit[1].GetProperty("newValue").GetString()));
        var everything = string.Join('\n', audit.Select(a => a.GetRawText())) + string.Join('\n', _factory.Logs);
        Assert.DoesNotContain(password, everything, StringComparison.Ordinal);
        Assert.DoesNotContain(second, everything, StringComparison.Ordinal);
        Assert.DoesNotContain(address, string.Join('\n', audit.Select(a => a.GetRawText())), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Nobody_changes_their_own_access_and_the_list_shows_which_row_is_theirs()
    {
        var subject = _factory.Stranger("own");
        var me = await _factory.AccessStore.EnsureListedAsync(null, subject, AccessRole.Administrator, "test", Guid.NewGuid(), DateTimeOffset.UtcNow, default);
        var token = TestTokens.User(subject);

        var mine = (await Get(token, "/api/v1/admin/users")).GetProperty("users").EnumerateArray().Single(u => u.GetProperty("id").GetGuid() == me.Id);
        Assert.True(mine.GetProperty("isYou").GetBoolean());

        foreach (var (method, path, content) in new (string, string, object?)[]
                 {
                     ("PUT", $"/api/v1/admin/users/{me.Id}/role", new { role = "user" }),
                     ("PUT", $"/api/v1/admin/users/{me.Id}/status", new { status = "disabled" }),
                     ("DELETE", $"/api/v1/admin/users/{me.Id}", null),
                 })
        {
            Assert.Equal("own_access", await Code(await Send(token, method, path, content), HttpStatusCode.Conflict));
        }

        Assert.Equal(HttpStatusCode.OK, (await Send(token, "GET", "/api/v1/admin/users")).StatusCode);
    }

    [Fact]
    public async Task The_list_answer_carries_the_matrix_as_the_rule_has_it()
    {
        var list = await Get(TestTokens.Admin(), "/api/v1/admin/users");

        Assert.Equal(("keycloak", true), (list.GetProperty("provider").GetString(), list.GetProperty("createsAccounts").GetBoolean()));
        Assert.Equal(Enum.GetValues<AccessRight>().Select(AccessNames.Of), list.GetProperty("allRights").EnumerateArray().Select(r => r.GetString()));
        foreach (var row in list.GetProperty("matrix").EnumerateArray())
        {
            var role = AccessNames.ParseRole(row.GetProperty("role").GetString())!.Value;
            Assert.Equal(RightsMatrix.RightsOf(role).Select(AccessNames.Of), row.GetProperty("rights").EnumerateArray().Select(r => r.GetString()));
        }

        Assert.Equal(3, list.GetProperty("matrix").GetArrayLength());
    }

    /// <summary>A stranger whose token claims an invited address is still a stranger here: this provider kind binds by subject only.</summary>
    [Fact]
    public async Task An_address_claim_captures_no_invitation_where_invitations_are_bound_by_subject()
    {
        var address = $"victim.{Guid.NewGuid():N}@example.org";
        Assert.Equal(HttpStatusCode.Created, (await Send(TestTokens.Admin(), "POST", "/api/v1/admin/users", new { email = address, role = "administrator" })).StatusCode);
        var attacker = TestTokens.Create(_factory.Stranger("attacker"), address, ["offline_access"], claims: new() { ["email"] = address, ["email_verified"] = true });

        Assert.Equal("""{"hasAccess":false,"role":null,"rights":[]}""", await (await Send(attacker, "GET", "/api/v1/access")).Content.ReadAsStringAsync());
        Assert.Equal("no_access", await Code(await Send(attacker, "GET", "/api/v1/admin/users")));
    }

    /// <summary>With External ID the entry is the invitation: bound by a verified address, and only when the operator has named the proof.</summary>
    [Theory]
    [InlineData(null, null, true, false)]           // nothing configured: the address claim is not trusted
    [InlineData("email_verified", null, false, false)] // proof claim named, token says unverified
    [InlineData("email_verified", null, true, true)]
    [InlineData(null, "true", false, true)]         // the operator states the provider only issues verified addresses
    public async Task With_external_id_an_invitation_is_bound_by_a_verified_address_only(string? verifiedClaim, string? providerVerifies, bool tokenSaysVerified, bool binds)
    {
        var external = _api.WithWebHostBuilder(b =>
        {
            b.UseSetting("Access:Provider", "entra-external-id");
            if (verifiedClaim is not null) b.UseSetting("Access:AddressVerifiedClaim", verifiedClaim);
            if (providerVerifies is not null) b.UseSetting("Access:ProviderVerifiesAddress", providerVerifies);
        });
        var address = $"guest.{Guid.NewGuid():N}@example.org";
        var invited = await Send(TestTokens.Admin(), "POST", "/api/v1/admin/users", new { email = address, role = "user" }, external);
        Assert.Equal(HttpStatusCode.Created, invited.StatusCode);
        var body = await invited.Content.ReadFromJsonAsync<JsonElement>(Web);
        // No account is made here and no password exists: the provider's own sign-up is the way in.
        Assert.Equal((JsonValueKind.Null, "none"), (body.GetProperty("temporaryPassword").ValueKind, body.GetProperty("user").GetProperty("account").GetString()));
        Assert.Equal(0L, await _factory.Database.ScalarAsync<long>(
            $"SELECT count(*) FROM ops.job WHERE kind = 'invite-account' AND payload ->> 'entryId' = '{body.GetProperty("user").GetProperty("id").GetGuid()}'"));

        var guest = TestTokens.Create(_factory.Stranger("guest"), null, [], claims: new() { ["email"] = address.ToUpperInvariant(), ["email_verified"] = tokenSaysVerified });
        var access = await (await Send(guest, "GET", "/api/v1/access", client: external)).Content.ReadFromJsonAsync<JsonElement>(Web);

        Assert.Equal(binds, access.GetProperty("hasAccess").GetBoolean());
        // Bound once: afterwards the entry is that account's, whatever address another token carries.
        var other = TestTokens.Create(_factory.Stranger("other"), null, [], claims: new() { ["email"] = address, ["email_verified"] = true });
        var second = await (await Send(other, "GET", "/api/v1/access", client: external)).Content.ReadFromJsonAsync<JsonElement>(Web);
        Assert.Equal(!binds && verifiedClaim is not null, second.GetProperty("hasAccess").GetBoolean());
    }

    /// <summary>The break-glass account: Administrator by the provider's role whatever the list says — the way back in.</summary>
    [Fact]
    public async Task The_break_glass_account_is_administrator_without_being_on_the_list()
    {
        var breakGlass = TestTokens.Create(_factory.Stranger("break-glass"), "break-glass", ["sonstellation-admin"]);

        var access = await Get(breakGlass, "/api/v1/access");

        Assert.Equal((true, "administrator", 7), (access.GetProperty("hasAccess").GetBoolean(), access.GetProperty("role").GetString(), access.GetProperty("rights").GetArrayLength()));
        Assert.Equal(HttpStatusCode.OK, (await Send(breakGlass, "GET", "/api/v1/admin/users")).StatusCode);
        // The role in another claim, or another role, is nothing.
        Assert.Equal("no_access", await Code(await Send(TestTokens.Create(_factory.Stranger(), "x", ["sonstellation-admin"], rolesClaim: "realm_roles"), "GET", "/api/v1/admin/users")));
    }

    private async Task<string> ListedAsync(AccessRole role)
    {
        var subject = _factory.Stranger(AccessNames.Of(role));
        await _factory.AccessStore.EnsureListedAsync(null, subject, role, "test", Guid.NewGuid(), DateTimeOffset.UtcNow, default);
        var token = TestTokens.User(subject);
        Assert.Equal(HttpStatusCode.OK, (await Send(token, "GET", "/api/v1/access")).StatusCode); // the first sign-in
        return token;
    }

    private async Task<JsonElement> Get(string token, string path)
    {
        var response = await Send(token, "GET", path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>(Web);
    }

    private static async Task<string?> Code(HttpResponseMessage response, HttpStatusCode? expected = null)
    {
        if (expected is { } status) Assert.Equal(status, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Web)).GetProperty("code").GetString();
    }

    /// <summary>The body without the per-request trace id.</summary>
    private static async Task<string> Body(HttpResponseMessage response)
    {
        var json = await response.Content.ReadFromJsonAsync<JsonElement>(Web);
        return string.Join('|', json.EnumerateObject().Where(p => p.Name != "traceId").Select(p => $"{p.Name}={p.Value.GetRawText()}"));
    }

    private async Task<HttpResponseMessage> Send(string? token, string method, string path, object? body = null, WebApplicationFactory<Program>? client = null)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), new Uri(path, UriKind.Relative));
        if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null) request.Content = JsonContent.Create(body);
        return await (client ?? _api).CreateClient().SendAsync(request);
    }
}

/// <summary>Rule access-guard-v1 through the API on a list of its own: the last active administrator stays, whoever asks — also themselves leaving.</summary>
[Trait("Category", "Docker")]
public sealed class LastAdministratorApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task The_only_active_administrator_cannot_be_demoted_disabled_removed_or_leave_until_there_is_another()
    {
        var breakGlass = TestTokens.Admin();
        var (ann, annToken) = await AdministratorAsync("ann");

        var row = (await Get(breakGlass, "/api/v1/admin/users")).GetProperty("users").EnumerateArray().Single(u => u.GetProperty("id").GetGuid() == ann);
        Assert.True(row.GetProperty("isLastAdministrator").GetBoolean());
        foreach (var (method, path, content) in new (string, string, object?)[]
                 {
                     ("PUT", $"/api/v1/admin/users/{ann}/role", new { role = "data-manager" }),
                     ("PUT", $"/api/v1/admin/users/{ann}/status", new { status = "disabled" }),
                     ("DELETE", $"/api/v1/admin/users/{ann}", null),
                 })
        {
            // Not even the break-glass account: it is a way in, not a second administrator on the list.
            Assert.Equal((HttpStatusCode.Conflict, "last_administrator"), await Refusal(await Send(breakGlass, method, path, content)));
        }

        // "Delete my account" from the last administrator: refused, and nothing of theirs is gone.
        Assert.Equal(HttpStatusCode.OK, (await Send(annToken, "GET", "/api/v1/me")).StatusCode);
        Assert.Equal((HttpStatusCode.Conflict, "last_administrator"), await Refusal(await Send(annToken, "DELETE", "/api/v1/me")));
        Assert.Equal(1L, await factory.Database.ScalarAsync<long>("SELECT count(*) FROM personal.user_account WHERE subject LIKE 'ann-%'"));
        Assert.Equal(0L, await factory.Database.ScalarAsync<long>("SELECT count(*) FROM admin.account_deletion"));

        // An invited administrator is not one yet.
        var bob = factory.Stranger("bob");
        await factory.AccessStore.EnsureListedAsync(null, bob, AccessRole.Administrator, "test", Guid.NewGuid(), DateTimeOffset.UtcNow, default);
        Assert.Equal((HttpStatusCode.Conflict, "last_administrator"), await Refusal(await Send(breakGlass, "PUT", $"/api/v1/admin/users/{ann}/role", new { role = "user" })));

        // Once the second one has signed in, the first may go — and then the second is the last.
        Assert.Equal(HttpStatusCode.OK, (await Send(TestTokens.User(bob), "GET", "/api/v1/access")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Send(annToken, "DELETE", "/api/v1/me")).StatusCode);
        Assert.Equal(0L, await factory.Database.ScalarAsync<long>($"SELECT count(*) FROM access.user_entry WHERE id = '{ann}'"));
        Assert.Equal((HttpStatusCode.Forbidden, "no_access"), await Refusal(await Send(annToken, "GET", "/api/v1/me")));
        Assert.Equal((HttpStatusCode.Conflict, "last_administrator"), await Refusal(await Send(TestTokens.User(bob), "DELETE", "/api/v1/me")));
    }

    private async Task<(Guid Id, string Token)> AdministratorAsync(string prefix)
    {
        var subject = factory.Stranger(prefix);
        var entry = await factory.AccessStore.EnsureListedAsync(null, subject, AccessRole.Administrator, "test", Guid.NewGuid(), DateTimeOffset.UtcNow, default);
        var token = TestTokens.User(subject);
        Assert.Equal(HttpStatusCode.OK, (await Send(token, "GET", "/api/v1/access")).StatusCode);
        return (entry.Id, token);
    }

    private async Task<JsonElement> Get(string token, string path) => await (await Send(token, "GET", path)).Content.ReadFromJsonAsync<JsonElement>(Web);

    private static async Task<(HttpStatusCode, string?)> Refusal(HttpResponseMessage response) =>
        (response.StatusCode, (await response.Content.ReadFromJsonAsync<JsonElement>(Web)).GetProperty("code").GetString());

    private async Task<HttpResponseMessage> Send(string? token, string method, string path, object? body = null)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), new Uri(path, UriKind.Relative));
        if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null) request.Content = JsonContent.Create(body);
        return await factory.CreateClient().SendAsync(request);
    }
}
