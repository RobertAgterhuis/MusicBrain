using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;

namespace Sonstellation.Domain.Ops;

/// <summary>
/// How the installation is reachable (rule setup-access-v2): <see cref="Direct"/> — no published-port address is declared, so the client address
/// is the real one (<c>dotnet run</c>, tests); <see cref="Loopback"/> — the ports are published on a loopback address of the host
/// (<c>SONSTELLATION_BIND_ADDRESS</c>, default 127.0.0.1), so only this computer reaches them; <see cref="Exposed"/> — published on any other address.
/// </summary>
public enum SetupBinding
{
    Direct,
    Loopback,
    Exposed,
}

/// <summary>
/// Rule <c>setup-access-v3</c> (D-52, ADR 0018 "Slice 4.2" and "Review of 4.2"): the first-run setup is served only while it is not completed,
/// and only to a local client. Local is: the client address is loopback; or — only when the ports are published on a loopback address — it lies
/// in a configured network (in Docker Compose the host gateway as the web container sees it, where every client of a published port appears to
/// come from, so it proves "this computer" only while the port is published on loopback). Never local: a port published on any other address
/// (behind Docker's NAT a LAN client is indistinguishable from the operator); a declared reverse proxy (trusted hops above zero — the client
/// address is then the proxy's word, and v2 believed it); a request that carries a header only a proxy adds (a proxy or tunnel on this
/// computer connects from loopback and would make every remote visitor local). Finish setup before putting anything in front. The setup
/// status (the phase only) answers anyone, also after completion, so the web tier can tell "completed" from a refusal.
/// v1 trusted the gateway whatever the binding; v2 trusted a proxy's claim of a loopback client.
/// </summary>
public static class SetupAccess
{
    public const string Version = "setup-access-v3";
    public const string HostVersion = "setup-host-v2";
    public const string OriginVersion = "setup-origin-v2";

    /// <summary>Headers a browser never sends by itself: their presence means something stands between the browser and this server.</summary>
    public static readonly IReadOnlyCollection<string> ForwardingHeaders =
    [
        "X-Forwarded-For", "Forwarded", "X-Forwarded-Host", "X-Forwarded-Proto", "X-Real-IP", "Via", "CF-Connecting-IP", "True-Client-IP",
    ];

    /// <summary>Whether the request's header names include one of <see cref="ForwardingHeaders"/> (names compare without case).</summary>
    public static bool IsForwarded(IEnumerable<string> headerNames)
    {
        // Stryker disable once Statement : Any refuses a null sequence with the same ArgumentNullException; the check only states it.
        ArgumentNullException.ThrowIfNull(headerNames);
        return headerNames.Any(name => ForwardingHeaders.Contains(name, StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>Reads <c>SONSTELLATION_BIND_ADDRESS</c> / <c>Setup__BindAddress</c>: unset → direct; a loopback IP address → loopback; anything else → exposed.</summary>
    public static SetupBinding BindingOf(string? bindAddress)
    {
        if (string.IsNullOrWhiteSpace(bindAddress)) return SetupBinding.Direct;
        var text = bindAddress.Trim();
        // An address only (IPAddress.TryParse also reads the bracketed IPv6 form): a name, a list or an address with a port is not trusted.
        return IPAddress.TryParse(text, out var address) && IPAddress.IsLoopback(address) ? SetupBinding.Loopback : SetupBinding.Exposed;
    }

    /// <param name="client">The address the request came from, as far as this server can vouch for it; null when it cannot.</param>
    /// <param name="localNetworks">Networks that count as this computer behind a loopback binding (the Docker gateway).</param>
    /// <param name="binding">How the ports are published.</param>
    /// <param name="trustedProxyHops">Declared reverse proxies in front of the web tier; any closes setup.</param>
    /// <param name="forwarded">Whether the request carries a forwarding header nobody was declared to add (<see cref="IsForwarded"/>).</param>
    public static bool IsLocal(IPAddress? client, IReadOnlyCollection<IPNetwork> localNetworks, SetupBinding binding, int trustedProxyHops, bool forwarded)
    {
        ArgumentNullException.ThrowIfNull(localNetworks);
        ArgumentOutOfRangeException.ThrowIfNegative(trustedProxyHops);
        if (client is null || binding == SetupBinding.Exposed || trustedProxyHops > 0 || forwarded) return false;
        // IPv4-mapped IPv6 addresses (::ffff:172.31.0.1, how Node and Kestrel report IPv4 peers on a dual-stack socket) count as their IPv4
        // address: IPAddress.IsLoopback and IPNetwork.Contains both handle them (tested).
        return IPAddress.IsLoopback(client) || (binding == SetupBinding.Loopback && localNetworks.Any(n => n.Contains(client)));
    }

    /// <summary>Whether a setup endpoint answers at all; otherwise it is a 404 (there is nothing to discover). The status always answers.</summary>
    public static bool Answers(InstallationPhase phase, bool local, bool publicStatus) =>
        publicStatus || (phase != InstallationPhase.Completed && local);

    /// <summary>
    /// Rule <c>setup-host-v2</c> (DNS-rebinding defence): the request's host name (without port) must be a loopback name — <c>localhost</c> or a
    /// loopback address — or one of <paramref name="internalHosts"/> (the compose-internal API name the web container calls; never a public
    /// name: v1 also took the public web host, which a reverse proxy or tunnel on this computer would send). A page whose own name was rebound
    /// to 127.0.0.1 still sends that name, so its requests are refused although the client address is loopback.
    /// </summary>
    public static bool IsAllowedHost(string? host, IReadOnlyCollection<string> internalHosts)
    {
        ArgumentNullException.ThrowIfNull(internalHosts);
        if (string.IsNullOrEmpty(host)) return false;
        if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)) return true;
        // IPAddress.TryParse also reads the bracketed IPv6 form ("[::1]") a Host header carries.
        if (IPAddress.TryParse(host, out var address)) return IPAddress.IsLoopback(address);
        return internalHosts.Any(h => string.Equals(h, host, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Rule <c>setup-origin-v2</c> (cross-site request defence) for a request that changes something: refused when the browser says it is not
    /// same-origin (<c>Sec-Fetch-Site</c> other than <c>same-origin</c> or <c>none</c>), or when it names an <c>Origin</c> other than the very
    /// origin the request was sent to: http(s), a loopback name, and host and port equal to <paramref name="requestHost"/> (the Host header).
    /// v1 took any loopback origin whatever its port — another program's page on this computer — and the public web host. Server-side calls
    /// (the web tier's BFF) send neither header.
    /// </summary>
    public static bool IsTrustedOrigin(string? origin, string? secFetchSite, string? requestHost)
    {
        if (secFetchSite is not null && secFetchSite is not ("same-origin" or "none")) return false;
        if (origin is null) return true;
        if (!Uri.TryCreate(origin, UriKind.Absolute, out var url) || url.Scheme is not ("http" or "https")) return false;
        if (url.UserInfo.Length > 0 || url.PathAndQuery != "/" || origin.EndsWith('/')) return false;
        if (!string.Equals(url.Host, "localhost", StringComparison.OrdinalIgnoreCase)
            && !(IPAddress.TryParse(url.Host.Trim('[', ']'), out var address) && IPAddress.IsLoopback(address)))
        {
            return false;
        }

        // The same scheme in front of the Host header gives its port the same default, so "localhost" and "localhost:80" are one http origin.
        return !string.IsNullOrEmpty(requestHost)
            && Uri.TryCreate($"{url.Scheme}://{requestHost}", UriKind.Absolute, out var target)
            && target.PathAndQuery == "/" && target.UserInfo.Length == 0
            && string.Equals(target.Host, url.Host, StringComparison.OrdinalIgnoreCase) && target.Port == url.Port;
    }
}

/// <summary>What a first-admin job does (rule <c>first-admin-run-v1</c>).</summary>
public enum FirstAdminWork
{
    /// <summary>Setup is completed: administrators are managed in the identity provider now.</summary>
    Refuse,

    /// <summary>Create the account, record it on the installation, then give up the worker's access.</summary>
    CreateThenRevoke,

    /// <summary>The account is on record: only give up the access (again); the identity provider's users are not touched.</summary>
    RevokeOnly,
}

/// <summary>
/// Rule <c>first-admin-run-v1</c> (D-51, ADR 0018 "Review of 4.2"): the first administrator is created once. As soon as the account has its role
/// the fact is recorded on the installation — before the worker gives up its access — so a job that fails or is cut off after that point, and
/// every later job, never needs the access again: it only repeats the giving up, which is harmless when it is gone already. Without the
/// record a retry after a successful revocation would be refused by the identity provider for ever, and setup could not be finished.
/// A first-admin job's encrypted payload (e-mail address and password) that waits longer than <see cref="PayloadLifetime"/> for a worker is
/// wiped and the job failed, so a password never lies in the database for days while the worker is down.
/// </summary>
public static class FirstAdminRun
{
    public const string Version = "first-admin-run-v1";

    public static readonly TimeSpan PayloadLifetime = TimeSpan.FromHours(1);

    public static FirstAdminWork Decide(bool setupCompleted, bool accountRecorded) =>
        setupCompleted ? FirstAdminWork.Refuse : accountRecorded ? FirstAdminWork.RevokeOnly : FirstAdminWork.CreateThenRevoke;

    public static bool PayloadExpired(DateTimeOffset queuedAt, DateTimeOffset now) => now - queuedAt > PayloadLifetime;
}

/// <summary>
/// Rule <c>first-admin-v1</c> (D-51): the first administrator's e-mail address (also the Keycloak user name, realm
/// <c>registrationEmailAsUsername</c>) and password. Keycloak's own policy (<c>length(12) and notUsername and notEmail</c>) checks the
/// password again; this rule refuses what it would refuse before anything is stored, plus an upper bound and characters a person cannot type.
/// </summary>
public static partial class FirstAdminRules
{
    public const string Version = "first-admin-v1";
    public const int MinPasswordLength = 12;
    public const int MaxPasswordLength = 128;
    public const int MaxEmailLength = 254;

    public static class Fields
    {
        public const string Email = "email";
        public const string Password = "password";
        public const string PasswordConfirmation = "passwordConfirmation";
    }

    /// <summary>Every rule broken, in the fixed field order email → password → confirmation; empty when valid.</summary>
    public static IReadOnlyList<(string Field, string Code)> Validate(string? email, string? password, string? confirmation)
    {
        var errors = new List<(string, string)>();
        if (string.IsNullOrWhiteSpace(email)) errors.Add((Fields.Email, "required"));
        else if (!IsEmail(email.Trim())) errors.Add((Fields.Email, "invalid"));

        if (string.IsNullOrEmpty(password)) errors.Add((Fields.Password, "required"));
        else if (password.Length < MinPasswordLength) errors.Add((Fields.Password, "too_short"));
        else if (password.Length > MaxPasswordLength) errors.Add((Fields.Password, "too_long"));
        else if (password.Any(IsUntypeable)) errors.Add((Fields.Password, "invalid_characters"));
        else if (email is not null && string.Equals(password.Trim(), email.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            errors.Add((Fields.Password, "same_as_email"));
        }

        if (!string.Equals(password, confirmation, StringComparison.Ordinal)) errors.Add((Fields.PasswordConfirmation, "mismatch"));
        return errors;
    }

    /// <summary>The user name Keycloak stores: trimmed and lower case (Keycloak lower-cases user names itself).</summary>
    public static string Normalise(string email)
    {
        ArgumentNullException.ThrowIfNull(email);
        return email.Trim().ToLowerInvariant();
    }

    internal static bool IsEmail(string text) =>
        text.Length <= MaxEmailLength && !text.Any(IsUntypeable) && EmailPattern().IsMatch(text) && text.IndexOf('@', StringComparison.Ordinal) <= 64;

    /// <summary>Control, format (zero-width, text direction), separator other than space, and unassigned characters.</summary>
    private static bool IsUntypeable(char c) => char.GetUnicodeCategory(c) switch
    {
        UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator
            or UnicodeCategory.OtherNotAssigned or UnicodeCategory.PrivateUse => true,
        _ => false,
    };

    // A local part without spaces or a second @, then a domain of at least two DNS labels (letters, digits, inner hyphens).
    [GeneratedRegex(@"\A[^\s@]+@[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?(?:\.[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?)+\z",
        RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex EmailPattern();
}

/// <summary>
/// Rule <c>wikimedia-contact-v1</c> (ADR 0008, Wikimedia User-Agent policy): the contact an installation gives Wikimedia — an https URL or an
/// e-mail address, at most 200 characters, nothing that breaks the User-Agent's comment syntax (<c>( ) ;</c>) and no control characters.
/// Stored as an admin setting (FR-110: audited), asked for during setup.
/// </summary>
public static class WikimediaContact
{
    public const string Version = "wikimedia-contact-v1";
    public const int MaxLength = 200;

    /// <summary>The software's own address, so Wikimedia can tell every installation's requests apart from other tools.</summary>
    public const string ProjectUrl = "https://github.com/RobertAgterhuis/sonstellation";

    public const string ProductVersion = "0.1";

    public static bool IsValid(string? contact)
    {
        if (string.IsNullOrWhiteSpace(contact)) return false;
        var text = contact.Trim();
        if (text.Length > MaxLength || text.Any(c => char.IsControl(c) || c is '(' or ')' or ';')) return false;
        if (text.Contains('@', StringComparison.Ordinal) && !text.Contains("://", StringComparison.Ordinal)) return FirstAdminRules.IsEmail(text);
        return Uri.TryCreate(text, UriKind.Absolute, out var url) && url.Scheme == Uri.UriSchemeHttps && url.UserInfo.Length == 0
            && url.Host.Contains('.', StringComparison.Ordinal);
    }

    /// <summary>The User-Agent for Wikimedia requests, e.g. <c>Sonstellation/0.1 (https://github.com/…; you@example.org)</c>.</summary>
    public static string UserAgent(string contact)
    {
        // Stryker disable once String : the message is for the developer; the exception type is the behaviour.
        if (!IsValid(contact)) throw new ArgumentException("Not a valid Wikimedia contact (wikimedia-contact-v1).", nameof(contact));
        return $"Sonstellation/{ProductVersion} ({ProjectUrl}; {contact.Trim()})";
    }
}

/// <summary>
/// Rule <c>setup-finish-v2</c> (D-49, D-51, D-56): setup can be finished — and is then locked for good — once the MusicBrainz catalogue is
/// imported and settled (a completed MusicBrainz import, which ends by analysing what it wrote, and no MusicBrainz job still queued or
/// running) and the first administrator exists. The jobs of the other sources (Wikimedia, Discogs) and the closing maintenance may still be
/// queued or running: they go on after Finish, in the chain's order, and the app says so to every visitor (rule data-additions-v1). The
/// codes name what is missing, in this order. v1 also waited for every data job (<c>data_jobs_running</c>), which kept a usable catalogue
/// behind the setup screen for the half hour or more that Wikimedia and Discogs take.
/// </summary>
public static class SetupFinish
{
    public const string Version = "setup-finish-v2";

    /// <param name="catalogueImported">A MusicBrainz import has completed.</param>
    /// <param name="catalogueJobsActive">A job that <see cref="Holds"/> the finish exists: the catalogue is being (re)written right now.</param>
    /// <param name="adminCreated">The first administrator's account is on record (rule first-admin-run-v1).</param>
    public static IReadOnlyList<string> Missing(bool catalogueImported, bool catalogueJobsActive, bool adminCreated)
    {
        var missing = new List<string>();
        if (!catalogueImported || catalogueJobsActive) missing.Add("catalogue");
        if (!adminCreated) missing.Add("admin");
        return missing;
    }

    /// <summary>Whether a job keeps setup from finishing: a MusicBrainz download or import that is queued or running. Nothing else does.</summary>
    public static bool Holds(JobKind kind, DataSource? source, JobState state) =>
        source == DataSource.MusicBrainz && kind is JobKind.Download or JobKind.Import && !JobStates.IsFinal(state);
}

/// <summary>
/// Rule <c>data-additions-v1</c> (D-56): the sources that are still being added — a source with a download or import job that is queued or
/// running, of which no import has ever completed. In chain order (MusicBrainz, Wikimedia, Discogs). This is what every visitor may know
/// ("still adding texts from Wikimedia"): names only. A source that is installed is not listed while an update of it runs — an update
/// replaces data, nothing is missing meanwhile — and a source whose jobs ended, failed and cancelled included, is not listed either: it is
/// no longer being added, and why is the administrator's business (the Source data card).
/// </summary>
public static class DataAdditions
{
    public const string Version = "data-additions-v1";

    public static IReadOnlyList<DataSource> Pending(
        IEnumerable<(JobKind Kind, DataSource? Source, JobState State)> jobs, IReadOnlyCollection<DataSource> installed)
    {
        var busy = jobs.Where(j => j.Source is not null && j.Kind is JobKind.Download or JobKind.Import && !JobStates.IsFinal(j.State))
            .Select(j => j.Source!.Value).ToHashSet();
        return [.. Enum.GetValues<DataSource>().Where(s => busy.Contains(s) && !installed.Contains(s))];
    }
}

/// <summary>What a source weighs for the setup estimate: its compressed bytes (HEAD sizes; Wikimedia an estimate).</summary>
public sealed record SourceSize(DataSource Source, long Bytes);

/// <summary>
/// Rule <c>setup-disk-estimate-v1</c>: what a setup chain will write, from the exact sizes of the published files, so the setup screen can show
/// it before anything starts. Per source rule disk-check-v2's demand of its download (MusicBrainz is extracted as well), summed: conservative,
/// because the chain's clean-up frees some of it between sources. The worker checks every job again before it writes.
/// </summary>
public static class SetupDiskEstimate
{
    public const string Version = "setup-disk-estimate-v1";

    /// <summary>A Wikimedia snapshot of the top 10,000 artists was about 60 MB (2026-12-06); 1 GiB leaves ample room.</summary>
    public const long WikimediaBytes = 1L << 30;

    public static DiskDemand Demand(IEnumerable<SourceSize> selected)
    {
        ArgumentNullException.ThrowIfNull(selected);
        Int128 files = 0;
        Int128 growth = 0;
        foreach (var size in selected)
        {
            var demand = DiskCheck.ForDownload(size.Bytes, extracts: size.Source == DataSource.MusicBrainz);
            files += demand.Files;
            growth += demand.DatabaseGrowth;
        }

        return new DiskDemand((long)Int128.Min(files, long.MaxValue), (long)Int128.Min(growth, long.MaxValue));
    }
}
