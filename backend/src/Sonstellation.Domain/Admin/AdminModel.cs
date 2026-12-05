using System.Globalization;
using System.Text.RegularExpressions;

namespace Sonstellation.Domain.Admin;

/// <summary>FR-110 / ADR 0009: external services whose credential an admin enters on the settings screen (write-only).</summary>
public enum CredentialKind
{
    Anthropic,
    OpenAiCompatible,
    Spotify,
    YouTube,
    Discogs,
    LastFm,
}

/// <summary>AI provider selectable in the admin UI (D-09, ADR 0007).</summary>
public enum AiProvider
{
    Anthropic,
    OpenAiCompatible,
}

public static class AdminWireNames
{
    public static readonly IReadOnlyList<CredentialKind> AllKinds = Enum.GetValues<CredentialKind>();

    public static string WireName(this CredentialKind kind) => kind switch
    {
        CredentialKind.Anthropic => "anthropic",
        CredentialKind.OpenAiCompatible => "openai-compatible",
        CredentialKind.Spotify => "spotify",
        CredentialKind.YouTube => "youtube",
        CredentialKind.Discogs => "discogs",
        CredentialKind.LastFm => "lastfm",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown credential kind."),
    };

    public static bool TryParseKind(string? text, out CredentialKind kind)
    {
        foreach (var candidate in AllKinds)
        {
            if (string.Equals(candidate.WireName(), text, StringComparison.Ordinal))
            {
                kind = candidate;
                return true;
            }
        }

        kind = default;
        return false;
    }

    public static string WireName(this AiProvider provider) => provider switch
    {
        AiProvider.Anthropic => "anthropic",
        AiProvider.OpenAiCompatible => "openai-compatible",
        _ => throw new ArgumentOutOfRangeException(nameof(provider), provider, "Unknown AI provider."),
    };

    public static bool TryParseProvider(string? text, out AiProvider provider)
    {
        foreach (var candidate in Enum.GetValues<AiProvider>())
        {
            if (string.Equals(candidate.WireName(), text, StringComparison.Ordinal))
            {
                provider = candidate;
                return true;
            }
        }

        provider = default;
        return false;
    }
}

/// <summary>
/// FR-110 / D-07: the settings an admin changes at run time. Prices per model (for the cost cap) join with the narration slice, where the cap
/// is enforced.
/// </summary>
public sealed partial record AdminSettings(
    AiProvider Provider,
    string NarrationModel,
    string QueryModel,
    string? OpenAiCompatibleBaseUrl,
    decimal MonthlyCapEur,
    int NarrationsPerUserPerDay,
    int QueriesPerUserPerDay)
{
    public const int MaxModelLength = 100;
    public const decimal MaxMonthlyCapEur = 10_000m;
    public const int MaxDailyQuota = 10_000;

    /// <summary>D-07 defaults (€25/month, 50 narrations and 20 NL queries per user per day) and D-09 models.</summary>
    public static readonly AdminSettings Defaults = new(AiProvider.Anthropic, "claude-sonnet-5-5", "claude-haiku-5-5", null, 25m, 50, 20);

    /// <summary>Field names as the API names them, in a fixed order; validation errors and audit rows use these names.</summary>
    public static class Fields
    {
        public const string Provider = "provider";
        public const string NarrationModel = "narrationModel";
        public const string QueryModel = "queryModel";
        public const string OpenAiCompatibleBaseUrl = "openAiCompatibleBaseUrl";
        public const string MonthlyCapEur = "monthlyCapEur";
        public const string NarrationsPerUserPerDay = "narrationsPerUserPerDay";
        public const string QueriesPerUserPerDay = "queriesPerUserPerDay";
    }

    /// <summary>Every rule broken, field by field in the fixed order (empty when valid).</summary>
    public IReadOnlyList<(string Field, string Message)> Validate()
    {
        var errors = new List<(string, string)>();
        CheckModel(Fields.NarrationModel, NarrationModel, errors);
        CheckModel(Fields.QueryModel, QueryModel, errors);
        if (OpenAiCompatibleBaseUrl is null)
        {
            if (Provider == AiProvider.OpenAiCompatible)
            {
                errors.Add((Fields.OpenAiCompatibleBaseUrl, "Required when the provider is openai-compatible."));
            }
        }
        else if (!IsBaseUrl(OpenAiCompatibleBaseUrl))
        {
            errors.Add((Fields.OpenAiCompatibleBaseUrl,
                "An absolute https URL (http only for localhost) without credentials, query or fragment."));
        }

        if (MonthlyCapEur < 0 || MonthlyCapEur > MaxMonthlyCapEur || decimal.Round(MonthlyCapEur, 2) != MonthlyCapEur)
        {
            errors.Add((Fields.MonthlyCapEur, $"Between 0 and {MaxMonthlyCapEur.ToString(CultureInfo.InvariantCulture)}, at most two decimals."));
        }

        if (NarrationsPerUserPerDay is < 0 or > MaxDailyQuota)
        {
            errors.Add((Fields.NarrationsPerUserPerDay, $"Between 0 and {MaxDailyQuota}."));
        }

        if (QueriesPerUserPerDay is < 0 or > MaxDailyQuota)
        {
            errors.Add((Fields.QueriesPerUserPerDay, $"Between 0 and {MaxDailyQuota}."));
        }

        return errors;
    }

    /// <summary>The fields that differ, in the fixed order, as invariant text (audit: old → new).</summary>
    public static IReadOnlyList<SettingChange> Diff(AdminSettings before, AdminSettings after)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        var changes = new List<SettingChange>();
        void Add(string field, string? a, string? b)
        {
            if (!string.Equals(a, b, StringComparison.Ordinal)) changes.Add(new SettingChange(field, a, b));
        }

        Add(Fields.Provider, before.Provider.WireName(), after.Provider.WireName());
        Add(Fields.NarrationModel, before.NarrationModel, after.NarrationModel);
        Add(Fields.QueryModel, before.QueryModel, after.QueryModel);
        Add(Fields.OpenAiCompatibleBaseUrl, before.OpenAiCompatibleBaseUrl, after.OpenAiCompatibleBaseUrl);
        Add(Fields.MonthlyCapEur, Money(before.MonthlyCapEur), Money(after.MonthlyCapEur));
        Add(Fields.NarrationsPerUserPerDay, Count(before.NarrationsPerUserPerDay), Count(after.NarrationsPerUserPerDay));
        Add(Fields.QueriesPerUserPerDay, Count(before.QueriesPerUserPerDay), Count(after.QueriesPerUserPerDay));
        return changes;
    }

    private static string Money(decimal value) => value.ToString("0.00", CultureInfo.InvariantCulture);

    private static string Count(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static void CheckModel(string field, string? model, List<(string, string)> errors)
    {
        if (string.IsNullOrEmpty(model) || model.Length > MaxModelLength || !ModelPattern().IsMatch(model))
        {
            errors.Add((field, $"1 to {MaxModelLength} characters: letters, digits and . _ : / -"));
        }
    }

    // The credential travels to this host (security review 2026-12-05): plain http only on the loopback interface (a local Ollama).
    private static bool IsBaseUrl(string text) =>
        Uri.TryCreate(text, UriKind.Absolute, out var url)
        && (url.Scheme == Uri.UriSchemeHttps || (url.Scheme == Uri.UriSchemeHttp && url.IsLoopback))
        && !string.IsNullOrEmpty(url.Host)
        && string.IsNullOrEmpty(url.UserInfo)
        && string.IsNullOrEmpty(url.Query)
        && string.IsNullOrEmpty(url.Fragment)
        && text.Length <= 500;

    [GeneratedRegex("^[A-Za-z0-9._:/-]+$", RegexOptions.CultureInvariant)]
    private static partial Regex ModelPattern();
}

public sealed record SettingChange(string Field, string? OldValue, string? NewValue);

/// <summary>Who made a change: the token subject and, for admins only, their user name (FR-110 "who"; no e-mail, NFR-06).</summary>
public sealed record Actor(string Subject, string? Name)
{
    public string Display => string.IsNullOrWhiteSpace(Name) ? Subject : Name;
}

public enum AuditAction
{
    SettingChanged,
    CredentialSet,
    CredentialCleared,
}

/// <summary>FR-110 audit row: who, when, what, old → new. Credentials never carry a value: both sides are null (ADR 0009 §3).</summary>
public sealed record AuditEntry(Guid Id, DateTimeOffset At, Actor Actor, AuditAction Action, string Target, string? OldValue, string? NewValue)
{
    public static AuditEntry Setting(Guid id, DateTimeOffset at, Actor actor, SettingChange change)
    {
        ArgumentNullException.ThrowIfNull(change);
        return new(id, at, actor, AuditAction.SettingChanged, change.Field, change.OldValue, change.NewValue);
    }

    public static AuditEntry Credential(Guid id, DateTimeOffset at, Actor actor, CredentialKind kind, bool cleared) =>
        new(id, at, actor, cleared ? AuditAction.CredentialCleared : AuditAction.CredentialSet, kind.WireName(), null, null);
}
