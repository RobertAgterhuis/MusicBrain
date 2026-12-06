namespace Sonstellation.Domain.Personal;

/// <summary>FR-111 / ADR 0011 §3: what a consent covers. Each is granted and revoked on its own.</summary>
public enum ConsentScope
{
    /// <summary>The user's own notes (their latest text).</summary>
    Notes,

    /// <summary>The labels of the user's own personal links.</summary>
    PersonalLinks,
}

/// <summary>One scope's consent of one user: when it was last granted and, if so, when it was revoked. Its id names it in traces (AI-08).</summary>
public sealed record ScopedConsent(Guid Id, ConsentScope Scope, AiConsent Consent);

/// <summary>
/// Rule <c>personal-data-consent-v1</c> (FR-111, ADR 0011 §3, §6; Critical): personal content reaches a prompt only when every condition
/// holds — the request comes from a signed-in user, about content that user owns, with an active consent for that scope at the moment of the
/// request, and the administrator has confirmed a data processing agreement with the configured AI provider. One false condition is enough
/// to keep everything personal out.
/// </summary>
public static class PersonalDataConsent
{
    public const string RuleVersion = "personal-data-consent-v1";

    public static bool MayIncludePersonalData(bool signedIn, bool ownsContent, AiConsent? consent, bool providerDpaConfirmed, DateTimeOffset now) =>
        signedIn && ownsContent && consent is not null && consent.IsActiveAt(now) && providerDpaConfirmed;

    public static string WireName(ConsentScope scope) => scope switch
    {
        ConsentScope.Notes => "notes",
        ConsentScope.PersonalLinks => "personalLinks",
        _ => throw new ArgumentOutOfRangeException(nameof(scope), scope, null),
    };

    public static ConsentScope? FromWireName(string? wire) => wire switch
    {
        "notes" => ConsentScope.Notes,
        "personalLinks" => ConsentScope.PersonalLinks,
        _ => null,
    };
}
