namespace Sonstellation.Domain.Narration;

/// <summary>FR-110 / NFR-08: what one model costs, in euro per million tokens, as the admin enters it (the provider bills in its own currency).</summary>
public sealed record ModelPrice(string Model, decimal InputEurPerMillion, decimal OutputEurPerMillion)
{
    /// <summary>Cost of a call, rounded up to a hundredth of a cent so the ledger never under-counts.</summary>
    public decimal Cost(long inputTokens, long outputTokens)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(inputTokens);
        ArgumentOutOfRangeException.ThrowIfNegative(outputTokens);
        var exact = ((inputTokens * InputEurPerMillion) + (outputTokens * OutputEurPerMillion)) / 1_000_000m;
        return decimal.Ceiling(exact * 10_000m) / 10_000m;
    }
}

/// <summary>
/// Usage that counts against the limits, of this caller alone (D-57): their model calls today and what they spent or reserved this calendar month.
/// </summary>
public sealed record UsageSnapshot(int CallsToday, decimal SpentThisMonthEur);

public enum CallDecision
{
    Allowed,

    /// <summary>The model has no price in the admin settings: fail closed, a call of unknown cost is never made.</summary>
    PriceUnknown,

    /// <summary>This caller's daily quota is used up (the installation's guard against a runaway loop).</summary>
    QuotaReached,

    /// <summary>The call would take the caller's spend this month over their own monthly cap (D-57; there is no installation-wide cap).</summary>
    CapReached,
}

/// <summary>
/// ADR 0007 §7, named <c>MayCallModel</c> there: deterministic code decides before every model call; a model never decides about its own budget.
/// Order: an unknown price first (nothing to reserve), then the caller's daily quota, then the caller's own monthly cap including this
/// call's reservation. Critical tier: MC/DC tests and mutation testing.
/// </summary>
public static class ModelCallPolicy
{
    public static CallDecision MayCallModel(UsageSnapshot usage, int callsPerDay, decimal monthlyCapEur, decimal? reservationEur)
    {
        ArgumentNullException.ThrowIfNull(usage);
        if (reservationEur is null) return CallDecision.PriceUnknown;
        if (usage.CallsToday >= callsPerDay) return CallDecision.QuotaReached;
        if (usage.SpentThisMonthEur + reservationEur.Value > monthlyCapEur) return CallDecision.CapReached;
        return CallDecision.Allowed;
    }
}
