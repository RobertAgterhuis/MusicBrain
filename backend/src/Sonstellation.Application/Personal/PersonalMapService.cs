using Sonstellation.Application.Ports;
using Sonstellation.Domain.Catalog;
using Sonstellation.Domain.Common;
using Sonstellation.Domain.Paths;
using Sonstellation.Domain.Personal;

namespace Sonstellation.Application.Personal;

/// <summary>
/// A map as shown: its artists in map order, the catalog relations among them, the owner's notes on those artists (FR-092) and personal links
/// among them (FR-093) — both on a shared map too — and the owner's favourites and tags (FR-094; never on a shared map).
/// </summary>
public sealed record MapView(
    MapRecord Map, IReadOnlyList<Artist> Artists, IReadOnlyList<Relation> Relations, bool RelationsComplete, DataVersion DataVersion,
    IReadOnlyDictionary<Guid, string> Notes, IReadOnlyList<PersonalLinkRecord> PersonalLinks, IReadOnlyDictionary<Guid, ArtistMarks> Marks);

public sealed record TrailView(TrailRecord Trail, IReadOnlyList<Artist> Artists);

public abstract record MapChange
{
    private MapChange() { }

    public sealed record Invalid(IReadOnlyList<(string Field, string Message)> Errors) : MapChange;

    public sealed record NotFound : MapChange;

    /// <summary>Someone saved in between (another tab): the caller's version is stale. Nothing written.</summary>
    public sealed record Conflict : MapChange;

    public sealed record Done(Guid Id) : MapChange;
}

/// <summary>
/// FR-091 / D-41: trails saved per signed-in session, maps (from a trail or by hand) and read-only share links. Every use case first resolves
/// the caller's account and checks owner-access-v1 on what it reads; row-level security enforces the same in the database.
/// </summary>
/// <summary>FR-096: what an export needs besides the map: the public site for links back, the language of those links, and the licence mode.</summary>
public sealed record VaultOptions(Uri SiteUrl, string Locale, bool IncludeExportedAt, bool CommercialMode);

/// <summary>FR-096: the ZIP and the file name to offer.</summary>
public sealed record VaultExport(string FileName, byte[] Content);

public sealed class PersonalMapService(
    PersonalAccountService accounts, IPersonalMapStore store, IPathGraph graph, IGraphReadModel catalog, TimeProvider time, IIdGenerator ids,
    ISecretGenerator secrets, IPersonalNoteStore notes, IPersonalMarkStore marks)
{
    public static readonly IReadOnlySet<string> Lenses = new HashSet<string>(StringComparer.Ordinal) { "people", "sound", "credits" };
    public const int MinYear = 1000;
    public const int MaxYear = 2100;
    public const int TrailListLimit = 20;

    /// <summary>The trail list shows at most this many artists per trail (a trail may have 500); keeping a trail still takes all of them.</summary>
    public const int TrailListArtists = 50;

    /// <summary>The cap on relations drawn on a map; beyond it (or when an artist's adjacency is over budget) the view says "incomplete".</summary>
    public const int MaxRelations = 500;
    private const int MaxAdjacencyRows = 20_000;

    private static readonly Traversal AllRelations = new(Enum.GetValues<RelationType>().ToHashSet(), WriterCredits: true);

    /// <summary>A signed-in visit to an artist page (rule trail-session-v1). Unknown artists, lenses or years are refused (null).</summary>
    public async Task<TrailHead?> RecordStepAsync(Guid artist, string lens, int? year, CancellationToken cancellationToken)
    {
        var me = await accounts.RequireAccountAsync(cancellationToken).ConfigureAwait(false);
        if (!Lenses.Contains(lens) || year is < MinYear or > MaxYear) return null;
        if ((await graph.GetArtistsAsync([artist], cancellationToken).ConfigureAwait(false)).Count == 0) return null;
        return await store.RecordStepAsync(me.Id, new EntityRef(EntityKind.Artist, artist), lens, year, time.GetUtcNow(), ids.NewId(), cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<TrailView>> ListTrailsAsync(CancellationToken cancellationToken)
    {
        var me = await accounts.RequireAccountAsync(cancellationToken).ConfigureAwait(false);
        var trails = await store.ListTrailsAsync(me.Id, TrailListLimit, cancellationToken).ConfigureAwait(false);
        var shown = trails.Select(t => (Trail: t, Ids: t.Artists.Take(TrailListArtists).ToList())).ToList();
        var artists = await ArtistsAsync(shown.SelectMany(t => t.Ids), cancellationToken).ConfigureAwait(false);
        return [.. shown.Select(t => new TrailView(t.Trail, Ordered(t.Ids, artists)))];
    }

    public async Task<MapChange> KeepTrailAsync(Guid trailId, string? name, string? description, CancellationToken cancellationToken)
    {
        var me = await accounts.RequireAccountAsync(cancellationToken).ConfigureAwait(false);
        var trail = await store.GetTrailAsync(me.Id, trailId, cancellationToken).ConfigureAwait(false);
        if (trail is null) return new MapChange.NotFound();
        var draft = new MapDraft(name?.Trim() ?? "", MapRules.CleanDescription(description), trail.Artists);
        var errors = MapRules.Validate(draft.Name, draft.Description, draft.Artists);
        if (errors.Count > 0) return new MapChange.Invalid(errors);
        var id = await store.KeepTrailAsync(me.Id, trailId, draft, ids.NewId(), time.GetUtcNow(), cancellationToken).ConfigureAwait(false);
        return id is { } mapId ? new MapChange.Done(mapId) : new MapChange.NotFound();
    }

    public async Task<MapChange> CreateMapAsync(string? name, string? description, IReadOnlyList<Guid> artists, CancellationToken cancellationToken)
    {
        var me = await accounts.RequireAccountAsync(cancellationToken).ConfigureAwait(false);
        var draft = new MapDraft(name?.Trim() ?? "", MapRules.CleanDescription(description), artists);
        var errors = await ValidateAsync(draft, cancellationToken).ConfigureAwait(false);
        if (errors.Count > 0) return new MapChange.Invalid(errors);
        var id = ids.NewId();
        await store.CreateMapAsync(me.Id, id, draft, time.GetUtcNow(), cancellationToken).ConfigureAwait(false);
        return new MapChange.Done(id);
    }

    public async Task<IReadOnlyList<MapListItem>> ListMapsAsync(CancellationToken cancellationToken)
    {
        var me = await accounts.RequireAccountAsync(cancellationToken).ConfigureAwait(false);
        return await store.ListMapsAsync(me.Id, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The caller's map, or null when it does not exist or is someone else's (the two are indistinguishable on purpose).</summary>
    public async Task<MapView?> GetMapAsync(Guid id, CancellationToken cancellationToken)
    {
        var me = await accounts.RequireAccountAsync(cancellationToken).ConfigureAwait(false);
        var map = await store.GetMapAsync(me.Id, id, cancellationToken).ConfigureAwait(false);
        if (map is null || !OwnerAccess.Allows(true, me.Id, map.Owner)) return null;
        var view = await ViewAsync(map, cancellationToken).ConfigureAwait(false);
        return view with
        {
            Notes = await notes.GetArtistNotesAsync(me.Id, map.Artists, cancellationToken).ConfigureAwait(false),
            PersonalLinks = await marks.GetLinksAmongAsync(me.Id, map.Artists, cancellationToken).ConfigureAwait(false),
            Marks = await marks.GetMarksAmongAsync(me.Id, map.Artists, cancellationToken).ConfigureAwait(false),
        };
    }

    public async Task<MapChange> UpdateMapAsync(
        Guid id, int expectedVersion, string? name, string? description, IReadOnlyList<Guid> artists, CancellationToken cancellationToken)
    {
        var me = await accounts.RequireAccountAsync(cancellationToken).ConfigureAwait(false);
        var draft = new MapDraft(name?.Trim() ?? "", MapRules.CleanDescription(description), artists);
        var errors = await ValidateAsync(draft, cancellationToken).ConfigureAwait(false);
        if (errors.Count > 0) return new MapChange.Invalid(errors);
        return await store.UpdateMapAsync(me.Id, id, expectedVersion, draft, time.GetUtcNow(), cancellationToken).ConfigureAwait(false) switch
        {
            MapUpdateOutcome.Updated => new MapChange.Done(id),
            MapUpdateOutcome.Conflict => new MapChange.Conflict(),
            _ => new MapChange.NotFound(),
        };
    }

    public async Task<bool> DeleteMapAsync(Guid id, CancellationToken cancellationToken)
    {
        var me = await accounts.RequireAccountAsync(cancellationToken).ConfigureAwait(false);
        return await store.DeleteMapAsync(me.Id, id, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>D-41: the map's share token, created when the map is not shared yet (sharing twice keeps the same link). Null: not the caller's map.</summary>
    public async Task<string?> ShareAsync(Guid id, CancellationToken cancellationToken)
    {
        var me = await accounts.RequireAccountAsync(cancellationToken).ConfigureAwait(false);
        var map = await store.GetMapAsync(me.Id, id, cancellationToken).ConfigureAwait(false);
        if (map is null || !OwnerAccess.Allows(true, me.Id, map.Owner)) return null;
        if (map.ShareToken is { } existing) return existing;
        var token = ShareToken.From(secrets.NewBytes(ShareToken.Bytes));
        return await store.SetShareTokenAsync(me.Id, id, token, time.GetUtcNow(), cancellationToken).ConfigureAwait(false) ? token : null;
    }

    /// <summary>D-41: revoking takes effect at once; sharing again afterwards gives a new link.</summary>
    public async Task<bool> RevokeShareAsync(Guid id, CancellationToken cancellationToken)
    {
        var me = await accounts.RequireAccountAsync(cancellationToken).ConfigureAwait(false);
        return await store.SetShareTokenAsync(me.Id, id, null, time.GetUtcNow(), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>D-41: a shared map for anyone with the link (no account). A malformed token never reaches the store.</summary>
    /// <summary>
    /// FR-096: one of the caller's maps as an Obsidian vault ZIP (rule obsidian-export-v2), or null when the map is not theirs. Without
    /// <see cref="VaultOptions.IncludeExportedAt"/> the same map and data give the same bytes. Each note's text and version come from one
    /// read, so the <c>note_version</c> a re-import compares against always belongs to the text in the file (FR-097).
    /// </summary>
    public async Task<VaultExport?> ExportObsidianAsync(Guid id, VaultOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);
        var view = await GetMapAsync(id, cancellationToken).ConfigureAwait(false);
        if (view is null) return null;
        var noted = await notes.GetArtistNoteRecordsAsync(view.Map.Owner, view.Map.Artists, cancellationToken).ConfigureAwait(false);
        var input = new VaultInput(
            view.Map.Name,
            view.Map.Description,
            [.. view.Artists.Select(a => new VaultArtist(a.Id.Value, a.Name, a.Kind, a.LifeSpan, a.PrimaryGenreFamily, noted.GetValueOrDefault(a.Id.Value)?.Body,
                view.Marks.TryGetValue(a.Id.Value, out var m) && m.Favourite, view.Marks.TryGetValue(a.Id.Value, out var t) ? t.Tags : [],
                noted.GetValueOrDefault(a.Id.Value)?.Version, noted.GetValueOrDefault(a.Id.Value)?.Id))],
            [.. view.Relations.Select(r => new VaultRelation(r.Id.Value, r.Type, r.Role, r.From.Id, r.To.Id, r.Period, r.Source, r.License))],
            [.. view.PersonalLinks.Select(l => new VaultLink(l.Low, l.High, l.Label))],
            options.SiteUrl,
            options.Locale,
            view.DataVersion.Value,
            options.IncludeExportedAt ? time.GetUtcNow() : null,
            options.CommercialMode);
        var folder = $"sonstellation-{ObsidianVault.Slug(view.Map.Name)}";
        return new VaultExport($"{folder}.zip", VaultArchive.Zip(folder, ObsidianVault.Build(input)));
    }

    public async Task<MapView?> GetSharedMapAsync(string? token, CancellationToken cancellationToken)
    {
        if (!ShareToken.IsWellFormed(token)) return null;
        var map = await store.GetSharedMapAsync(token!, cancellationToken).ConfigureAwait(false);
        if (map is null || !string.Equals(map.ShareToken, token, StringComparison.Ordinal)) return null;
        var view = await ViewAsync(map, cancellationToken).ConfigureAwait(false);
        return view with
        {
            Notes = await notes.GetSharedArtistNotesAsync(token!, cancellationToken).ConfigureAwait(false),
            PersonalLinks = await marks.GetSharedLinksAsync(token!, cancellationToken).ConfigureAwait(false),
        };
    }

    private async Task<IReadOnlyList<(string Field, string Message)>> ValidateAsync(MapDraft draft, CancellationToken cancellationToken)
    {
        var errors = MapRules.Validate(draft.Name, draft.Description, draft.Artists);
        if (errors.Count > 0 || draft.Artists.Count == 0) return errors;
        var known = await graph.GetArtistsAsync(draft.Artists, cancellationToken).ConfigureAwait(false);
        return known.Count == draft.Artists.Count ? errors : [("artists", "Unknown artist.")];
    }

    private async Task<MapView> ViewAsync(MapRecord map, CancellationToken cancellationToken)
    {
        var artists = await ArtistsAsync(map.Artists, cancellationToken).ConfigureAwait(false);
        var on = map.Artists.Where(artists.ContainsKey).ToHashSet();
        var relations = new List<Relation>();
        var complete = true;
        if (on.Count > 1)
        {
            var adjacency = await graph.ExpandBoundedAsync(on, AllRelations, MaxAdjacencyRows + 1, cancellationToken).ConfigureAwait(false);
            complete = adjacency.Count <= MaxAdjacencyRows;
            var inside = adjacency.Where(a => on.Contains(a.Other)).Select(a => a.Relation).Distinct().Order().ToList();
            if (inside.Count > MaxRelations) complete = false;
            relations.AddRange((await graph.GetRelationsAsync(inside.Take(MaxRelations).ToList(), cancellationToken).ConfigureAwait(false))
                .OrderBy(r => r.Id.Value));
        }

        var version = await catalog.GetDataVersionAsync(cancellationToken).ConfigureAwait(false);
        return new MapView(map, Ordered(map.Artists, artists), relations, complete, version, new Dictionary<Guid, string>(), [], new Dictionary<Guid, ArtistMarks>());
    }

    private async Task<IReadOnlyDictionary<Guid, Artist>> ArtistsAsync(IEnumerable<Guid> ids, CancellationToken cancellationToken)
    {
        var distinct = ids.Distinct().ToList();
        if (distinct.Count == 0) return new Dictionary<Guid, Artist>();
        return (await graph.GetArtistsAsync(distinct, cancellationToken).ConfigureAwait(false)).ToDictionary(a => a.Id.Value);
    }

    /// <summary>The artists in the map's order; artists no longer in the catalog are left out of the view (the map keeps their ids).</summary>
    private static IReadOnlyList<Artist> Ordered(IEnumerable<Guid> order, IReadOnlyDictionary<Guid, Artist> artists) =>
        [.. order.Where(artists.ContainsKey).Select(id => artists[id])];
}
