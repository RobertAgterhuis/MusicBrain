// FR-095 / D-43: a map's playlist as links per service (rule playlist-v1 on the API). Defence in depth: the web tier shows a link only
// when it is https on that service's canonical host, so nothing else from the data becomes a link (NFR-05).

export const PLAYLIST_PROVIDERS = ["youtube", "spotify", "deezer"] as const;
export type PlaylistProvider = (typeof PLAYLIST_PROVIDERS)[number];

const HOSTS: Record<PlaylistProvider, string> = {
  youtube: "www.youtube.com",
  spotify: "open.spotify.com",
  deezer: "www.deezer.com",
};

export const PROVIDER_NAMES: Record<PlaylistProvider, string> = { youtube: "YouTube", spotify: "Spotify", deezer: "Deezer" };

export function isPlaylistProvider(value: string): value is PlaylistProvider {
  return (PLAYLIST_PROVIDERS as readonly string[]).includes(value);
}

/** The URL when it is https on the provider's canonical host, without credentials or a port; otherwise null. */
export function safePlaylistUrl(provider: PlaylistProvider, url: string): string | null {
  try {
    const u = new URL(url);
    return u.protocol === "https:" && u.hostname === HOSTS[provider] && !u.username && !u.password && !u.port ? u.href : null;
  } catch {
    return null;
  }
}
