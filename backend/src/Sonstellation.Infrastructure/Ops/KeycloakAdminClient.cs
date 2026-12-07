using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Configuration;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Ops;

namespace Sonstellation.Infrastructure.Ops;

/// <summary>
/// The worker's access to Keycloak's admin REST API (D-51): the bootstrap admin of the master realm, only in the worker, only for setup. The
/// API never gets these credentials (D-42).
/// </summary>
public sealed record KeycloakAdminOptions(Uri Origin, string Realm, string AdminRole, string Username, string Password)
{
    public const string SetupJobAttribute = "sonstellation_setup_job";

    /// <summary>
    /// <c>Keycloak__AdminUrl</c> (the internal origin, e.g. <c>http://keycloak:8080</c>), <c>KEYCLOAK_ADMIN</c> and <c>KEYCLOAK_ADMIN_PASSWORD</c>;
    /// null when any is missing (a first-admin job then fails with <c>configuration_missing</c>). The origin is the only place requests go: an
    /// absolute http(s) URL without user info, path, query or fragment.
    /// </summary>
    public static KeycloakAdminOptions? FromConfiguration(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var url = configuration["Keycloak:AdminUrl"];
        var username = configuration["KEYCLOAK_ADMIN"];
        var password = configuration["KEYCLOAK_ADMIN_PASSWORD"];
        if (string.IsNullOrWhiteSpace(url) || string.IsNullOrWhiteSpace(username) || string.IsNullOrEmpty(password)) return null;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var origin) || origin.Scheme is not ("http" or "https") || origin.UserInfo.Length > 0
            || origin.AbsolutePath != "/" || origin.Query.Length > 0 || origin.Fragment.Length > 0)
        {
            throw new InvalidOperationException("Keycloak__AdminUrl must be an origin such as http://keycloak:8080 (no path, user info, query or fragment).");
        }

        return new KeycloakAdminOptions(origin, configuration["Keycloak:Realm"] ?? "sonstellation", configuration["Keycloak:AdminRole"] ?? "sonstellation-admin",
            username, password);
    }

    /// <summary>Never print the password.</summary>
    public override string ToString() => $"KeycloakAdminOptions {{ Origin = {Origin}, Realm = {Realm}, AdminRole = {AdminRole}, Username = {Username} }}";
}

/// <summary>
/// <see cref="IIdentityAdmin"/> on Keycloak's admin REST API. Requests go only to the configured origin, never follow a redirect (the handler
/// has automatic redirects off and any 3xx is an error), and every call takes a fresh token from the master realm with the password grant of
/// <c>admin-cli</c> (setup makes a handful of calls; nothing is cached). Transient failures (connection, 5xx) are retried with back-off, because
/// Keycloak may still be starting when the worker gets the job. Errors carry stable codes and never Keycloak's text or the password.
/// </summary>
public sealed class KeycloakAdminClient(HttpClient http, KeycloakAdminOptions? options, TimeProvider time) : IIdentityAdmin
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    internal static TimeSpan[] Backoff { get; set; } = [TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(20)];

    /// <summary>The handler the client must use: no redirects, no cookies, no proxy surprises.</summary>
    public static HttpMessageHandler CreateHandler() => new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        ConnectTimeout = TimeSpan.FromSeconds(10),
    };

    public async Task<IdentityUser?> FindByUserNameAsync(string userName, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userName);
        var o = Options;
        using var response = await SendAsync(HttpMethod.Get,
            $"admin/realms/{Uri.EscapeDataString(o.Realm)}/users?exact=true&briefRepresentation=false&username={Uri.EscapeDataString(userName)}", null,
            cancellationToken).ConfigureAwait(false);
        Expect(response, HttpStatusCode.OK);
        var users = await response.Content.ReadFromJsonAsync<List<UserRepresentation>>(Json, cancellationToken).ConfigureAwait(false) ?? [];
        var user = users.FirstOrDefault(u => string.Equals(u.Username, userName, StringComparison.OrdinalIgnoreCase));
        if (user?.Id is null) return null;
        var marker = user.Attributes?.GetValueOrDefault(KeycloakAdminOptions.SetupJobAttribute)?.FirstOrDefault();
        return new IdentityUser(user.Id, string.IsNullOrEmpty(marker) ? null : marker);
    }

    public async Task<string> CreateUserAsync(string userName, string password, Guid setupJob, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userName);
        ArgumentException.ThrowIfNullOrEmpty(password);
        var o = Options;
        await RequireMarkerAttributeAsync(cancellationToken).ConfigureAwait(false);
        var body = new UserRepresentation
        {
            Username = userName,
            Email = userName,
            Enabled = true,
            EmailVerified = true,
            Attributes = new() { [KeycloakAdminOptions.SetupJobAttribute] = [setupJob.ToString("D")] },
            Credentials = [new CredentialRepresentation(password)],
            RequiredActions = [],
        };
        using var response = await SendAsync(HttpMethod.Post, $"admin/realms/{Uri.EscapeDataString(o.Realm)}/users", body, cancellationToken)
            .ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.Conflict) throw new IdentityAdminException(JobErrorCodes.UserExists, "Keycloak: the user exists.");
        await RefusePolicyAsync(response, cancellationToken).ConfigureAwait(false);
        Expect(response, HttpStatusCode.Created);
        var id = response.Headers.Location?.Segments.LastOrDefault()?.Trim('/');
        if (string.IsNullOrEmpty(id)) throw new IdentityAdminException(JobErrorCodes.IdentityUnavailable, "Keycloak did not name the new user.");
        return id;
    }

    public async Task SetPasswordAsync(string userId, string password, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        ArgumentException.ThrowIfNullOrEmpty(password);
        using var response = await SendAsync(HttpMethod.Put, $"{UserPath(userId)}/reset-password", new CredentialRepresentation(password), cancellationToken)
            .ConfigureAwait(false);
        await RefusePolicyAsync(response, cancellationToken).ConfigureAwait(false);
        Expect(response, HttpStatusCode.NoContent);
    }

    public async Task GrantAdminRoleAsync(string userId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        var o = Options;
        RoleRepresentation role;
        using (var lookup = await SendAsync(HttpMethod.Get, $"admin/realms/{Uri.EscapeDataString(o.Realm)}/roles/{Uri.EscapeDataString(o.AdminRole)}", null,
                   cancellationToken).ConfigureAwait(false))
        {
            Expect(lookup, HttpStatusCode.OK);
            role = await lookup.Content.ReadFromJsonAsync<RoleRepresentation>(Json, cancellationToken).ConfigureAwait(false)
                ?? throw new IdentityAdminException(JobErrorCodes.IdentityUnavailable, "Keycloak returned no role.");
        }

        using var response = await SendAsync(HttpMethod.Post, $"{UserPath(userId)}/role-mappings/realm", new[] { role }, cancellationToken).ConfigureAwait(false);
        Expect(response, HttpStatusCode.NoContent);
    }

    /// <summary>
    /// Keycloak drops attributes its user profile does not declare (unmanaged attributes are off). Without the marker a resumed job could never
    /// recognise the account it made, so creating is refused unless the realm declares it (infra/keycloak/realm-sonstellation.json does).
    /// </summary>
    private async Task RequireMarkerAttributeAsync(CancellationToken cancellationToken)
    {
        using var response = await SendAsync(HttpMethod.Get, $"admin/realms/{Uri.EscapeDataString(Options.Realm)}/users/profile", null, cancellationToken)
            .ConfigureAwait(false);
        Expect(response, HttpStatusCode.OK);
        var profile = await response.Content.ReadFromJsonAsync<UserProfileConfig>(Json, cancellationToken).ConfigureAwait(false);
        if (profile?.Attributes?.Any(a => a.Name == KeycloakAdminOptions.SetupJobAttribute) != true)
        {
            throw new IdentityAdminException(JobErrorCodes.ConfigurationMissing,
                $"The Keycloak realm does not declare the user attribute {KeycloakAdminOptions.SetupJobAttribute}; import infra/keycloak/realm-sonstellation.json.");
        }
    }

    private sealed record UserProfileConfig(List<UserProfileAttribute>? Attributes);

    private sealed record UserProfileAttribute(string? Name);

    private KeycloakAdminOptions Options => options
        ?? throw new JobFailedException(JobErrorCodes.ConfigurationMissing,
            "The worker has no Keycloak admin access: set Keycloak__AdminUrl, KEYCLOAK_ADMIN and KEYCLOAK_ADMIN_PASSWORD for the worker (D-51).");

    private string UserPath(string userId) => $"admin/realms/{Uri.EscapeDataString(Options.Realm)}/users/{Uri.EscapeDataString(userId)}";

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string relative, object? body, CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                var token = await TokenAsync(cancellationToken).ConfigureAwait(false);
                using var request = new HttpRequestMessage(method, new Uri(Options.Origin, relative));
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                if (body is not null) request.Content = JsonContent.Create(body, body.GetType(), options: Json);
                var response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
                if ((int)response.StatusCode < 500 || attempt >= Backoff.Length) return response;
                response.Dispose();
            }
            catch (HttpRequestException) when (attempt < Backoff.Length && !cancellationToken.IsCancellationRequested)
            {
                // Keycloak not up yet, or restarting: try again after the back-off.
            }
            catch (HttpRequestException)
            {
                throw new IdentityAdminException(JobErrorCodes.IdentityUnavailable, "Keycloak could not be reached.");
            }

            await Task.Delay(Backoff[attempt], time, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<string> TokenAsync(CancellationToken cancellationToken)
    {
        var o = Options;
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "password",
            ["client_id"] = "admin-cli",
            ["username"] = o.Username,
            ["password"] = o.Password,
        });
        using var response = await http.PostAsync(new Uri(o.Origin, "realms/master/protocol/openid-connect/token"), form, cancellationToken)
            .ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.BadRequest or HttpStatusCode.Forbidden)
        {
            throw new IdentityAdminException(JobErrorCodes.IdentityRefused,
                "Keycloak refused the worker's bootstrap admin (KEYCLOAK_ADMIN / KEYCLOAK_ADMIN_PASSWORD in .env).");
        }

        if ((int)response.StatusCode >= 500) throw new HttpRequestException("Keycloak token endpoint answered " + (int)response.StatusCode);
        Expect(response, HttpStatusCode.OK);
        var token = await response.Content.ReadFromJsonAsync<TokenResponse>(Json, cancellationToken).ConfigureAwait(false);
        return string.IsNullOrEmpty(token?.AccessToken)
            ? throw new IdentityAdminException(JobErrorCodes.IdentityUnavailable, "Keycloak returned no access token.")
            : token.AccessToken;
    }

    /// <summary>A 400 on a password is the realm's password policy (Keycloak names it <c>invalidPassword…</c>).</summary>
    private static async Task RefusePolicyAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.StatusCode != HttpStatusCode.BadRequest) return;
        var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (text.Contains("password", StringComparison.OrdinalIgnoreCase))
        {
            throw new IdentityAdminException(JobErrorCodes.PasswordPolicy, "Keycloak's password policy refused the password.");
        }
    }

    private static void Expect(HttpResponseMessage response, HttpStatusCode status)
    {
        if (response.StatusCode == status) return;
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            throw new IdentityAdminException(JobErrorCodes.IdentityRefused, $"Keycloak refused the request ({(int)response.StatusCode}).");
        }

        throw new IdentityAdminException(JobErrorCodes.IdentityUnavailable, $"Keycloak answered {(int)response.StatusCode}.");
    }

    private sealed record TokenResponse([property: JsonPropertyName("access_token")] string? AccessToken);

    private sealed record RoleRepresentation(string? Id, string? Name, string? Description, bool? Composite, bool? ClientRole, string? ContainerId);

    private sealed record CredentialRepresentation(string Value, string Type = "password", bool Temporary = false);

    private sealed class UserRepresentation
    {
        public string? Id { get; init; }
        public string? Username { get; init; }
        public string? Email { get; init; }
        public bool? Enabled { get; init; }
        public bool? EmailVerified { get; init; }
        public Dictionary<string, List<string>>? Attributes { get; init; }
        public List<CredentialRepresentation>? Credentials { get; init; }
        public List<string>? RequiredActions { get; init; }
    }
}
