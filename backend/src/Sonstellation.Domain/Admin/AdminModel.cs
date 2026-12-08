using System.Globalization;
using System.Text.RegularExpressions;

using Sonstellation.Domain.Narration;

namespace Sonstellation.Domain.Admin;

/// <summary>
/// FR-110 / ADR 0009: external services whose credential an admin enters on the settings screen (write-only). No AI provider is among them
/// (D-57): an AI key belongs to a user, never to the installation.
/// </summary>
public enum CredentialKind
{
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
/// FR-110 / D-07 / D-57: the settings an admin changes at run time. The provider, its models and (for an openai-compatible provider) its
/// base URL belong to the installation; the key and the monthly cap belong to each user (D-57), so there is no installation key and no
/// global cap here. The daily quotas stay as the installation's guard against a runaway loop on a user's own key. <see cref="Prices"/> is
/// the price table every user's cost is estimated with (NFR-08); null means "the defaults" (and, in an update, "keep the stored table").
/// <see cref="WikimediaContact"/> (slice 4.2, rule wikimedia-contact-v1): the contact in the Wikimedia User-Agent; null in an update means "keep",
/// blank means "clear".
/// </summary>
public sealed partial record AdminSettings(
    AiProvider Provider,
    string NarrationModel,
    string QueryModel,
    string? OpenAiCompatibleBaseUrl,
    int NarrationsPerUserPerDay,
    int QueriesPerUserPerDay,
    IReadOnlyList<ModelPrice>? Prices = null,
    string? WikimediaContact = null)
{
    public const int MaxModelLength = 100;
    public const int MaxDailyQuota = 10_000;
    public const int MaxPrices = 20;
    public const decimal MaxPricePerMillion = 1_000m;

    /// <summary>
    /// Starting prices for the D-09 models in € per million tokens (input / output), taken over 1:1 from Anthropic's dollar list price
    /// (2026-12-05): an approximation the admin keeps current. A model without a price is never called (fail closed).
    /// </summary>
    public static readonly IReadOnlyList<ModelPrice> DefaultPrices =
    [
        new("claude-haiku-5-5", 0.10m, 0.50m),
        new("claude-sonnet-5-5", 2.00m, 10.00m),
    ];

    /// <summary>The price table in effect, ordered by model name.</summary>
    public IReadOnlyList<ModelPrice> PriceTable => [.. (Prices ?? DefaultPrices).OrderBy(p => p.Model, StringComparer.Ordinal)];

    /// <summary>The price of a model, or null when the admin has not entered one.</summary>
    public ModelPrice? PriceFor(string model) => PriceTable.FirstOrDefault(p => string.Equals(p.Model, model, StringComparison.Ordinal));

    /// <summary>D-07 defaults (50 narrations and 20 NL queries per user per day) and D-09 models.</summary>
    public static readonly AdminSettings Defaults = new(AiProvider.Anthropic, "claude-sonnet-5-5", "claude-haiku-5-5", null, 50, 20);

    /// <summary>D-57: the provider endpoint a user's own key must have been entered for to be used now (rule own-ai-key-v1).</summary>
    public Personal.AiKeyBinding KeyBinding => Personal.AiKeyBinding.For(Provider.WireName(), Provider == AiProvider.OpenAiCompatible ? OpenAiCompatibleBaseUrl : null);

    /// <summary>Field names as the API names them, in a fixed order; validation errors and audit rows use these names.</summary>
    public static class Fields
    {
        public const string Provider = "provider";
        public const string NarrationModel = "narrationModel";
        public const string QueryModel = "queryModel";
        public const string OpenAiCompatibleBaseUrl = "openAiCompatibleBaseUrl";
        public const string NarrationsPerUserPerDay = "narrationsPerUserPerDay";
        public const string QueriesPerUserPerDay = "queriesPerUserPerDay";
        public const string Prices = "prices";
        public const string WikimediaContact = "wikimediaContact";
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

        if (NarrationsPerUserPerDay is < 0 or > MaxDailyQuota)
        {
            errors.Add((Fields.NarrationsPerUserPerDay, $"Between 0 and {MaxDailyQuota}."));
        }

        if (QueriesPerUserPerDay is < 0 or > MaxDailyQuota)
        {
            errors.Add((Fields.QueriesPerUserPerDay, $"Between 0 and {MaxDailyQuota}."));
        }

        if (!PricesValid(PriceTable))
        {
            errors.Add((Fields.Prices,
                $"At most {MaxPrices} distinct models (letters, digits and . _ : / -), each price between 0 and {MaxPricePerMillion.ToString(CultureInfo.InvariantCulture)} with at most four decimals."));
        }

        // ADR 0008 / slice 4.2: the contact Wikimedia's User-Agent policy asks for. Blank means none (in an update: clear it).
        if (!string.IsNullOrWhiteSpace(WikimediaContact) && !Ops.WikimediaContact.IsValid(WikimediaContact))
        {
            errors.Add((Fields.WikimediaContact, "An https URL or an e-mail address, at most 200 characters, without ( ) ; or control characters."));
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
        Add(Fields.NarrationsPerUserPerDay, Count(before.NarrationsPerUserPerDay), Count(after.NarrationsPerUserPerDay));
        Add(Fields.QueriesPerUserPerDay, Count(before.QueriesPerUserPerDay), Count(after.QueriesPerUserPerDay));
        Add(Fields.Prices, PriceText(before.PriceTable), PriceText(after.PriceTable));
        Add(Fields.WikimediaContact, before.WikimediaContact, after.WikimediaContact);
        return changes;
    }

    /// <summary>The price table as one invariant line, e.g. "claude-haiku-5-5 0.1/0.5; claude-sonnet-5-5 2/10" (audit).</summary>
    public static string PriceText(IReadOnlyList<ModelPrice> prices)
    {
        ArgumentNullException.ThrowIfNull(prices);
        return string.Join("; ", prices.Select(p =>
            $"{p.Model} {p.InputEurPerMillion.ToString("0.####", CultureInfo.InvariantCulture)}/{p.OutputEurPerMillion.ToString("0.####", CultureInfo.InvariantCulture)}"));
    }

    private static bool PricesValid(IReadOnlyList<ModelPrice> prices) =>
        prices.Count <= MaxPrices
        && prices.Select(p => p.Model).Distinct(StringComparer.Ordinal).Count() == prices.Count
        && prices.All(p => !string.IsNullOrEmpty(p.Model) && p.Model.Length <= MaxModelLength && ModelPattern().IsMatch(p.Model)
            && IsPrice(p.InputEurPerMillion) && IsPrice(p.OutputEurPerMillion));

    private static bool IsPrice(decimal value) => value >= 0 && value <= MaxPricePerMillion && decimal.Round(value, 4) == value;

    private static string Count(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static void CheckModel(string field, string? model, List<(string, string)> errors)
    {
        if (string.IsNullOrEmpty(model) || model.Length > MaxModelLength || !ModelPattern().IsMatch(model))
        {
            errors.Add((field, $"1 to {MaxModelLength} characters: letters, digits and . _ : / -"));
        }
    }

    // Every user's own key travels to this host (security review 2026-12-05, D-57): plain http only on the loopback interface (a local Ollama).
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

    /// <summary>NFR-06 / D-42: an administrator removed a deleted user's sign-in account in the identity provider; the user is not named.</summary>
    AccountDeletionHandled,

    /// <summary>ADR 0018: an administrator asked the worker to cancel a job (target: the job id).</summary>
    JobCancelRequested,

    /// <summary>Slice 4.3 (D-53): an administrator started a data update (target: the sources; new value: a lifted delete guard, if any).</summary>
    DataUpdateRequested,

    /// <summary>Slice 4.3: an administrator asked for an update check now (target: <c>update-check</c>).</summary>
    UpdateCheckRequested,

    /// <summary>Slice 4.4 (D-54): an administrator started database maintenance (target: <c>maintenance</c>).</summary>
    MaintenanceRequested,

    /// <summary>Slice 4.2 (D-51): setup asked the worker to create the first administrator (target: <c>first-admin</c>; never the address).</summary>
    FirstAdminRequested,

    /// <summary>Slice 4.2 (D-49): setup was finished; from then on it answers nobody (target: <c>installation</c>).</summary>
    SetupFinished,

    /// <summary>Slice 4.2 (rule installation-v2): an installation with an imported catalogue was adopted as set up, without the setup screen.</summary>
    InstallationAdopted,

    /// <summary>Slice 4.9 (D-60): someone was put on the user list (target: the entry id; new value: the role). Never the address.</summary>
    UserInvited,

    /// <summary>Slice 4.9: a user's role was changed (old → new).</summary>
    UserRoleChanged,

    /// <summary>Slice 4.9: a user was disabled (no access; the entry is kept).</summary>
    UserDisabled,

    /// <summary>Slice 4.9: a disabled user was enabled again.</summary>
    UserEnabled,

    /// <summary>Slice 4.9: an entry was removed from the user list (old value: its role and status).</summary>
    UserRemoved,

    /// <summary>Slice 4.9: an invited person signed in for the first time; the entry is bound to them from then on (the actor is that person).</summary>
    UserFirstSignIn,

    /// <summary>Slice 4.9: a new temporary password was issued for an invitation (never the password).</summary>
    UserPasswordReissued,

    /// <summary>Slice 4.9: an account from before the user list was put on it when the list arrived (migration UserList; new value: the role).</summary>
    UserAdopted,

    /// <summary>Slice 4.9: the address of an entry that had none was recorded from the provider's own record of the account (no values: an address is never audited).</summary>
    UserAddressRecorded,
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

    public static AuditEntry AccountDeletionHandled(Guid id, DateTimeOffset at, Actor actor) =>
        new(id, at, actor, AuditAction.AccountDeletionHandled, "identity-provider-account", null, null);

    /// <summary>ADR 0018: an administrator asked the worker to cancel a job; the target is the job id, never its payload.</summary>
    public static AuditEntry JobCancelRequested(Guid id, DateTimeOffset at, Actor actor, Guid jobId) =>
        new(id, at, actor, AuditAction.JobCancelRequested, "job:" + jobId.ToString("D"), null, null);

    /// <summary>Slice 4.3: a data update of <paramref name="sources"/> (wire names); <paramref name="largeDeleteFor"/> names the sources whose delete guard was lifted.</summary>
    public static AuditEntry DataUpdateRequested(Guid id, DateTimeOffset at, Actor actor, IEnumerable<string> sources, IEnumerable<string> largeDeleteFor)
    {
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(largeDeleteFor);
        var lifted = string.Join(",", largeDeleteFor);
        return new(id, at, actor, AuditAction.DataUpdateRequested, "sources:" + string.Join(",", sources), null,
            lifted.Length == 0 ? null : "allow-large-delete:" + lifted);
    }

    public static AuditEntry UpdateCheckRequested(Guid id, DateTimeOffset at, Actor actor) =>
        new(id, at, actor, AuditAction.UpdateCheckRequested, "update-check", null, null);

    public static AuditEntry MaintenanceRequested(Guid id, DateTimeOffset at, Actor actor) =>
        new(id, at, actor, AuditAction.MaintenanceRequested, "maintenance", null, null);

    /// <summary>Slice 4.2: setup queued the first-admin job; the e-mail address and password are never part of the audit.</summary>
    public static AuditEntry FirstAdminRequested(Guid id, DateTimeOffset at, Actor actor) =>
        new(id, at, actor, AuditAction.FirstAdminRequested, "first-admin", null, null);

    /// <summary>Slice 4.2: setup was finished.</summary>
    public static AuditEntry SetupFinished(Guid id, DateTimeOffset at, Actor actor) =>
        new(id, at, actor, AuditAction.SetupFinished, "installation", null, null);

    /// <summary>
    /// Slice 4.9 (D-60): a change of the user list. The target is the entry's id, never the e-mail address: the change log outlives the entry,
    /// and an address must go when its entry goes (processing register). Values are role and status names; never a password.
    /// </summary>
    public static AuditEntry UserList(Guid id, DateTimeOffset at, Actor actor, AuditAction action, Guid entryId, string? oldValue, string? newValue) =>
        action is AuditAction.UserInvited or AuditAction.UserRoleChanged or AuditAction.UserDisabled or AuditAction.UserEnabled
            or AuditAction.UserRemoved or AuditAction.UserFirstSignIn or AuditAction.UserPasswordReissued or AuditAction.UserAdopted
            or AuditAction.UserAddressRecorded
            ? new(id, at, actor, action, UserTarget(entryId), oldValue, newValue)
            : throw new ArgumentOutOfRangeException(nameof(action), action, "Not a user-list action.");

    public static string UserTarget(Guid entryId) => "user:" + entryId.ToString("D");
}
