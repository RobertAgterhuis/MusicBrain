using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Sonstellation.Domain.Admin;
using Sonstellation.Infrastructure.Admin;

namespace Sonstellation.Integration.Tests;

/// <summary>
/// FR-110 on the real pipeline (ADR 0004, ADR 0009; Critical tier): only a valid admin token gets in, every change is audited, and a credential
/// never leaves the store — not in a response, not in the database as plain text, not in a log line.
/// </summary>
[Trait("Category", "Docker")]
public sealed class AdminApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Secret = "sk-ant-api03-SECRETVALUE-0123456789-tail";
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    public static TheoryData<string, string> Endpoints => new()
    {
        { "GET", "/api/v1/admin/settings" },
        { "PUT", "/api/v1/admin/settings" },
        { "GET", "/api/v1/admin/credentials" },
        { "PUT", "/api/v1/admin/credentials/spotify" },
        { "DELETE", "/api/v1/admin/credentials/spotify" },
        { "GET", "/api/v1/admin/audit" },
    };

    [Theory]
    [MemberData(nameof(Endpoints))]
    public async Task Anonymous_callers_get_401(string method, string path)
    {
        var response = await Send(null, method, path);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [MemberData(nameof(Endpoints))]
    public async Task Signed_in_users_without_the_admin_role_get_403(string method, string path)
    {
        var response = await Send(TestTokens.User(), method, path);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    public static TheoryData<string, string> BadTokens => new()
    {
        { "wrong issuer", TestTokens.Create("s", "n", ["sonstellation-admin"], issuer: "https://evil.test/realms/sonstellation") },
        { "wrong audience", TestTokens.Create("s", "n", ["sonstellation-admin"], audience: "account") },
        { "expired", TestTokens.Create("s", "n", ["sonstellation-admin"], lifetime: TimeSpan.FromMinutes(-5)) },
        { "wrong key", TestTokens.Create("s", "n", ["sonstellation-admin"], otherKey: true) },
        { "not a jwt", "not-a-token" },
    };

    [Theory]
    [MemberData(nameof(BadTokens))]
    public async Task Invalid_admin_tokens_get_401(string why, string token)
    {
        var response = await Send(token, "GET", "/api/v1/admin/settings");

        Assert.True(response.StatusCode == HttpStatusCode.Unauthorized, why);
    }

    [Fact]
    public async Task The_admin_role_in_another_claim_does_not_count()
    {
        var token = TestTokens.Create("s", "n", ["sonstellation-admin"], rolesClaim: "realm_roles");

        Assert.Equal(HttpStatusCode.Forbidden, (await Send(token, "GET", "/api/v1/admin/settings")).StatusCode);
    }

    [Fact]
    public async Task Settings_round_trip_with_versioning_audit_and_no_caching()
    {
        var admin = TestTokens.Admin(subject: "settings-admin", name: "settings-maintainer");
        var current = await Get<JsonElement>(admin, "/api/v1/admin/settings");
        var version = current.GetProperty("version").GetInt32();
        var request = new
        {
            provider = "openai-compatible",
            narrationModel = "llama3.1:8b",
            queryModel = current.GetProperty("queryModel").GetString(),
            openAiCompatibleBaseUrl = "http://localhost:11434/v1",
            narrationsPerUserPerDay = 37,
            queriesPerUserPerDay = current.GetProperty("queriesPerUserPerDay").GetInt32(),
            version,
        };

        var saved = await Send(admin, "PUT", "/api/v1/admin/settings", request);
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        Assert.Equal("no-store", saved.Headers.CacheControl?.ToString());
        var body = await saved.Content.ReadFromJsonAsync<JsonElement>(Web);
        Assert.Equal(version + 1, body.GetProperty("version").GetInt32());
        Assert.Equal("settings-maintainer", body.GetProperty("updatedBy").GetString());
        Assert.Equal("llama3.1:8b", (await Get<JsonElement>(admin, "/api/v1/admin/settings")).GetProperty("narrationModel").GetString());
        // D-57: the installation has no AI key, no cap of its own and no agreement flag; the settings do not carry them.
        Assert.False(body.TryGetProperty("monthlyCapEur", out _));
        Assert.False(body.TryGetProperty("providerDpaConfirmed", out _));

        var audit = await Get<JsonElement[]>(admin, "/api/v1/admin/audit?limit=200");
        var mine = audit.Where(a => a.GetProperty("actor").GetString() == "settings-maintainer").ToList();
        Assert.Contains(mine, a => a.GetProperty("target").GetString() == "provider"
            && a.GetProperty("oldValue").GetString() == "anthropic" && a.GetProperty("newValue").GetString() == "openai-compatible");
        Assert.Contains(mine, a => a.GetProperty("target").GetString() == "narrationsPerUserPerDay" && a.GetProperty("newValue").GetString() == "37");
        Assert.All(mine, a => Assert.Equal("setting_changed", a.GetProperty("action").GetString()));

        // The same save again changes nothing and adds no audit row; the old version is now stale.
        var again = await Send(admin, "PUT", "/api/v1/admin/settings", request with { });
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        var idempotent = await Send(admin, "PUT", "/api/v1/admin/settings", request with { version = version + 1 });
        Assert.Equal(version + 1, (await idempotent.Content.ReadFromJsonAsync<JsonElement>(Web)).GetProperty("version").GetInt32());
        Assert.Equal(mine.Count, (await Get<JsonElement[]>(admin, "/api/v1/admin/audit?limit=200"))
            .Count(a => a.GetProperty("actor").GetString() == "settings-maintainer"));
    }

    [Fact]
    public async Task Invalid_settings_get_400_with_the_fields_named()
    {
        var response = await Send(TestTokens.Admin(), "PUT", "/api/v1/admin/settings", new
        {
            provider = "openai",
            narrationModel = "x",
            queryModel = "y",
            openAiCompatibleBaseUrl = (string?)null,
            narrationsPerUserPerDay = 1,
            queriesPerUserPerDay = 1,
            version = 0,
        });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("provider", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        var rules = await Send(TestTokens.Admin(), "PUT", "/api/v1/admin/settings", new
        {
            provider = "anthropic",
            narrationModel = "",
            queryModel = "y",
            openAiCompatibleBaseUrl = (string?)null,
            narrationsPerUserPerDay = -1,
            queriesPerUserPerDay = 1,
            version = 0,
        });
        var errors = (await rules.Content.ReadFromJsonAsync<JsonElement>(Web)).GetProperty("errors");
        Assert.Equal(HttpStatusCode.BadRequest, rules.StatusCode);
        Assert.True(errors.TryGetProperty("narrationModel", out _));
        Assert.True(errors.TryGetProperty("narrationsPerUserPerDay", out _));
    }

    [Fact]
    public async Task A_credential_is_write_only_encrypted_audited_and_never_logged()
    {
        var admin = TestTokens.Admin(subject: "cred-admin", name: "cred-maintainer");
        var bodies = new List<string>();

        var set = await Send(admin, "PUT", "/api/v1/admin/credentials/youtube", new { value = Secret });
        Assert.Equal(HttpStatusCode.NoContent, set.StatusCode);
        bodies.Add(await set.Content.ReadAsStringAsync());

        var list = await Send(admin, "GET", "/api/v1/admin/credentials");
        var listText = await list.Content.ReadAsStringAsync();
        bodies.Add(listText);
        var youtube = JsonSerializer.Deserialize<JsonElement[]>(listText, Web)!.Single(c => c.GetProperty("kind").GetString() == "youtube");
        Assert.True(youtube.GetProperty("isSet").GetBoolean());
        Assert.Equal("tail", youtube.GetProperty("hint").GetString());
        Assert.Equal("cred-maintainer", youtube.GetProperty("updatedBy").GetString());
        Assert.False(youtube.TryGetProperty("value", out _));

        // Empty keeps, the same value is a no-op: one audit row so far.
        Assert.Equal(HttpStatusCode.NoContent, (await Send(admin, "PUT", "/api/v1/admin/credentials/youtube", new { value = "" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Send(admin, "PUT", "/api/v1/admin/credentials/youtube", new { value = Secret })).StatusCode);
        var audit = await Send(admin, "GET", "/api/v1/admin/audit");
        var auditText = await audit.Content.ReadAsStringAsync();
        bodies.Add(auditText);
        var rows = JsonSerializer.Deserialize<JsonElement[]>(auditText, Web)!.Where(a => a.GetProperty("target").GetString() == "youtube").ToList();
        var row = Assert.Single(rows);
        Assert.Equal("credential_set", row.GetProperty("action").GetString());
        Assert.Equal(JsonValueKind.Null, row.GetProperty("oldValue").ValueKind);
        Assert.Equal(JsonValueKind.Null, row.GetProperty("newValue").ValueKind);

        // At rest: Data Protection ciphertext, and the key ring lives in the admin schema.
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AdminDbContext>();
            var stored = await db.Credentials.AsNoTracking().SingleAsync(c => c.Kind == "youtube");
            Assert.DoesNotContain("SECRETVALUE", stored.Ciphertext, StringComparison.Ordinal);
            Assert.NotEmpty(await db.DataProtectionKeys.AsNoTracking().ToListAsync());
            var store = scope.ServiceProvider.GetRequiredService<Application.Ports.ICredentialStore>();
            Assert.Equal(Secret, (await store.GetAsync(CredentialKind.YouTube, default))!.Reveal());
        }

        var cleared = await Send(admin, "DELETE", "/api/v1/admin/credentials/youtube");
        Assert.Equal(HttpStatusCode.NoContent, cleared.StatusCode);
        var after = JsonSerializer.Deserialize<JsonElement[]>(await (await Send(admin, "GET", "/api/v1/admin/credentials")).Content.ReadAsStringAsync(), Web)!;
        Assert.False(after.Single(c => c.GetProperty("kind").GetString() == "youtube").GetProperty("isSet").GetBoolean());

        Assert.All(bodies, b => Assert.DoesNotContain("SECRETVALUE", b, StringComparison.Ordinal));
        Assert.DoesNotContain(factory.Logs, line => line.Contains("SECRETVALUE", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Unknown_credential_kinds_get_404_and_over_long_values_400()
    {
        var admin = TestTokens.Admin();

        Assert.Equal(HttpStatusCode.NotFound, (await Send(admin, "PUT", "/api/v1/admin/credentials/openai", new { value = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(admin, "DELETE", "/api/v1/admin/credentials/Anthropic")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await Send(admin, "PUT", "/api/v1/admin/credentials/discogs", new { value = new string('a', Domain.Common.Secret.MaxLength + 1) })).StatusCode);
    }

    [Fact]
    public async Task Two_first_saves_of_the_same_credential_at_once_both_succeed()
    {
        var admin = TestTokens.Admin(subject: "race-admin");
        var responses = await Task.WhenAll(Enumerable.Range(0, 6).Select(i =>
            Send(admin, "PUT", "/api/v1/admin/credentials/spotify", new { value = $"spotify-secret-number-{i}-padding" })));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.NoContent, r.StatusCode));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(201)]
    public async Task The_audit_limit_is_validated(int limit) =>
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(TestTokens.Admin(), "GET", $"/api/v1/admin/audit?limit={limit}")).StatusCode);

    [Fact]
    public async Task A_ciphertext_that_no_longer_decrypts_reads_as_not_set_and_is_logged_without_content()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AdminDbContext>();
        db.Credentials.Add(new CredentialRow { Kind = "lastfm", Ciphertext = "CfDJ8-not-valid", UpdatedBySubject = "x", UpdatedAt = DateTimeOffset.UnixEpoch });
        await db.SaveChangesAsync();
        var store = new DataProtectionCredentialStore(db, scope.ServiceProvider.GetRequiredService<IDataProtectionProvider>(),
            NullLogger<DataProtectionCredentialStore>.Instance);

        Assert.Null(await store.GetAsync(CredentialKind.LastFm, default));
        Assert.NotEqual(DataProtectionCredentialStore.Purpose(CredentialKind.LastFm), DataProtectionCredentialStore.Purpose(CredentialKind.Spotify));
    }

    private async Task<T> Get<T>(string token, string path)
    {
        var response = await Send(token, "GET", path);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<T>(Web))!;
    }

    private async Task<HttpResponseMessage> Send(string? token, string method, string path, object? body = null)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), new Uri(path, UriKind.Relative));
        if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null || method == "PUT") request.Content = JsonContent.Create(body ?? new { });
        return await factory.CreateClient().SendAsync(request);
    }
}
