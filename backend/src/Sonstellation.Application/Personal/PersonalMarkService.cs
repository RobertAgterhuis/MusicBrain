using Sonstellation.Application.Ports;
using Sonstellation.Domain.Catalog;
using Sonstellation.Domain.Personal;

namespace Sonstellation.Application.Personal;

/// <summary>A personal link as the artist page lists it: the other artist (from the catalog) and the owner's label.</summary>
public sealed record PersonalLinkView(Guid Id, Artist Other, string Label);

public abstract record MarkChange
{
    private MarkChange() { }

    public sealed record Invalid(IReadOnlyList<(string Field, string Message)> Errors) : MarkChange;

    public sealed record NotFound : MarkChange;

    public sealed record Duplicate : MarkChange;

    public sealed record LimitReached : MarkChange;

    public sealed record Done(Guid? Id) : MarkChange;
}

/// <summary>
/// FR-093 / FR-094: personal links between artists, tags and favourites. Rules personal-link-v1 and tag-v1 are checked before the store;
/// both ends must be catalog artists; every use case resolves the caller first and checks owner-access-v1 on what the store returns.
/// </summary>
public sealed class PersonalMarkService(
    PersonalAccountService accounts, IPersonalMarkStore store, IPathGraph graph, TimeProvider time, IIdGenerator ids)
{
    public async Task<IReadOnlyList<PersonalLinkView>?> LinksAsync(Guid artist, CancellationToken cancellationToken)
    {
        var me = await accounts.RequireAccountAsync(cancellationToken).ConfigureAwait(false);
        var links = (await store.GetLinksAsync(me.Id, artist, cancellationToken).ConfigureAwait(false))
            .Where(l => OwnerAccess.Allows(true, me.Id, l.Owner) && (l.Low == artist || l.High == artist)).ToList();
        var others = links.Select(l => l.Low == artist ? l.High : l.Low).Distinct().ToList();
        var known = (await graph.GetArtistsAsync(others, cancellationToken).ConfigureAwait(false)).ToDictionary(a => a.Id.Value);
        return [.. links
            .Select(l => (Link: l, Other: l.Low == artist ? l.High : l.Low))
            .Where(x => known.ContainsKey(x.Other))
            .OrderBy(x => known[x.Other].SortName, StringComparer.Ordinal).ThenBy(x => x.Link.Id)
            .Select(x => new PersonalLinkView(x.Link.Id, known[x.Other], x.Link.Label))];
    }

    public async Task<MarkChange> CreateLinkAsync(Guid from, Guid to, string? label, CancellationToken cancellationToken)
    {
        var me = await accounts.RequireAccountAsync(cancellationToken).ConfigureAwait(false);
        var errors = PersonalLinkRules.Validate(from, to, label);
        if (errors.Count > 0) return new MarkChange.Invalid(errors);
        if ((await graph.GetArtistsAsync([from, to], cancellationToken).ConfigureAwait(false)).Count != 2) return new MarkChange.NotFound();
        var (low, high) = PersonalLinkRules.Canonical(from, to);
        var (outcome, link) = await store.CreateLinkAsync(me.Id, ids.NewId(), low, high, label!.Trim(), time.GetUtcNow(), cancellationToken)
            .ConfigureAwait(false);
        return outcome == MarkWriteOutcome.Done ? new MarkChange.Done(link!.Id) : Map(outcome);
    }

    public async Task<MarkChange> UpdateLinkAsync(Guid id, string? label, CancellationToken cancellationToken)
    {
        var me = await accounts.RequireAccountAsync(cancellationToken).ConfigureAwait(false);
        var errors = PersonalLinkRules.ValidateLabel(label);
        if (errors.Count > 0) return new MarkChange.Invalid(errors);
        return Map(await store.UpdateLinkAsync(me.Id, id, label!.Trim(), time.GetUtcNow(), cancellationToken).ConfigureAwait(false), id);
    }

    public async Task<MarkChange> DeleteLinkAsync(Guid id, CancellationToken cancellationToken)
    {
        var me = await accounts.RequireAccountAsync(cancellationToken).ConfigureAwait(false);
        return Map(await store.DeleteLinkAsync(me.Id, id, cancellationToken).ConfigureAwait(false), id);
    }

    /// <summary>The caller's favourite flag and tags on a catalog artist; null for an unknown artist.</summary>
    public async Task<ArtistMarks?> MarksAsync(Guid artist, CancellationToken cancellationToken)
    {
        var me = await accounts.RequireAccountAsync(cancellationToken).ConfigureAwait(false);
        if ((await graph.GetArtistsAsync([artist], cancellationToken).ConfigureAwait(false)).Count == 0) return null;
        return await store.GetMarksAsync(me.Id, artist, cancellationToken).ConfigureAwait(false);
    }

    public async Task<MarkChange> SetMarksAsync(Guid artist, bool favourite, IReadOnlyList<string?>? tags, CancellationToken cancellationToken)
    {
        var me = await accounts.RequireAccountAsync(cancellationToken).ConfigureAwait(false);
        var (clean, errors) = TagRules.ValidateSet(tags ?? []);
        if (errors.Count > 0) return new MarkChange.Invalid(errors);
        if ((await graph.GetArtistsAsync([artist], cancellationToken).ConfigureAwait(false)).Count == 0) return new MarkChange.NotFound();
        return Map(await store.SetMarksAsync(me.Id, artist, favourite, clean, ids.NewId, time.GetUtcNow(), cancellationToken).ConfigureAwait(false));
    }

    public async Task<IReadOnlyList<TagCount>> TagsAsync(CancellationToken cancellationToken)
    {
        var me = await accounts.RequireAccountAsync(cancellationToken).ConfigureAwait(false);
        return await store.GetTagsAsync(me.Id, cancellationToken).ConfigureAwait(false);
    }

    private static MarkChange Map(MarkWriteOutcome outcome, Guid? id = null) => outcome switch
    {
        MarkWriteOutcome.Done => new MarkChange.Done(id),
        MarkWriteOutcome.Duplicate => new MarkChange.Duplicate(),
        MarkWriteOutcome.LimitReached => new MarkChange.LimitReached(),
        _ => new MarkChange.NotFound(),
    };
}
