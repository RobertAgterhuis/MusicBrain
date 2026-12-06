using Sonstellation.Application.Narration;
using Sonstellation.Application.Paths;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Admin;
using Sonstellation.Domain.Narration;
using Sonstellation.Domain.Personal;

namespace Sonstellation.Application.Personal;

/// <summary>
/// FR-111 / ADR 0011 §3: decides per scope with <see cref="PersonalDataConsent.MayIncludePersonalData"/> and reads only what a scope allows —
/// nothing is read for a scope without an active consent, nor at all without a confirmed data processing agreement or a signed-in account.
/// The notes and links come from owner-scoped stores (row-level security), so the content is the caller's own by construction.
/// </summary>
public sealed class PersonalNarrationSource(
    ICurrentUser user,
    IPersonalAccountStore accounts,
    IPersonalConsentStore consents,
    IPersonalNoteStore notes,
    IPersonalMarkStore marks,
    IPersonalNarrationStore narrations,
    TimeProvider time) : IPersonalNarrationSource
{
    public async Task<PersonalPromptData?> ForPathAsync(PathResult path, AdminSettings settings, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(settings);
        if (!settings.ProviderDpaConfirmed) return null;
        var identity = user.IsAuthenticated ? OidcIdentity.From(user.Issuer, user.Subject) : null;
        if (identity is null) return null;
        var account = await accounts.FindAsync(identity, cancellationToken).ConfigureAwait(false);
        if (account is null) return null;

        var now = time.GetUtcNow();
        var granted = (await consents.GetAsync(account.Id, cancellationToken).ConfigureAwait(false))
            .Where(c => PersonalDataConsent.MayIncludePersonalData(signedIn: true, ownsContent: true, c.Consent, settings.ProviderDpaConfirmed, now))
            .ToDictionary(c => c.Scope);
        if (granted.Count == 0) return null;

        var artists = path.Nodes.Select(n => n.Id.Value).Distinct().ToList();
        var used = new List<Guid>();
        IReadOnlyList<PersonalNoteInput> noteInputs = [];
        if (granted.TryGetValue(ConsentScope.Notes, out var notesConsent))
        {
            var found = await notes.GetArtistNotesAsync(account.Id, artists, cancellationToken).ConfigureAwait(false);
            noteInputs = [.. artists.Where(found.ContainsKey).Select(a => new PersonalNoteInput(a, found[a]))];
            if (noteInputs.Count > 0) used.Add(notesConsent.Id);
        }

        IReadOnlyList<PersonalLinkInput> linkInputs = [];
        if (granted.TryGetValue(ConsentScope.PersonalLinks, out var linksConsent))
        {
            var found = await marks.GetLinksAmongAsync(account.Id, artists, cancellationToken).ConfigureAwait(false);
            linkInputs = [.. found.OrderBy(l => l.Low).ThenBy(l => l.High).Select(l => new PersonalLinkInput(l.Low, l.High, l.Label))];
            if (linkInputs.Count > 0) used.Add(linksConsent.Id);
        }

        return used.Count == 0 ? null : new PersonalPromptData(account.Id, noteInputs, linkInputs, used);
    }

    public Task<StoredNarration?> FindAsync(UserId owner, NarrationCacheKey key, CancellationToken cancellationToken) =>
        narrations.FindAsync(owner, key, cancellationToken);

    public Task SaveAsync(PersonalPromptData data, StoredNarration narration, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(data);
        return narrations.SaveAsync(data.Owner, narration, data.ConsentIds, cancellationToken);
    }
}
