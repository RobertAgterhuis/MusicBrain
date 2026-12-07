namespace Sonstellation.Api.Contracts;

/// <summary>FR-110: the AI settings an admin changes at run time. version 0 = defaults, nothing saved yet.</summary>
public sealed record AdminSettingsResponse(
    string Provider,
    string NarrationModel,
    string QueryModel,
    string? OpenAiCompatibleBaseUrl,
    decimal MonthlyCapEur,
    int NarrationsPerUserPerDay,
    int QueriesPerUserPerDay,
    int Version,
    string? UpdatedBy,
    DateTimeOffset? UpdatedAt,
    IReadOnlyList<ModelPriceDto> Prices,
    [property: System.ComponentModel.Description("FR-111 / ADR 0011: a data processing agreement with this provider is confirmed; without it nothing personal reaches a prompt.")]
    bool ProviderDpaConfirmed,
    [property: System.ComponentModel.Description("ADR 0008 / slice 4.2: the contact (https URL or e-mail) in the User-Agent of Wikimedia requests; null = none, so the Wikimedia download cannot run.")]
    string? WikimediaContact);

/// <summary>NFR-08: the price of one model in euro per million tokens; the monthly cap is computed with these. A model without a price is not called.</summary>
public sealed record ModelPriceDto(string Model, decimal InputEurPerMillion, decimal OutputEurPerMillion);

/// <summary>FR-110: the full settings plus the version they were based on (a stale version answers 409). Prices left out = keep the stored table.</summary>
public sealed record AdminSettingsRequest(
    string Provider,
    string NarrationModel,
    string QueryModel,
    string? OpenAiCompatibleBaseUrl,
    decimal MonthlyCapEur,
    int NarrationsPerUserPerDay,
    int QueriesPerUserPerDay,
    int Version,
    IReadOnlyList<ModelPriceDto>? Prices = null,
    [property: System.ComponentModel.Description("Left out = not confirmed (fail-safe). A change of provider or base URL clears it in the same save.")]
    bool ProviderDpaConfirmed = false,
    [property: System.ComponentModel.Description("Left out = keep the stored contact; empty = clear it (rule wikimedia-contact-v1).")]
    string? WikimediaContact = null);

/// <summary>ADR 0009: write-only. The stored value is never returned; hint = last 4 characters of a secret of 20 or more characters.</summary>
public sealed record CredentialStatusDto(string Kind, bool IsSet, string? Hint, string? UpdatedBy, DateTimeOffset? UpdatedAt);

/// <summary>ADR 0009: an empty value keeps the stored one; the same value as stored changes nothing.</summary>
public sealed record CredentialRequest(string? Value);

/// <summary>FR-110 audit: who, when, what, old → new. Credential rows never carry values.</summary>
public sealed record AuditEntryDto(Guid Id, DateTimeOffset At, string Actor, string Action, string Target, string? OldValue, string? NewValue);

/// <summary>NFR-06 / D-42: a deleted user to remove in the identity provider by hand (find them by issuer + subject: the Keycloak user id).</summary>
public sealed record AccountDeletionDto(Guid Id, string Issuer, string Subject, DateTimeOffset DeletedAt);
