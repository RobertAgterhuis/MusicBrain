using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;

namespace Sonstellation.Domain.Ops;

/// <summary>
/// Rule <c>setup-access-v1</c> (D-52, ADR 0018 "Slice 4.2"): the first-run setup is served only while it is not completed, and only to a local
/// client — the vouched client address is loopback, or lies in a configured network (in Docker Compose: the host gateway as the web container
/// sees it, which on Docker Desktop is where every host-local browser appears to come from). The setup status (the phase only) is public
/// until completion, so a non-local visitor can be told setup is under way; after completion nothing answers.
/// </summary>
public static class SetupAccess
{
    public const string Version = "setup-access-v1";

    public static bool IsLocal(IPAddress? client, IReadOnlyCollection<IPNetwork> localNetworks)
    {
        ArgumentNullException.ThrowIfNull(localNetworks);
        if (client is null) return false;
        var address = client.IsIPv4MappedToIPv6 ? client.MapToIPv4() : client;
        return IPAddress.IsLoopback(address) || localNetworks.Any(n => n.Contains(address));
    }

    /// <summary>Whether a setup endpoint answers at all; otherwise it is a 404 (there is nothing to discover).</summary>
    public static bool Answers(InstallationPhase phase, bool local, bool publicStatus) =>
        phase != InstallationPhase.Completed && (local || publicStatus);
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
    public const string ProjectUrl = "https://github.com/RobertAgterhuis/MusicBrain";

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
        if (!IsValid(contact)) throw new ArgumentException("Not a valid Wikimedia contact (wikimedia-contact-v1).", nameof(contact));
        return $"Sonstellation/{ProductVersion} ({ProjectUrl}; {contact.Trim()})";
    }
}

/// <summary>
/// Rule <c>setup-finish-v1</c> (D-49, D-51): setup can be finished — and is then locked for good — once the MusicBrainz catalogue is imported,
/// no data job is still queued or running (later imports are the admin screen's business), and the first administrator exists. The codes
/// name what is missing, in this order.
/// </summary>
public static class SetupFinish
{
    public const string Version = "setup-finish-v1";

    public static IReadOnlyList<string> Missing(bool catalogueImported, bool dataJobsActive, bool adminCreated)
    {
        var missing = new List<string>();
        if (!catalogueImported) missing.Add("catalogue");
        if (dataJobsActive) missing.Add("data_jobs_running");
        if (!adminCreated) missing.Add("admin");
        return missing;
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
