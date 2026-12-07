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
/// D-51 against a real Keycloak 26.8 with the repository's realm file: the user is created with the marker attribute (declared in the realm's
/// user profile, or Keycloak would drop it), the password policy refuses a short password without leaving a user behind, the role is granted,
/// an existing account is reported as existing, and a wrong bootstrap password is <c>identity_refused</c>.
/// </summary>
[Trait("Category", "Docker")]
public sealed class KeycloakAdminClientTests : IAsyncLifetime
{
    private const string AdminPassword = "integration-test-only";

    private readonly IContainer _keycloak = new ContainerBuilder("quay.io/keycloak/keycloak:26.8.2@sha256:7e66a96e4739239070aeaf72e4c5decf0f7f682cfc725b9f7ea2b336eaba38b3")
        .WithEnvironment("KC_BOOTSTRAP_ADMIN_USERNAME", "admin")
        .WithEnvironment("KC_BOOTSTRAP_ADMIN_PASSWORD", AdminPassword)
        .WithEnvironment("AUTH_KEYCLOAK_SECRET", "integration-test-only-secret")
        .WithEnvironment("SONSTELLATION_PUBLIC_URL", "http://localhost:3000")
        .WithResourceMapping(File.ReadAllBytes(Path.Combine(RepoRoot(), "infra", "keycloak", "realm-sonstellation.json")), FilePath.Of("/opt/keycloak/data/import/realm-sonstellation.json"))
        .WithCommand("start-dev", "--import-realm")
        .WithPortBinding(8080, true)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(r => r.ForPort(8080).ForPath("/realms/sonstellation")))
        .Build();

    public Task InitializeAsync() => _keycloak.StartAsync();

    public Task DisposeAsync() => _keycloak.DisposeAsync().AsTask();

    private Uri Origin => new($"http://{_keycloak.Hostname}:{_keycloak.GetMappedPublicPort(8080)}/");

    private KeycloakAdminClient Client(string password = AdminPassword) =>
        new(new HttpClient(KeycloakAdminClient.CreateHandler()), new KeycloakAdminOptions(Origin, "sonstellation", "sonstellation-admin", "admin", password),
            TimeProvider.System);

    [Fact]
    public async Task The_first_admin_is_created_marked_with_its_job_and_granted_the_admin_role()
    {
        var client = Client();
        var job = Guid.NewGuid();

        var id = await client.CreateUserAsync("robert@example.org", "correct horse battery", job, default);
        await client.GrantAdminRoleAsync(id, default);

        Assert.Equal(new IdentityUser(id, job.ToString("D")), await client.FindByUserNameAsync("robert@example.org", default));
        Assert.Null(await client.FindByUserNameAsync("robert@example", default)); // exact match only
        using var http = new HttpClient();
        var token = await AdminTokenAsync(http);
        using var roles = new HttpRequestMessage(HttpMethod.Get, new Uri(Origin, $"admin/realms/sonstellation/users/{id}/role-mappings/realm"));
        roles.Headers.Authorization = new("Bearer", token);
        var mapped = await (await http.SendAsync(roles)).Content.ReadFromJsonAsync<List<Role>>();
        Assert.Contains(mapped!, r => r.Name == "sonstellation-admin");

        await client.SetPasswordAsync(id, "another long password", default);
        await Assert.ThrowsAsync<IdentityAdminException>(() => client.SetPasswordAsync(id, "short", default));
        var again = await Assert.ThrowsAsync<IdentityAdminException>(() => client.CreateUserAsync("robert@example.org", "correct horse battery", Guid.NewGuid(), default));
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
    public async Task The_whole_job_runs_against_keycloak_and_a_rerun_adopts_the_same_account()
    {
        var protector = new Protector();
        var runner = new FirstAdminJobRunner(Client(), protector);
        var first = new Lease(protector.Protect(SetupService.FirstAdminPurpose, new FirstAdminPayload("again@example.org", "correct horse battery").ToJson()));
        await runner.RunAsync(first, default);

        var second = new Lease(protector.Protect(SetupService.FirstAdminPurpose, new FirstAdminPayload("again@example.org", "a different password").ToJson()));
        await runner.RunAsync(second, default);

        Assert.Equal(first.Result, second.Result);
    }

    [Fact]
    public async Task A_wrong_bootstrap_password_is_identity_refused()
    {
        var refused = await Assert.ThrowsAsync<IdentityAdminException>(() => Client("wrong password").FindByUserNameAsync("robert@example.org", default));

        Assert.Equal(JobErrorCodes.IdentityRefused, refused.ErrorCode);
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

    internal sealed class Protector : IJobPayloadProtector
    {
        public byte[] Protect(string purpose, string plaintext) => System.Text.Encoding.UTF8.GetBytes(purpose + "|" + plaintext);

        public string Unprotect(string purpose, byte[] ciphertext) => System.Text.Encoding.UTF8.GetString(ciphertext)[(purpose.Length + 1)..];
    }

    internal sealed class Lease(byte[]? secret) : IJobLease
    {
        public JobRecord Job { get; } = new(Guid.NewGuid(), Guid.NewGuid(), 0, JobKind.FirstAdmin, null, JobState.Running, null, [], 0, null, 0, 1, null,
            "setup", DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, null, null, null, "{}", null);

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
        _stub.Redirect("/realms/master/protocol/openid-connect/token", "http://evil.example/steal");
        var client = new KeycloakAdminClient(new HttpClient(KeycloakAdminClient.CreateHandler()),
            new KeycloakAdminOptions(_stub.BaseUri, "sonstellation", "sonstellation-admin", "admin", "pw"), TimeProvider.System);

        var failed = await Assert.ThrowsAsync<IdentityAdminException>(() => client.FindByUserNameAsync("robert@example.org", default));

        Assert.Equal(JobErrorCodes.IdentityUnavailable, failed.ErrorCode);
        Assert.Single(_stub.Requests);
    }

    [Fact]
    public async Task Without_configuration_the_job_fails_with_configuration_missing()
    {
        var client = new KeycloakAdminClient(new HttpClient(), null, TimeProvider.System);

        var failed = await Assert.ThrowsAsync<JobFailedException>(() => client.FindByUserNameAsync("robert@example.org", default));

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

            var failed = await Assert.ThrowsAsync<IdentityAdminException>(() => client.FindByUserNameAsync("robert@example.org", default));

            Assert.Equal(JobErrorCodes.IdentityUnavailable, failed.ErrorCode);
        }
        finally
        {
            KeycloakAdminClient.Backoff = saved;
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
            ["KEYCLOAK_ADMIN"] = "admin",
            ["KEYCLOAK_ADMIN_PASSWORD"] = "pw",
        }).Build();

        if (ok)
        {
            var options = KeycloakAdminOptions.FromConfiguration(configuration)!;
            Assert.Equal(("sonstellation", "sonstellation-admin"), (options.Realm, options.AdminRole));
            Assert.DoesNotContain("pw", options.ToString(), StringComparison.Ordinal);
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
