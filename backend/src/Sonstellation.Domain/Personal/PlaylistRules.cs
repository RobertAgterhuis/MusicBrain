using System.Text.RegularExpressions;
using Sonstellation.Domain.Catalog;

namespace Sonstellation.Domain.Personal;

/// <summary>D-05 order of the streaming services a playlist links to (RK-18: links per service, never one combined queue or player).</summary>
public enum PlaylistProvider
{
    YouTube,
    Spotify,
    Deezer,
}

/// <summary>An artist of a map, in map order, with its sourced links.</summary>
public sealed record PlaylistArtist(Guid Artist, string Name, IReadOnlyList<ExternalLink> Links);

/// <summary>One artist's page on a service, rebuilt from the parsed id (never the sourced URL itself).</summary>
public sealed record PlaylistEntry(Guid Artist, string Name, Uri Page);

/// <summary>One service's list: the artists it has, in map order, and the artists it lacks.</summary>
public sealed record ProviderPlaylist(PlaylistProvider Provider, IReadOnlyList<PlaylistEntry> Entries, IReadOnlyList<Guid> Missing);

/// <summary>
/// Rule <c>playlist-v1</c> (FR-095, D-43): a map's artists become one list per service in D-05 order (YouTube → Spotify → Deezer). An artist
/// is on a service's list when one of its sourced links has that service's exact artist-page shape; with several, the ordinally first URL
/// wins, as for the embeds (FR-041). The page URL is rebuilt from the parsed id on the service's canonical host.
/// </summary>
public static partial class PlaylistRules
{
    public const string RuleVersion = "playlist-v1";

    public static IReadOnlyList<ProviderPlaylist> Build(IReadOnlyList<PlaylistArtist> artists)
    {
        ArgumentNullException.ThrowIfNull(artists);
        return [.. Enum.GetValues<PlaylistProvider>().Select(provider =>
        {
            var entries = new List<PlaylistEntry>();
            var missing = new List<Guid>();
            foreach (var artist in artists)
            {
                var page = artist.Links
                    .Where(l => l.Kind == KindOf(provider))
                    .OrderBy(l => l.Url.OriginalString, StringComparer.Ordinal)
                    .Select(l => PageOf(provider, l.Url))
                    .FirstOrDefault(p => p is not null);
                if (page is null) missing.Add(artist.Artist);
                else entries.Add(new PlaylistEntry(artist.Artist, artist.Name, page));
            }

            return new ProviderPlaylist(provider, entries, missing);
        })];
    }

    /// <summary>The service's canonical artist page for a sourced URL of the exact artist shape, or null.</summary>
    public static Uri? PageOf(PlaylistProvider provider, Uri url)
    {
        ArgumentNullException.ThrowIfNull(url);
        if (!url.IsAbsoluteUri || (url.Scheme != Uri.UriSchemeHttps && url.Scheme != Uri.UriSchemeHttp)) return null;
        var (host, path) = (url.Host, url.AbsolutePath);
        var m = provider switch
        {
            PlaylistProvider.YouTube when YouTubeHost().IsMatch(host) => YouTubeChannel().Match(path),
            PlaylistProvider.Spotify when host == "open.spotify.com" => SpotifyArtist().Match(path),
            PlaylistProvider.Deezer when DeezerHost().IsMatch(host) => DeezerArtist().Match(path),
            _ => Match.Empty,
        };
        if (!m.Success) return null;
        var id = m.Groups[1].Value;
        return new Uri(provider switch
        {
            PlaylistProvider.YouTube => $"https://www.youtube.com/channel/UC{id}",
            PlaylistProvider.Spotify => $"https://open.spotify.com/artist/{id}",
            _ => $"https://www.deezer.com/artist/{id}",
        });
    }

    public static string WireName(PlaylistProvider provider) => provider switch
    {
        PlaylistProvider.YouTube => "youtube",
        PlaylistProvider.Spotify => "spotify",
        _ => "deezer",
    };

    private static LinkKind KindOf(PlaylistProvider provider) => provider switch
    {
        PlaylistProvider.YouTube => LinkKind.YouTube,
        PlaylistProvider.Spotify => LinkKind.Spotify,
        _ => LinkKind.Deezer,
    };

    [GeneratedRegex(@"^(www\.|m\.|music\.)?youtube\.com\z")]
    private static partial Regex YouTubeHost();

    [GeneratedRegex(@"^/channel/UC([A-Za-z0-9_-]{22})/?\z")]
    private static partial Regex YouTubeChannel();

    [GeneratedRegex(@"^/(?:intl-[a-z]{2}(?:-[a-z]{2})?/)?artist/([A-Za-z0-9]{22})/?\z")]
    private static partial Regex SpotifyArtist();

    [GeneratedRegex(@"^(www\.)?deezer\.com\z")]
    private static partial Regex DeezerHost();

    [GeneratedRegex(@"^/(?:[a-z]{2}/)?artist/(\d{1,12})/?\z")]
    private static partial Regex DeezerArtist();
}
