using Sonstellation.Application.Narration;
using Sonstellation.Application.Ports;
using Sonstellation.Application.Query;
using Sonstellation.Domain.Admin;
using Sonstellation.Domain.Common;
using Sonstellation.Domain.Narration;
using Sonstellation.Domain.Personal;

namespace Sonstellation.Application.Personal;

/// <summary>
/// D-57: everything the page "AI and your notes" shows about the caller's own AI use — which provider and address their key goes to, the
/// key's state (never the key), their monthly cap, what they used this month and today, and the installation's daily limits and prices.
/// </summary>
public sealed record OwnAiOverview(
    AiProvider Provider,
    string? BaseUrl,
    string NarrationModel,
    string QueryModel,
    OwnAiKeyState KeyState,
    string? KeyHint,
    DateTimeOffset? KeySetAt,
    decimal MonthlyCapEur,
    bool CapIsDefault,
    UsageSummary Usage,
    int NarrationsPerDay,
    int QueriesPerDay,
    IReadOnlyList<ModelPrice> Prices);

/// <summary>
/// D-57: the caller's own AI key and monthly cap. The key is write-only: it goes in, is replaced or removed, and never comes back out of
/// this service. Setting and removing are the user's own acts on their own account: nothing of it is written to the administrators' audit
/// log (which would name the user there); the row's own dates are the record.
/// </summary>
public sealed class OwnAiService(
    PersonalAccountService accounts, IOwnAiStore store, IAiUsageLedger ledger, IAdminStore settings, ICurrentUser user, TimeProvider time)
{
    public async Task<OwnAiOverview> GetAsync(CancellationToken cancellationToken)
    {
        var account = await accounts.RequireAccountAsync(cancellationToken).ConfigureAwait(false);
        var caller = AiCallers.For(user) ?? throw new SignInRequiredException();
        var current = await CurrentAsync(cancellationToken).ConfigureAwait(false);
        var key = await store.GetKeyAsync(account.Id, cancellationToken).ConfigureAwait(false);
        var cap = await store.GetMonthlyCapAsync(account.Id, cancellationToken).ConfigureAwait(false);
        var usage = await ledger.GetUsageAsync(caller.Bucket, DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime), cancellationToken)
            .ConfigureAwait(false);
        return new OwnAiOverview(
            current.Provider,
            current.Provider == AiProvider.OpenAiCompatible ? current.OpenAiCompatibleBaseUrl : null,
            current.NarrationModel,
            current.QueryModel,
            OwnAiKey.StateOf(key?.Binding, current.KeyBinding),
            key?.Hint,
            key?.SetAt,
            cap ?? OwnAiKey.DefaultMonthlyCapEur,
            cap is null,
            WithBothKinds(usage),
            current.NarrationsPerUserPerDay,
            current.QueriesPerUserPerDay,
            current.PriceTable);
    }

    /// <summary>
    /// Stores <paramref name="value"/> as the caller's key for the provider endpoint the installation uses at this moment (rule
    /// own-ai-key-v1), replacing an earlier key. False when it is not a well-formed key; nothing is stored then.
    /// </summary>
    public async Task<bool> SetKeyAsync(string? value, CancellationToken cancellationToken)
    {
        var account = await accounts.RequireAccountAsync(cancellationToken).ConfigureAwait(false);
        var trimmed = value?.Trim();
        if (!OwnAiKey.IsWellFormed(trimmed)) return false;
        var current = await CurrentAsync(cancellationToken).ConfigureAwait(false);
        await store.SetKeyAsync(account.Id, current.KeyBinding, Secret.Create(trimmed!), time.GetUtcNow(), cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>Removes the caller's key; false when there was none. From then on no model is called for them.</summary>
    public async Task<bool> RemoveKeyAsync(CancellationToken cancellationToken)
    {
        var account = await accounts.RequireAccountAsync(cancellationToken).ConfigureAwait(false);
        return await store.RemoveKeyAsync(account.Id, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Sets the caller's own monthly cap; false when it is outside the bounds of rule own-ai-key-v1 (nothing stored).</summary>
    public async Task<bool> SetMonthlyCapAsync(decimal capEur, CancellationToken cancellationToken)
    {
        var account = await accounts.RequireAccountAsync(cancellationToken).ConfigureAwait(false);
        if (!OwnAiKey.IsValidCap(capEur)) return false;
        await store.SetMonthlyCapAsync(account.Id, capEur, time.GetUtcNow(), cancellationToken).ConfigureAwait(false);
        return true;
    }

    private async Task<AdminSettings> CurrentAsync(CancellationToken cancellationToken) =>
        (await settings.GetSettingsAsync(cancellationToken).ConfigureAwait(false))?.Settings ?? AdminSettings.Defaults;

    // The page always shows narrations and questions, also in a month without any; other kinds a later version adds follow by name.
    private static UsageSummary WithBothKinds(UsageSummary usage)
    {
        string[] known = [PathNarrator.Kind, QueryService.Kind];
        var lines = known.Select(kind => usage.Lines.FirstOrDefault(l => l.Kind == kind) ?? new UsageLine(kind, 0, 0, 0, 0, 0m))
            .Concat(usage.Lines.Where(l => !known.Contains(l.Kind)).OrderBy(l => l.Kind, StringComparer.Ordinal))
            .ToList();
        return usage with { Lines = lines };
    }
}
