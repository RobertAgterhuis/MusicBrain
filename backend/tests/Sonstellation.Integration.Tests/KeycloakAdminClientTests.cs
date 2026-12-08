using System.Net.Http.Json;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Microsoft.Extensions.Configuration;
using Sonstellation.Application.Ops;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Ops;
using Sonstellation.Infrastructure.Ops;

namespace Sonstellation.Integration.Tests;

/// <summary>
/// D-51 (refined) against a real Keycloak 26.8 with the repository's realm file, through the scoped setup client: the user is created with the
/// marker attribute (declared in the realm's user profile, or Keycloak would drop it), the password policy refuses a short password without
/// leaving a user behind, the role is granted, an existing account is reported as existing, a wrong client secret is <c>identity_refused</c>;
/// the setup client can do nothing beyond users, and once it has given its access up a fresh token is refused (403) for everything.
/// Every test gets its own Keycloak (xUnit makes an instance per test), because giving access up cannot be undone.
/// </summary>
[Trait("Category", "Docker")]
public sealed class KeycloakAdminClientTests : IAsyncLifetime
{
    private const string AdminPassword = "integration-test-only";
    private const string SetupSecret = "integration-test-only-setup-secret";
    private const string InvitationsSecret = "integration-test-only-invitations-secret";

    private readonly IContainer _keycloak = new ContainerBuilder("quay.io/keycloak/keycloak:26.8.2@sha256:7e66a96e4739239070aeaf72e4c5decf0f7f682cfc725b9f7ea2b336eaba38b3")
        .WithEnvironment("KC_BOOTSTRAP_ADMIN_USERNAME", "admin")
        .WithEnvironment("KC_BOOTSTRAP_ADMIN_PASSWORD", AdminPassword)
        .WithEnvironment("AUTH_KEYCLOAK_SECRET", "integration-test-only-secret")
        .WithEnvironment("SONSTELLATION_SETUP_CLIENT_SECRET", SetupSecret)
        .WithEnvironment("SONSTELLATION_INVITATIONS_CLIENT_SECRET", InvitationsSecret)
        .WithEnvironment("SONSTELLATION_PUBLIC_URL", "http://localhost:3000")
        .WithResourceMapping(File.ReadAllBytes(Path.Combine(RepoRoot(), "infra", "keycloak", "realm-sonstellation.json")), FilePath.Of("/opt/keycloak/data/import/realm-sonstellation.json"))
        .WithCommand("start-dev", "--import-realm")
        .WithPortBinding(8080, true)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(r => r.ForPort(8080).ForPath("/realms/sonstellation")))
        .Build();

    public Task InitializeAsync() => _keycloak.StartAsync();

    public Task DisposeAsync() => _keycloak.DisposeAsync().AsTask();

    private Uri Origin => new($"http://{_keycloak.Hostname}:{_keycloak.GetMappedPublicPort(8080)}/");

    private KeycloakAdminClient Client(string secret = SetupSecret) =>
        new(new HttpClient(KeycloakAdminClient.CreateHandler()),
            new KeycloakAdminOptions(Origin, "sonstellation", "sonstellation-admin", KeycloakAdminOptions.DefaultClientId, secret), TimeProvider.System);

    private KeycloakAdminClient Invitations(string secret = InvitationsSecret) =>
        new(new HttpClient(KeycloakAdminClient.CreateHandler()),
            new KeycloakAdminOptions(Origin, "sonstellation", "sonstellation-admin", KeycloakAdminOptions.InvitationsClientId, secret), TimeProvider.System);

    private async Task<string> TokenAsync(HttpClient http, string clientId, string secret)
    {
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "client_credentials",
            ["client_id"] = clientId,
            ["client_secret"] = secret,
        });
        var response = await http.PostAsync(new Uri(Origin, "realms/sonstellation/protocol/openid-connect/token"), form);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>()).GetProperty("access_token").GetString()!;
    }

    /// <summary>D-60: the invited person's account — made for one list entry, with a password Keycloak makes them change at the first sign-in.</summary>
    [Fact]
    public async Task An_invited_account_is_created_for_its_entry_with_a_temporary_password_that_must_be_changed()
    {
        var client = Invitations();
        var entry = Guid.NewGuid();

        var id = await client.CreateAsync("invited@example.org", "Temporary-password-1234", entry, default);

        // Verified in Keycloak's eyes: an administrator of this installation typed the address and hands the password over in person.
        Assert.Equal(new InvitationAccount(id, entry, true), await client.FindAsync("invited@example.org", default));
        Assert.Null(await client.FindAsync("invited@example", default)); // exact match only
        using var http = new HttpClient();
        var admin = await AdminTokenAsync(http);
        var user = await GetAsync<System.Text.Json.JsonElement>(http, admin, $"admin/realms/sonstellation/users/{id}");
        Assert.True(user.GetProperty("enabled").GetBoolean());
        Assert.Contains("UPDATE_PASSWORD", user.GetProperty("requiredActions").EnumerateArray().Select(a => a.GetString()));
        Assert.DoesNotContain(await GetAsync<List<Role>>(http, admin, $"admin/realms/sonstellation/users/{id}/role-mappings/realm"), r => r.Name == "sonstellation-admin");

        await client.SetTemporaryPasswordAsync(id, "Another-temporary-5678", default);
        var after = await GetAsync<System.Text.Json.JsonElement>(http, admin, $"admin/realms/sonstellation/users/{id}");
        Assert.Contains("UPDATE_PASSWORD", after.GetProperty("requiredActions").EnumerateArray().Select(a => a.GetString()));
    }

    /// <summary>An account somebody else made is found with whoever's marker it carries — never taken for an entry's own — and with what Keycloak says about its address.</summary>
    [Fact]
    public async Task An_account_the_invitations_did_not_make_is_found_with_its_own_marker_and_keycloaks_word_on_the_address()
    {
        var setupJob = Guid.NewGuid();
        var id = await Client().CreateUserAsync("existing@example.org", "correct horse battery", setupJob, default);

        // Setup's account: the marker holds setup's job id, which the runner compares with the entry's id and so never takes for its own.
        Assert.Equal(new InvitationAccount(id, setupJob, true), await Invitations().FindAsync("existing@example.org", default));

        // An account made in the Keycloak console, its address never verified: no marker, not verified — the runner will not link it.
        using var http = new HttpClient();
        using var create = new HttpRequestMessage(HttpMethod.Post, new Uri(Origin, "admin/realms/sonstellation/users"))
        {
            Content = JsonContent.Create(new { username = "console@example.org", email = "console@example.org", enabled = true, emailVerified = false }),
        };
        create.Headers.Authorization = new("Bearer", await AdminTokenAsync(http));
        Assert.Equal(System.Net.HttpStatusCode.Created, (await http.SendAsync(create)).StatusCode);

        var console = await Invitations().FindAsync("CONSOLE@example.org", default);
        Assert.Equal(((Guid?)null, false), (console!.CreatedFor, console.AddressVerified));
    }

    /// <summary>Rule list-address-v1's source: the address of an account by its id, for entries adopted without one.</summary>
    [Fact]
    public async Task The_address_of_an_account_is_read_by_its_id_whether_or_not_it_is_verified_and_a_missing_account_has_none()
    {
        var invited = await Invitations().CreateAsync("Adopted@Example.org", "Temporary-password-1234", Guid.NewGuid(), default);
        using var http = new HttpClient();
        var token = await AdminTokenAsync(http);
        async Task<string> ConsoleUserAsync(object body)
        {
            using var create = new HttpRequestMessage(HttpMethod.Post, new Uri(Origin, "admin/realms/sonstellation/users")) { Content = JsonContent.Create(body) };
            create.Headers.Authorization = new("Bearer", token);
            using var created = await http.SendAsync(create);
            Assert.Equal(System.Net.HttpStatusCode.Created, created.StatusCode);
            return created.Headers.Location!.Segments[^1];
        }

        // Made in the console, its address never verified: read all the same — it is shown, it binds nothing.
        var console = await ConsoleUserAsync(new { username = "console@example.org", email = "console@example.org", enabled = true, emailVerified = false });

        Assert.Equal("adopted@example.org", await Invitations().FindAddressAsync(invited, default));
        Assert.Equal("console@example.org", await Invitations().FindAddressAsync(console, default));
        Assert.Null(await Invitations().FindAddressAsync(Guid.NewGuid().ToString("D"), default));
        // An id is one path segment, whatever it holds.
        Assert.Null(await Invitations().FindAddressAsync("../clients", default));

        Assert.True(Invitations().Issues("http://localhost:8081/realms/sonstellation"));
        Assert.True(Invitations().Issues("https://id.example.org/auth/realms/sonstellation/"));
        Assert.False(Invitations().Issues("https://id.example.org/realms/sonstellation-test"));
        Assert.False(Invitations().Issues("https://id.example.org/realms/other"));
        Assert.False(Invitations().Issues("https://login.example.org/00000000-0000-0000-0000-000000000000/v2.0"));
        Assert.False(Invitations().Issues(" "));
        Assert.False(new KeycloakAdminClient(new HttpClient(), null, TimeProvider.System).Issues("http://localhost:8081/realms/sonstellation"));
    }

    [Fact]
    public async Task The_invitations_client_keeps_its_access_when_setup_gives_its_own_up()
    {
        await Client().RevokeSetupAccessAsync(default);

        var id = await Invitations().CreateAsync("later@example.org", "Temporary-password-1234", Guid.NewGuid(), default);

        Assert.NotNull(await Invitations().FindAsync("later@example.org", default));
        Assert.False(string.IsNullOrEmpty(id));
    }

    [Theory]
    [InlineData("admin/realms/sonstellation/clients")]
    [InlineData("admin/realms/sonstellation/roles")]
    [InlineData("admin/realms/sonstellation/events")]
    [InlineData("admin/realms/master/users")]
    public async Task The_invitations_client_reaches_nothing_but_the_realms_users(string path)
    {
        using var http = new HttpClient();
        var token = await TokenAsync(http, KeycloakAdminOptions.InvitationsClientId, InvitationsSecret);
        using var users = new HttpRequestMessage(HttpMethod.Get, new Uri(Origin, "admin/realms/sonstellation/users?max=1"));
        users.Headers.Authorization = new("Bearer", token);
        Assert.Equal(System.Net.HttpStatusCode.OK, (await http.SendAsync(users)).StatusCode);

        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(Origin, path));
        request.Headers.Authorization = new("Bearer", token);

        Assert.Contains((await http.SendAsync(request)).StatusCode, new[] { System.Net.HttpStatusCode.Forbidden, System.Net.HttpStatusCode.Unauthorized });
    }

    [Fact]
    public async Task A_wrong_invitations_secret_is_identity_refused_and_never_echoed()
    {
        var refused = await Assert.ThrowsAsync<IdentityAdminException>(() => Invitations("wrong secret").FindAsync("invited@example.org", default));

        Assert.Equal(JobErrorCodes.IdentityRefused, refused.ErrorCode);
        Assert.DoesNotContain("wrong secret", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_first_admin_is_created_marked_with_its_job_and_granted_the_admin_role()
    {
        var client = Client();
        var job = Guid.NewGuid();

        var id = await client.CreateUserAsync("maintainer@example.org", "correct horse battery", job, default);
        await client.GrantAdminRoleAsync(id, default);

        Assert.Equal(new IdentityUser(id, job.ToString("D")), await client.FindByUserNameAsync("maintainer@example.org", default));
        Assert.Null(await client.FindByUserNameAsync("maintainer@example", default)); // exact match only
        using var http = new HttpClient();
        var token = await AdminTokenAsync(http);
        using var roles = new HttpRequestMessage(HttpMethod.Get, new Uri(Origin, $"admin/realms/sonstellation/users/{id}/role-mappings/realm"));
        roles.Headers.Authorization = new("Bearer", token);
        var mapped = await (await http.SendAsync(roles)).Content.ReadFromJsonAsync<List<Role>>();
        Assert.Contains(mapped!, r => r.Name == "sonstellation-admin");

        await client.SetPasswordAsync(id, "another long password", default);
        await Assert.ThrowsAsync<IdentityAdminException>(() => client.SetPasswordAsync(id, "short", default));
        var again = await Assert.ThrowsAsync<IdentityAdminException>(() => client.CreateUserAsync("maintainer@example.org", "correct horse battery", Guid.NewGuid(), default));
        Assert.Equal(JobErrorCodes.UserExists, again.ErrorCode);
    }

    [Fact]
    public async Task The_realm_password_policy_refuses_a_short_password_and_leaves_no_user()
    {
        var client = Client();

        var refused = await Assert.ThrowsAsync<IdentityAdminException>(() => client.CreateUserAsync("short@example.org", "too short", Guid.NewGuid(), default));

        Assert.Equal(JobErrorCodes.PasswordPolicy, refused.ErrorCode);
        Assert.Null(await client.FindByUserNameAsync("short@example.org", default));
    }

    [Fact]
    public async Task The_whole_job_adopts_an_account_of_an_earlier_attempt_then_gives_its_access_up_and_a_later_job_succeeds_without_creating_anything()
    {
        var protector = new Protector();
        var installation = new Installation();
        var list = new Sonstellation.Application.Tests.FakeAccessStore();
        var runner = new FirstAdminJobRunner(Client(), protector, installation, list, new Ids(), TimeProvider.System);
        // An earlier attempt created the account and died before it recorded it.
        var earlier = await Client().CreateUserAsync("again@example.org", "correct horse battery", Guid.NewGuid(), default);

        var first = new Lease(protector.Protect(SetupService.FirstAdminPurpose, new FirstAdminPayload("again@example.org", "a different password").ToJson()));
        await runner.RunAsync(first, default);

        Assert.Equal($$"""{"userId":"{{earlier}}"}""", first.Result);
        Assert.True(installation.AdminRecorded);
        using var http = new HttpClient();
        var admin = await AdminTokenAsync(http);
        // D-60: the administrator is the user list's — bound by this account's subject — and holds no role in Keycloak (that one is the
        // break-glass account's alone).
        var listed = Assert.Single(list.Entries);
        Assert.Equal(("again@example.org", Sonstellation.Domain.Access.AccessRole.Administrator, earlier), (listed.Email, listed.Role, listed.Subject));
        Assert.DoesNotContain(await GetAsync<List<Role>>(http, admin, $"admin/realms/sonstellation/users/{earlier}/role-mappings/realm"), r => r.Name == "sonstellation-admin");

        // C-M1: the access is gone for good. A job after that (the first one was cut off before it could report, say) used to be refused
        // for ever, and setup could not be finished; with the account on record it succeeds and touches no user.
        var second = new Lease(protector.Protect(SetupService.FirstAdminPurpose, new FirstAdminPayload("other@example.org", "correct horse battery").ToJson()));
        await runner.RunAsync(second, default);
        Assert.Null(second.Result);
        Assert.Empty(await GetAsync<List<Role>>(http, admin, "admin/realms/sonstellation/users?exact=true&username=other%40example.org"));

        // Without the record the same job is refused, as before: nothing but the record opens this path.
        var unrecorded = new FirstAdminJobRunner(Client(), protector, new Installation(), new Sonstellation.Application.Tests.FakeAccessStore(), new Ids(), TimeProvider.System);
        var refused = await Assert.ThrowsAsync<JobFailedException>(() => unrecorded.RunAsync(
            new Lease(protector.Protect(SetupService.FirstAdminPurpose, new FirstAdminPayload("other@example.org", "correct horse battery").ToJson())), default));
        Assert.Equal(JobErrorCodes.IdentityRefused, refused.ErrorCode);
    }

    [Fact]
    public async Task The_worker_gives_the_access_up_once_setup_is_completed_also_when_no_first_admin_job_ever_ran()
    {
        // S-M2 / C-L9: an adopted installation, or one whose first-admin job failed at the revocation.
        var installation = new Installation { Phase = InstallationPhase.Completed };
        var revoker = new SetupAccessRevoker(installation, Client(), TimeProvider.System);

        Assert.Equal(SetupAccessCheck.Revoked, (await revoker.RunIfDueAsync(default)).Check);

        using var http = new HttpClient();
        using var users = new HttpRequestMessage(HttpMethod.Get, new Uri(Origin, "admin/realms/sonstellation/users?max=1"));
        users.Headers.Authorization = new("Bearer", await SetupTokenAsync(http));
        Assert.Equal(System.Net.HttpStatusCode.Forbidden, (await http.SendAsync(users)).StatusCode);
        // A later worker start finds it gone already: success again, not a failure.
        Assert.Equal(SetupAccessCheck.Revoked, (await new SetupAccessRevoker(installation, Client(), TimeProvider.System).RunIfDueAsync(default)).Check);
        // A secret the realm does not know cannot be checked: reported, never taken for "revoked".
        Assert.Equal(new SetupAccessOutcome(SetupAccessCheck.Failed, JobErrorCodes.IdentityRefused),
            await new SetupAccessRevoker(installation, Client("wrong secret"), TimeProvider.System).RunIfDueAsync(default));
    }

    [Fact]
    public async Task After_giving_its_access_up_the_setup_client_is_refused_everything_it_could_do_before()
    {
        var client = Client();
        var id = await client.CreateUserAsync("before@example.org", "correct horse battery", Guid.NewGuid(), default);

        await client.RevokeSetupAccessAsync(default);

        foreach (var attempt in new Func<Task>[]
                 {
                     () => client.CreateUserAsync("after@example.org", "correct horse battery", Guid.NewGuid(), default),
                     () => client.FindByUserNameAsync("before@example.org", default),
                     () => client.SetPasswordAsync(id, "another long password", default),
                     () => client.GrantAdminRoleAsync(id, default),
                 })
        {
            Assert.Equal(JobErrorCodes.IdentityRefused, (await Assert.ThrowsAsync<IdentityAdminException>(attempt)).ErrorCode);
        }

        using var http = new HttpClient();
        var setup = await SetupTokenAsync(http);
        using var create = new HttpRequestMessage(HttpMethod.Post, new Uri(Origin, "admin/realms/sonstellation/users"))
        {
            Content = JsonContent.Create(new { username = "raw@example.org", enabled = true }),
        };
        create.Headers.Authorization = new("Bearer", setup);
        Assert.Equal(System.Net.HttpStatusCode.Forbidden, (await http.SendAsync(create)).StatusCode);

        var admin = await AdminTokenAsync(http);
        Assert.Empty(await GetAsync<List<Role>>(http, admin, "admin/realms/sonstellation/users?exact=true&username=after%40example.org"));
        Assert.Empty(await GetAsync<List<Role>>(http, admin, "admin/realms/sonstellation/users?exact=true&username=raw%40example.org"));
        var account = Assert.Single(await GetAsync<List<Account>>(http, admin,
            "admin/realms/sonstellation/users?exact=true&username=service-account-sonstellation-setup"));
        var left = await GetAsync<System.Text.Json.JsonElement>(http, admin, $"admin/realms/sonstellation/users/{account.Id}/role-mappings");
        Assert.False(left.TryGetProperty("clientMappings", out var clients) && clients.TryGetProperty("realm-management", out _));

        await client.RevokeSetupAccessAsync(default); // giving up twice is harmless
    }

    [Theory]
    [InlineData("admin/realms/sonstellation/clients")]
    [InlineData("admin/realms/sonstellation")]
    [InlineData("admin/realms/sonstellation/roles")]
    [InlineData("admin/realms/sonstellation/roles/sonstellation-admin")]
    [InlineData("admin/realms/sonstellation/events")]
    [InlineData("admin/realms/master/users")]
    [InlineData("admin/realms")]
    public async Task The_setup_client_reaches_nothing_but_the_realms_users(string path)
    {
        using var http = new HttpClient();
        var setup = await SetupTokenAsync(http);
        using var users = new HttpRequestMessage(HttpMethod.Get, new Uri(Origin, "admin/realms/sonstellation/users?max=1"));
        users.Headers.Authorization = new("Bearer", setup);
        Assert.Equal(System.Net.HttpStatusCode.OK, (await http.SendAsync(users)).StatusCode);

        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(Origin, path));
        request.Headers.Authorization = new("Bearer", setup);
        var response = await http.SendAsync(request);

        // 403, or 401 (a token of this realm is nothing in another realm). The realm itself answers any of its administrators with a name
        // card (measured on 26.8: realm, displayName, registrationEmailAsUsername, bruteForceProtected, locales, organizationsEnabled) —
        // Keycloak's stripped representation, never its settings, clients or users.
        if (response.StatusCode is System.Net.HttpStatusCode.Forbidden or System.Net.HttpStatusCode.Unauthorized) return;
        Assert.True(path is "admin/realms/sonstellation" or "admin/realms", path);
        var body = System.Text.Json.JsonElement.Parse(await response.Content.ReadAsStringAsync());
        var card = body.ValueKind == System.Text.Json.JsonValueKind.Array ? Assert.Single(body.EnumerateArray()) : body;
        Assert.Equal("sonstellation", card.GetProperty("realm").GetString());
        Assert.Subset(RealmCard, card.EnumerateObject().Select(p => p.Name).ToHashSet());
    }

    private static readonly HashSet<string> RealmCard =
        ["realm", "displayName", "registrationEmailAsUsername", "bruteForceProtected", "supportedLocales", "defaultLocale", "organizationsEnabled"];

    [Fact]
    public async Task The_setup_client_has_no_browser_or_password_flows()
    {
        using var http = new HttpClient();
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "password",
            ["client_id"] = KeycloakAdminOptions.DefaultClientId,
            ["client_secret"] = SetupSecret,
            ["username"] = "admin",
            ["password"] = AdminPassword,
        });

        var response = await http.PostAsync(new Uri(Origin, "realms/sonstellation/protocol/openid-connect/token"), form);

        Assert.False(response.IsSuccessStatusCode);
    }

    [Fact]
    public async Task A_wrong_client_secret_is_identity_refused()
    {
        var refused = await Assert.ThrowsAsync<IdentityAdminException>(() => Client("wrong secret").FindByUserNameAsync("maintainer@example.org", default));

        Assert.Equal(JobErrorCodes.IdentityRefused, refused.ErrorCode);
        Assert.DoesNotContain("wrong secret", refused.Message, StringComparison.Ordinal);
    }

    private async Task<string> SetupTokenAsync(HttpClient http)
    {
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "client_credentials",
            ["client_id"] = KeycloakAdminOptions.DefaultClientId,
            ["client_secret"] = SetupSecret,
        });
        var response = await http.PostAsync(new Uri(Origin, "realms/sonstellation/protocol/openid-connect/token"), form);
        return (await response.Content.ReadFromJsonAsync<Dictionary<string, object>>())!["access_token"].ToString()!;
    }

    private async Task<T> GetAsync<T>(HttpClient http, string token, string path)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(Origin, path));
        request.Headers.Authorization = new("Bearer", token);
        var response = await http.SendAsync(request);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    private async Task<string> AdminTokenAsync(HttpClient http)
    {
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "password",
            ["client_id"] = "admin-cli",
            ["username"] = "admin",
            ["password"] = AdminPassword,
        });
        var response = await http.PostAsync(new Uri(Origin, "realms/master/protocol/openid-connect/token"), form);
        return (await response.Content.ReadFromJsonAsync<Dictionary<string, object>>())!["access_token"].ToString()!;
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "global.json"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repository root (global.json) not found.");
    }

    private sealed record Role(string Name);

    private sealed record Account(string Id);

    private sealed class Ids : IIdGenerator
    {
        public Guid NewId() => Guid.NewGuid();
    }

    private sealed class Installation : IInstallationStore
    {
        public InstallationPhase Phase { get; init; } = InstallationPhase.InProgress;
        public bool AdminRecorded { get; private set; }

        public Task<InstallationState> GetAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new InstallationState(Phase, null, false, AdminRecorded ? DateTimeOffset.UtcNow : null));

        public Task RecordAdminCreatedAsync(CancellationToken cancellationToken)
        {
            AdminRecorded = true;
            return Task.CompletedTask;
        }

        public Task<bool> WhileOpenAsync(Func<CancellationToken, Task> change, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task MarkInProgressAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<bool> CompleteAsync(Func<CancellationToken, Task<bool>> ready, Sonstellation.Domain.Admin.AuditEntry audit, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<bool> AdoptIfImportedAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<bool> CatalogueImportedAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    internal sealed class Protector : IJobPayloadProtector
    {
        public byte[] Protect(string purpose, string plaintext) => System.Text.Encoding.UTF8.GetBytes(purpose + "|" + plaintext);

        public string Unprotect(string purpose, byte[] ciphertext) => System.Text.Encoding.UTF8.GetString(ciphertext)[(purpose.Length + 1)..];
    }

    internal sealed class Lease(byte[]? secret) : IJobLease
    {
        public JobRecord Job { get; } = new(Guid.NewGuid(), Guid.NewGuid(), 0, JobKind.FirstAdmin, null, JobState.Running, null, [], 0, null, 0, 1, null,
            "setup", DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, null, null, null, "{}", null);

        public string? Result { get; private set; }

        public Task<byte[]?> ReadEncryptedPayloadAsync(CancellationToken cancellationToken) => Task.FromResult(secret);

        public Task<LeaseStatus> HeartbeatAsync(CancellationToken cancellationToken) => Task.FromResult(LeaseStatus.Held);

        public Task ReportAsync(JobProgress progress, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task StepDoneAsync(string stepName, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task SetResultAsync(string result, CancellationToken cancellationToken)
        {
            Result = result;
            return Task.CompletedTask;
        }

        public Task LogAsync(JobLogLevel level, string message, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task CompleteAsync(JobOutcome outcome, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task ReleaseAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}

#pragma warning disable CA1001 // The stub is disposed in IAsyncLifetime.DisposeAsync.
/// <summary>The Keycloak client's transport rules without Docker: no redirects, only the configured origin, configuration checks.</summary>
public sealed class KeycloakAdminTransportTests : IAsyncLifetime
{
    private readonly SourceStub _stub = new();

    public Task InitializeAsync() => _stub.StartAsync();

    public Task DisposeAsync() => _stub.DisposeAsync().AsTask();

    [Fact]
    public async Task A_redirect_is_never_followed()
    {
        _stub.Redirect("/realms/sonstellation/protocol/openid-connect/token", "http://evil.example/steal");
        var client = new KeycloakAdminClient(new HttpClient(KeycloakAdminClient.CreateHandler()),
            new KeycloakAdminOptions(_stub.BaseUri, "sonstellation", "sonstellation-admin", "admin", "pw"), TimeProvider.System);

        var failed = await Assert.ThrowsAsync<IdentityAdminException>(() => client.FindByUserNameAsync("maintainer@example.org", default));

        Assert.Equal(JobErrorCodes.IdentityUnavailable, failed.ErrorCode);
        Assert.Single(_stub.Requests);
    }

    /// <summary>
    /// A 404 on the token endpoint is no refusal of a secret: nothing at that address is the realm (a wrong port, another service). Found
    /// when an empty port in a developer's environment made the address <c>http://localhost:</c> and the message blamed the client's secret.
    /// </summary>
    [Fact]
    public async Task An_address_that_has_no_such_realm_is_named_as_that_and_not_as_a_refused_secret()
    {
        var client = new KeycloakAdminClient(new HttpClient(KeycloakAdminClient.CreateHandler()),
            new KeycloakAdminOptions(_stub.BaseUri, "sonstellation", "sonstellation-admin", "invitations", "the-secret"), TimeProvider.System);

        var failed = await Assert.ThrowsAsync<IdentityAdminException>(() => client.FindAsync("somebody@example.org", default));

        Assert.Equal(JobErrorCodes.IdentityRefused, failed.ErrorCode);
        Assert.Contains($"No Keycloak realm \"sonstellation\" at {_stub.BaseUri.GetLeftPart(UriPartial.Authority)}", failed.Message, StringComparison.Ordinal);
        Assert.Contains("Keycloak__AdminUrl", failed.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("secret in .env", failed.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("the-secret", failed.Message, StringComparison.Ordinal);
    }

    /// <summary>What a realm with other settings than ours may answer (ours makes the address the user name, so these cannot be made there).</summary>
    [Fact]
    public async Task The_address_of_an_account_is_its_email_else_a_user_name_that_is_one_and_only_of_the_account_asked_for()
    {
        _stub.Json("/realms/sonstellation/protocol/openid-connect/token", """{"access_token":"stub-token","expires_in":60}""");
        const string users = "/admin/realms/sonstellation/users/";
        _stub.Json(users + "by-name", """{"id":"by-name","username":"Named@Example.org"}""");
        _stub.Json(users + "both", """{"id":"both","username":"login-name","email":"Both@Example.org"}""");
        _stub.Json(users + "nameless", """{"id":"nameless","username":"just-a-name"}""");
        _stub.Json(users + "bad-address", """{"id":"bad-address","username":"x","email":"not an address"}""");
        _stub.Json(users + "asked", """{"id":"somebody-else","username":"other@example.org","email":"other@example.org"}""");
        _stub.Json(users + "empty", "null");
        var client = new KeycloakAdminClient(new HttpClient(KeycloakAdminClient.CreateHandler()),
            new KeycloakAdminOptions(_stub.BaseUri, "sonstellation", "sonstellation-admin", "invitations", "pw"), TimeProvider.System);

        Assert.Equal("named@example.org", await client.FindAddressAsync("by-name", default));
        Assert.Equal("both@example.org", await client.FindAddressAsync("both", default));
        Assert.Null(await client.FindAddressAsync("nameless", default));
        Assert.Null(await client.FindAddressAsync("bad-address", default));
        Assert.Null(await client.FindAddressAsync("asked", default));
        Assert.Null(await client.FindAddressAsync("empty", default));
        Assert.Null(await client.FindAddressAsync("gone", default));
    }

    [Fact]
    public async Task Without_configuration_the_job_fails_with_configuration_missing()
    {
        var client = new KeycloakAdminClient(new HttpClient(), null, TimeProvider.System);

        var failed = await Assert.ThrowsAsync<JobFailedException>(() => client.FindByUserNameAsync("maintainer@example.org", default));

        Assert.Equal(JobErrorCodes.ConfigurationMissing, failed.ErrorCode);
    }

    [Fact]
    public async Task An_unreachable_keycloak_is_retried_and_then_identity_unavailable()
    {
        var saved = KeycloakAdminClient.Backoff;
        KeycloakAdminClient.Backoff = [TimeSpan.FromMilliseconds(10), TimeSpan.FromMilliseconds(10)];
        try
        {
            var client = new KeycloakAdminClient(new HttpClient(KeycloakAdminClient.CreateHandler()),
                new KeycloakAdminOptions(new Uri("http://127.0.0.1:9/"), "sonstellation", "sonstellation-admin", "admin", "pw"), TimeProvider.System);

            var failed = await Assert.ThrowsAsync<IdentityAdminException>(() => client.FindByUserNameAsync("maintainer@example.org", default));

            Assert.Equal(JobErrorCodes.IdentityUnavailable, failed.ErrorCode);
        }
        finally
        {
            KeycloakAdminClient.Backoff = saved;
        }
    }

    [Fact]
    public async Task A_keycloak_that_does_not_answer_in_time_is_retried_and_then_identity_unavailable_but_a_cancelled_job_stays_cancelled()
    {
        // C-L8: HttpClient reports its own timeout as a cancellation; that ended the job as "unexpected", without a retry.
        var saved = KeycloakAdminClient.Backoff;
        KeycloakAdminClient.Backoff = [TimeSpan.FromMilliseconds(10), TimeSpan.FromMilliseconds(10)];
        try
        {
            using var silent = new SilentHandler();
            using var http = new HttpClient(silent) { Timeout = TimeSpan.FromMilliseconds(100) };
            var client = new KeycloakAdminClient(http,
                new KeycloakAdminOptions(new Uri("http://keycloak.invalid/"), "sonstellation", "sonstellation-admin", "admin", "pw"), TimeProvider.System);

            var failed = await Assert.ThrowsAsync<IdentityAdminException>(() => client.FindByUserNameAsync("maintainer@example.org", default));

            Assert.Equal(JobErrorCodes.IdentityUnavailable, failed.ErrorCode);
            Assert.Equal(3, silent.Calls); // the first try and one per back-off step

            using var cancelled = new CancellationTokenSource();
            await cancelled.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.FindByUserNameAsync("maintainer@example.org", cancelled.Token));
        }
        finally
        {
            KeycloakAdminClient.Backoff = saved;
        }
    }

    private sealed class SilentHandler : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            await Task.Delay(Timeout.Infinite, cancellationToken);
            throw new InvalidOperationException("unreachable");
        }
    }

    [Theory]
    [InlineData("http://keycloak:8080", true)]
    [InlineData("http://keycloak:8080/", true)]
    [InlineData("http://keycloak:8080/auth", false)]
    [InlineData("http://user:pw@keycloak:8080", false)]
    [InlineData("ftp://keycloak", false)]
    [InlineData("http://keycloak:8080/?x=1", false)]
    [InlineData("keycloak:8080", false)]
    public void The_admin_url_must_be_a_plain_origin(string url, bool ok)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Keycloak:AdminUrl"] = url,
            ["Keycloak:SetupClientSecret"] = "a-secret-that-is-never-printed",
        }).Build();

        if (ok)
        {
            var options = KeycloakAdminOptions.FromConfiguration(configuration)!;
            Assert.Equal(("sonstellation", "sonstellation-admin", "sonstellation-setup"), (options.Realm, options.AdminRole, options.ClientId));
            Assert.DoesNotContain("never-printed", options.ToString(), StringComparison.Ordinal);
        }
        else
        {
            Assert.Throws<InvalidOperationException>(() => KeycloakAdminOptions.FromConfiguration(configuration));
        }
    }

    [Fact]
    public void Missing_credentials_leave_the_client_unconfigured()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Keycloak:AdminUrl"] = "http://keycloak:8080" })
            .Build();

        Assert.Null(KeycloakAdminOptions.FromConfiguration(configuration));
    }
}
#pragma warning restore CA1001
