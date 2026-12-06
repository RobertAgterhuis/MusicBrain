using Sonstellation.Application.Ports;
using Sonstellation.Domain.Personal;

namespace Sonstellation.Application.Personal;

/// <summary>FR-095: a map's playlist — one list of artist pages per streaming service (rule playlist-v1).</summary>
public sealed record MapPlaylist(Guid MapId, string MapName, IReadOnlyList<ProviderPlaylist> Providers);

/// <summary>
/// FR-095 / D-43: the playlist builder. The map is read through <see cref="PersonalMapService.GetMapAsync"/>, so owner-access-v1 applies;
/// a map that is not the caller's is null. No export to a service (D-43): the lists only link to each service's own artist pages.
/// </summary>
public sealed class PlaylistService(PersonalMapService maps, IArtistLinks links)
{
    public async Task<MapPlaylist?> ForMapAsync(Guid mapId, CancellationToken cancellationToken)
    {
        var view = await maps.GetMapAsync(mapId, cancellationToken).ConfigureAwait(false);
        if (view is null) return null;
        var ids = view.Artists.Select(a => a.Id.Value).ToList();
        var found = await links.GetLinksAsync(ids, cancellationToken).ConfigureAwait(false);
        var artists = view.Artists.Select(a => new PlaylistArtist(a.Id.Value, a.Name, found.GetValueOrDefault(a.Id.Value) ?? [])).ToList();
        return new MapPlaylist(view.Map.Id, view.Map.Name, PlaylistRules.Build(artists));
    }
}
