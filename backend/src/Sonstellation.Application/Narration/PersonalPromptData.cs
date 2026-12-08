using Sonstellation.Application.Paths;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Narration;
using Sonstellation.Domain.Personal;

namespace Sonstellation.Application.Narration;

/// <summary>One of the owner's notes on an artist of the route, as it may enter a prompt (FR-111, scope Notes).</summary>
public sealed record PersonalNoteInput(Guid Artist, string Text);

/// <summary>One of the owner's personal links between two artists of the route, as it may enter a prompt (FR-111, scope PersonalLinks).</summary>
public sealed record PersonalLinkInput(Guid ArtistLow, Guid ArtistHigh, string Label);

/// <summary>
/// ADR 0011 §3: the personal content a narration may include, already passed through rule personal-data-consent-v2. It carries the owner only
/// to store the result owner-scoped; the bundle builder takes the notes and links, never the owner (§4). <see cref="ConsentIds"/> are the
/// consents it rests on (AI-08).
/// </summary>
public sealed record PersonalPromptData(
    UserId Owner, IReadOnlyList<PersonalNoteInput> Notes, IReadOnlyList<PersonalLinkInput> Links, IReadOnlyList<Guid> ConsentIds);

/// <summary>FR-111: where <see cref="PathNarrator"/> gets the caller's consented personal content and keeps the narrations made with it.</summary>
public interface IPersonalNarrationSource
{
    /// <summary>
    /// The caller's personal content on the route's artists that the rule allows, or null when nothing personal may or does apply.
    /// <paramref name="runsOnOwnKey"/>: the model call this is for would run on the caller's own AI key (D-57); without that nothing is read.
    /// </summary>
    Task<PersonalPromptData?> ForPathAsync(PathResult path, bool runsOnOwnKey, CancellationToken cancellationToken);

    Task<StoredNarration?> FindAsync(UserId owner, NarrationCacheKey key, CancellationToken cancellationToken);

    Task SaveAsync(PersonalPromptData data, StoredNarration narration, CancellationToken cancellationToken);
}
