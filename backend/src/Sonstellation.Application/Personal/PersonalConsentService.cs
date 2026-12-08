using Sonstellation.Application.Ports;
using Sonstellation.Domain.Admin;
using Sonstellation.Domain.Personal;

namespace Sonstellation.Application.Personal;

/// <summary>
/// The consent settings page (FR-111): per scope its state, plus what the user needs to decide — which provider their notes would go to,
/// and whether they have a usable key of their own for it (D-57: without one nothing personal is ever sent, whatever the consent says).
/// </summary>
public sealed record ConsentOverview(IReadOnlyList<ConsentState> Scopes, AiProvider Provider, OwnAiKeyState OwnKey);

/// <summary>One scope: active now or not, when last granted and when revoked (null when never).</summary>
public sealed record ConsentState(ConsentScope Scope, bool Active, Guid? ConsentId, DateTimeOffset? GrantedAt, DateTimeOffset? RevokedAt);

/// <summary>
/// FR-111 / ADR 0011 §5: grant and revoke per scope. Off by default; a revocation applies to the next request (the rule is evaluated on every
/// narration) and deletes the narrations made with the user's personal data in the same transaction.
/// </summary>
public sealed class PersonalConsentService(
    PersonalAccountService accounts, IPersonalConsentStore consents, IOwnAiStore ownAi, IAdminStore settings, TimeProvider time, IIdGenerator ids)
{
    public async Task<ConsentOverview> GetAsync(CancellationToken cancellationToken)
    {
        var account = await accounts.RequireAccountAsync(cancellationToken).ConfigureAwait(false);
        return await OverviewAsync(account.Id, cancellationToken).ConfigureAwait(false);
    }

    public async Task<ConsentOverview> GrantAsync(ConsentScope scope, CancellationToken cancellationToken)
    {
        var account = await accounts.RequireAccountAsync(cancellationToken).ConfigureAwait(false);
        await consents.GrantAsync(account.Id, scope, ids.NewId(), time.GetUtcNow(), cancellationToken).ConfigureAwait(false);
        return await OverviewAsync(account.Id, cancellationToken).ConfigureAwait(false);
    }

    public async Task<ConsentOverview> RevokeAsync(ConsentScope scope, CancellationToken cancellationToken)
    {
        var account = await accounts.RequireAccountAsync(cancellationToken).ConfigureAwait(false);
        await consents.RevokeAsync(account.Id, scope, time.GetUtcNow(), cancellationToken).ConfigureAwait(false);
        return await OverviewAsync(account.Id, cancellationToken).ConfigureAwait(false);
    }

    private async Task<ConsentOverview> OverviewAsync(UserId owner, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var latest = (await consents.GetAsync(owner, cancellationToken).ConfigureAwait(false)).ToDictionary(c => c.Scope);
        var current = (await settings.GetSettingsAsync(cancellationToken).ConfigureAwait(false))?.Settings ?? AdminSettings.Defaults;
        var key = await ownAi.GetKeyAsync(owner, cancellationToken).ConfigureAwait(false);
        var scopes = Enum.GetValues<ConsentScope>().Select(scope => latest.TryGetValue(scope, out var c)
            ? new ConsentState(scope, c.Consent.IsActiveAt(now), c.Id, c.Consent.GrantedAt, c.Consent.RevokedAt)
            : new ConsentState(scope, false, null, null, null)).ToList();
        return new ConsentOverview(scopes, current.Provider, OwnAiKey.StateOf(key?.Binding, current.KeyBinding));
    }
}
