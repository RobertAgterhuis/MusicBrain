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
/// The worker's access to Keycloak's admin REST API (D-51 refined, ADR 0018 "Slice 4.2"): the confidential client <c>sonstellation-setup</c> of
/// the application's own realm, whose service account may manage that realm's users and nothing else (realm-management role
/// <c>manage-users</c>, measured as the minimum) — never the bootstrap administrator of the master realm. The API gets no credential (D-42).
/// </summary>
public sealed record KeycloakAdminOptions(Uri Origin, string Realm, string AdminRole, string ClientId, string ClientSecret)
{
    public const string SetupJobAttribute = "sonstellation_setup_job";
    public const string DefaultClientId = "sonstellation-setup";

    /// <summary>
    /// <c>Keycloak__AdminUrl</c> (the internal origin, e.g. <c>http://keycloak:8080</c>) and <c>Keycloak__SetupClientSecret</c>
    /// (<c>SONSTELLATION_SETUP_CLIENT_SECRET</c> in .env); null when either is missing (a first-admin job then fails with
    /// <c>configuration_missing</c>). The origin is the only place requests go: an absolute http(s) URL without user info, path, query or fragment.
    /// </summary>
    public static KeycloakAdminOptions? FromConfiguration(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var url = configuration["Keycloak:AdminUrl"];
        var secret = configuration["Keycloak:SetupClientSecret"];
        if (string.IsNullOrWhiteSpace(url) || string.IsNullOrWhiteSpace(secret)) return null;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var origin) || origin.Scheme is not ("http" or "https") || origin.UserInfo.Length > 0
            || origin.AbsolutePath != "/" || origin.Query.Length > 0 || origin.Fragment.Length > 0)
        {
            throw new InvalidOperationException("Keycloak__AdminUrl must be an origin such as http://keycloak:8080 (no path, user info, query or fragment).");
        }

        var clientId = configuration["Keycloak:SetupClientId"];
        return new KeycloakAdminOptions(origin, configuration["Keycloak:Realm"] ?? "sonstellation", configuration["Keycloak:AdminRole"] ?? "sonstellation-admin",
            string.IsNullOrWhiteSpace(clientId) ? DefaultClientId : clientId.Trim(), secret);
    }

    public const string InvitationsClientId = "sonstellation-invitations";

    /// <summary>
    /// Slice 4.9 (D-60, ADR 0021): the lasting client the worker creates invited accounts with — <c>Keycloak__AdminUrl</c> and
    /// <c>Keycloak__InvitationsClientSecret</c> (<c>SONSTELLATION_INVITATIONS_CLIENT_SECRET</c> in .env); null when either is missing (an
    /// invitation's job then fails with <c>configuration_missing</c>). Its service account holds the realm-management role
    /// <c>manage-users</c> and nothing else, and unlike the setup client it keeps it.
    /// </summary>
    public static KeycloakAdminOptions? InvitationsFromConfiguration(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var secret = configuration["Keycloak:InvitationsClientSecret"];
        if (string.IsNullOrWhiteSpace(secret)) return null;
        var setup = FromConfiguration(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Keycloak:AdminUrl"] = configuration["Keycloak:AdminUrl"],
            ["Keycloak:SetupClientSecret"] = secret,
            ["Keycloak:Realm"] = configuration["Keycloak:Realm"],
            ["Keycloak:AdminRole"] = configuration["Keycloak:AdminRole"],
        }).Build());
        var clientId = configuration["Keycloak:InvitationsClientId"];
        return setup is null ? null : setup with { ClientId = string.IsNullOrWhiteSpace(clientId) ? InvitationsClientId : clientId.Trim() };
    }

    /// <summary>Never print the secret.</summary>
    public override string ToString() => $"KeycloakAdminOptions {{ Origin = {Origin}, Realm = {Realm}, AdminRole = {AdminRole}, ClientId = {ClientId} }}";
}

/// <summary>
/// <see cref="IIdentityAdmin"/> on Keycloak's admin REST API. Requests go only to the configured origin, never follow a redirect (the handler
/// has automatic redirects off and any 3xx is an error), and every call takes a fresh token from the application's realm with the client
/// credentials of the setup client (setup makes a handful of calls; nothing is cached, so a revoked right is felt at once). Transient failures (connection, 5xx) are retried with back-off, because
/// Keycloak may still be starting when the worker gets the job. Errors carry stable codes and never Keycloak's text or the password.
/// </summary>
public sealed class KeycloakAdminClient(HttpClient http, KeycloakAdminOptions? options, TimeProvider time) : IIdentityAdmin, IInvitationAccounts
{
    /// <summary>
    /// Slice 4.9: the account that carries an invited address — as its e-mail address or, failing that, as its user name. More than one
    /// account with the address is nobody's in particular: reported as one unverified account, so it is never linked.
    /// </summary>
    public async Task<InvitationAccount?> FindAsync(string address, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(address);
        var users = $"admin/realms/{Uri.EscapeDataString(Options.Realm)}/users?exact=true&briefRepresentation=false";
        var byEmail = (await UsersAsync($"{users}&email={Uri.EscapeDataString(address)}", cancellationToken).ConfigureAwait(false))
            .Where(u => u.Id is not null && string.Equals(u.Email, address, StringComparison.OrdinalIgnoreCase)).ToList();
        var found = byEmail.Count > 0 ? byEmail
            : [.. (await UsersAsync($"{users}&username={Uri.EscapeDataString(address)}", cancellationToken).ConfigureAwait(false))
                .Where(u => u.Id is not null && string.Equals(u.Username, address, StringComparison.OrdinalIgnoreCase))];
        if (found.Count == 0) return null;
        var user = found[0];
        var marker = user.Attributes?.GetValueOrDefault(KeycloakAdminOptions.SetupJobAttribute)?.FirstOrDefault();
        var verified = found.Count == 1 && user.EmailVerified == true && string.Equals(user.Email, address, StringComparison.OrdinalIgnoreCase);
        return new InvitationAccount(user.Id!, found.Count == 1 && Guid.TryParse(marker, out var createdFor) ? createdFor : null, verified);
    }

    /// <summary>
    /// Keycloak names a realm's tokens <c>{public origin}/realms/{realm}</c>. The public origin is not the worker's to know (it talks to the
    /// internal one), so the realm's part decides; an issuer of another provider or realm never matches, and without configuration nothing does.
    /// </summary>
    public bool Issues(string issuer) =>
        options is not null && !string.IsNullOrWhiteSpace(issuer)
        && issuer.TrimEnd('/').EndsWith("/realms/" + Uri.EscapeDataString(options.Realm), StringComparison.Ordinal);

    /// <summary>
    /// Slice 4.9 (rule list-address-v1): what the realm holds as the address of the account with this id — its e-mail address, else a user
    /// name that is an address. Null when the account is gone (404) or carries none. Read for showing on the user list and for refusing a
    /// second invitation, never to bind a sign-in, so Keycloak's word on whether the address is verified is not asked for here.
    /// </summary>
    public async Task<string?> FindAddressAsync(string subject, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subject);
        using var response = await SendAsync(HttpMethod.Get, UserPath(subject), null, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        Expect(response, HttpStatusCode.OK);
        var user = await response.Content.ReadFromJsonAsync<UserRepresentation>(Json, cancellationToken).ConfigureAwait(false);
        // The id asked for, or nothing: an answer about another account is no answer.
        if (user is null || !string.Equals(user.Id, subject, StringComparison.Ordinal)) return null;
        return Domain.Access.ListAddress.Normalise(user.Email) ?? Domain.Access.ListAddress.Normalise(user.Username);
    }

    /// <summary>
    /// Slice 4.9: an invited person's account. The password is temporary: Keycloak asks for a new one at the first sign-in and gives no token
    /// before that. The address counts as verified because an administrator of this installation typed it and hands the password over.
    /// </summary>
    public async Task<string> CreateAsync(string address, string temporaryPassword, Guid entryId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(address);
        ArgumentException.ThrowIfNullOrEmpty(temporaryPassword);
        await RequireMarkerAttributeAsync(cancellationToken).ConfigureAwait(false);
        var body = new UserRepresentation
        {
            Username = address,
            Email = address,
            Enabled = true,
            EmailVerified = true,
            Attributes = new() { [KeycloakAdminOptions.SetupJobAttribute] = [entryId.ToString("D")] },
            Credentials = [new CredentialRepresentation(temporaryPassword, Temporary: true)],
            RequiredActions = [UpdatePasswordAction],
        };
        using var response = await SendAsync(HttpMethod.Post, $"admin/realms/{Uri.EscapeDataString(Options.Realm)}/users", body, cancellationToken)
            .ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.Conflict) throw new IdentityAdminException(JobErrorCodes.UserExists, "Keycloak: the user exists.");
        await RefusePolicyAsync(response, cancellationToken).ConfigureAwait(false);
        Expect(response, HttpStatusCode.Created);
        var id = response.Headers.Location?.Segments.LastOrDefault()?.Trim('/');
        if (string.IsNullOrEmpty(id)) throw new IdentityAdminException(JobErrorCodes.IdentityUnavailable, "Keycloak did not name the new user.");
        return id;
    }

    public async Task SetTemporaryPasswordAsync(string accountId, string temporaryPassword, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
        ArgumentException.ThrowIfNullOrEmpty(temporaryPassword);
        using var response = await SendAsync(HttpMethod.Put, $"{UserPath(accountId)}/reset-password",
            new CredentialRepresentation(temporaryPassword, Temporary: true), cancellationToken).ConfigureAwait(false);
        await RefusePolicyAsync(response, cancellationToken).ConfigureAwait(false);
        Expect(response, HttpStatusCode.NoContent);
    }

    private async Task<List<UserRepresentation>> UsersAsync(string relative, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(HttpMethod.Get, relative, null, cancellationToken).ConfigureAwait(false);
        Expect(response, HttpStatusCode.OK);
        return await response.Content.ReadFromJsonAsync<List<UserRepresentation>>(Json, cancellationToken).ConfigureAwait(false) ?? [];
    }

    private const string UpdatePasswordAction = "UPDATE_PASSWORD";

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
        // The role is read through the user's own mappings: looking a realm role up by name needs view-realm, which the setup client does not
        // have (measured on Keycloak 26.8: 403 with manage-users only); "mapped" and "available" need manage-users alone.
        if ((await RealmRolesAsync($"{UserPath(userId)}/role-mappings/realm", cancellationToken).ConfigureAwait(false)).Any(r => r.Name == o.AdminRole)) return;
        var role = (await RealmRolesAsync($"{UserPath(userId)}/role-mappings/realm/available", cancellationToken).ConfigureAwait(false))
            .FirstOrDefault(r => r.Name == o.AdminRole)
            ?? throw new IdentityAdminException(JobErrorCodes.ConfigurationMissing,
                $"The Keycloak realm has no role {o.AdminRole} the setup client may grant; import infra/keycloak/realm-sonstellation.json.");
        using var response = await SendAsync(HttpMethod.Post, $"{UserPath(userId)}/role-mappings/realm", new[] { role }, cancellationToken).ConfigureAwait(false);
        Expect(response, HttpStatusCode.NoContent);
    }

    public async Task RevokeSetupAccessAsync(CancellationToken cancellationToken)
    {
        var o = Options;
        var users = $"admin/realms/{Uri.EscapeDataString(o.Realm)}/users";
        string? accountId;
        using (var lookup = await SendAsync(HttpMethod.Get, $"{users}?exact=true&username={Uri.EscapeDataString(ServiceAccountPrefix + o.ClientId)}", null,
                   cancellationToken).ConfigureAwait(false))
        {
            // The token was accepted (the secret is right) and the admin API refuses: the rights are gone already.
            if (lookup.StatusCode == HttpStatusCode.Forbidden) return;
            Expect(lookup, HttpStatusCode.OK);
            accountId = (await lookup.Content.ReadFromJsonAsync<List<UserRepresentation>>(Json, cancellationToken).ConfigureAwait(false) ?? [])
                .FirstOrDefault(u => string.Equals(u.Username, ServiceAccountPrefix + o.ClientId, StringComparison.OrdinalIgnoreCase))?.Id;
        }

        if (accountId is null) throw new IdentityAdminException(JobErrorCodes.IdentityUnavailable, "Keycloak does not list the setup client's service account.");
        MappingsRepresentation? mappings;
        using (var own = await SendAsync(HttpMethod.Get, $"{UserPath(accountId)}/role-mappings", null, cancellationToken).ConfigureAwait(false))
        {
            Expect(own, HttpStatusCode.OK);
            mappings = await own.Content.ReadFromJsonAsync<MappingsRepresentation>(Json, cancellationToken).ConfigureAwait(false);
        }

        // Every right over the realm is a role of the realm-management client; an administrator may unmap a role it holds itself (measured).
        if (mappings?.ClientMappings?.GetValueOrDefault(RealmManagementClient) is { Id: { Length: > 0 } clientId, Mappings: { Count: > 0 } roles })
        {
            using var removed = await SendAsync(HttpMethod.Delete, $"{UserPath(accountId)}/role-mappings/clients/{Uri.EscapeDataString(clientId)}", roles,
                cancellationToken).ConfigureAwait(false);
            Expect(removed, HttpStatusCode.NoContent);
        }

        // Proof, not trust: a fresh token must be refused where a moment ago it was served.
        using var probe = await SendAsync(HttpMethod.Get, $"{users}?max=1", null, cancellationToken).ConfigureAwait(false);
        if (probe.StatusCode != HttpStatusCode.Forbidden)
        {
            throw new IdentityAdminException(JobErrorCodes.SetupAccessNotRevoked,
                $"Keycloak still lets the setup client manage users ({(int)probe.StatusCode}); remove its realm-management roles in the Keycloak console.");
        }
    }

    private async Task<List<RoleRepresentation>> RealmRolesAsync(string relative, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(HttpMethod.Get, relative, null, cancellationToken).ConfigureAwait(false);
        Expect(response, HttpStatusCode.OK);
        return await response.Content.ReadFromJsonAsync<List<RoleRepresentation>>(Json, cancellationToken).ConfigureAwait(false) ?? [];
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
            "The worker has no Keycloak access: set Keycloak__AdminUrl and SONSTELLATION_SETUP_CLIENT_SECRET (setup) or "
            + "SONSTELLATION_INVITATIONS_CLIENT_SECRET (invitations) for the worker (infra/setup/new-env).");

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
            catch (Exception unreachable) when (IsUnreachable(unreachable, cancellationToken) && attempt < Backoff.Length)
            {
                // Keycloak not up yet, restarting, or too slow to answer: try again after the back-off.
            }
            catch (Exception unreachable) when (IsUnreachable(unreachable, cancellationToken))
            {
                throw new IdentityAdminException(JobErrorCodes.IdentityUnavailable, "Keycloak could not be reached or did not answer in time.");
            }

            await Task.Delay(Backoff[attempt], time, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// A connection failure, or HttpClient's own timeout — which arrives as a cancellation although nobody cancelled the job. A cancellation
    /// the caller asked for is never taken for it.
    /// </summary>
    private static bool IsUnreachable(Exception exception, CancellationToken cancellationToken) =>
        !cancellationToken.IsCancellationRequested && exception is HttpRequestException or TaskCanceledException;

    private async Task<string> TokenAsync(CancellationToken cancellationToken)
    {
        var o = Options;
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "client_credentials",
            ["client_id"] = o.ClientId,
            ["client_secret"] = o.ClientSecret,
        });
        using var response = await http.PostAsync(new Uri(o.Origin, $"realms/{Uri.EscapeDataString(o.Realm)}/protocol/openid-connect/token"), form,
            cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            // Not a refusal of the client: nothing at this address is the realm — a wrong port or host, or another service answering there.
            // Same error code (the worker cannot use the provider as configured); the words send the reader to the address, not the secret.
            throw new IdentityAdminException(JobErrorCodes.IdentityRefused,
                $"No Keycloak realm \"{o.Realm}\" at {o.Origin.GetLeftPart(UriPartial.Authority)} (404 on its token endpoint): "
                + "check Keycloak__AdminUrl — the address the worker reaches Keycloak at.");
        }

        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.BadRequest or HttpStatusCode.Forbidden)
        {
            throw new IdentityAdminException(JobErrorCodes.IdentityRefused,
                $"Keycloak refused the worker's client {o.ClientId} (its secret in .env must be the one the realm was imported with; "
                + "an older realm may lack the client: see docs/install.md).");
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

    private const string ServiceAccountPrefix = "service-account-";
    private const string RealmManagementClient = "realm-management";

    private sealed record MappingsRepresentation(Dictionary<string, ClientMappingsRepresentation>? ClientMappings);

    private sealed record ClientMappingsRepresentation(string? Id, List<RoleRepresentation>? Mappings);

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
