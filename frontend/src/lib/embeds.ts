// FR-041 / D-05: official embeds only, chosen deterministically from the artist's sourced links in the order YouTube → Spotify → Deezer.
// Only URLs that match a provider's exact artist/channel shape become an embed; the embed URL is rebuilt from the parsed id (never the
// sourced URL itself), so nothing from the data reaches an iframe src except a validated id. The hosts match the CSP frame-src.

export type EmbedProvider = "youtube" | "spotify" | "deezer";

export interface Embed {
  provider: EmbedProvider;
  /** The iframe src, built from the parsed id. */
  src: string;
  /** The sourced page the embed was derived from (shown as "open on …"). */
  pageUrl: string;
}

export const EMBED_ORDER: readonly EmbedProvider[] = ["youtube", "spotify", "deezer"];

type Link = { kind: string; url: string };

function parse(url: string): URL | null {
  try {
    const u = new URL(url);
    return u.protocol === "https:" || u.protocol === "http:" ? u : null;
  } catch {
    return null;
  }
}

/** youtube.com / music.youtube.com channel UC… → the channel's uploads playlist (UU…) on the privacy-enhanced host. */
export function youtubeEmbed(url: string): string | null {
  const u = parse(url);
  if (!u || !/^(www\.|m\.|music\.)?youtube\.com$/.test(u.hostname)) return null;
  const m = /^\/channel\/UC([A-Za-z0-9_-]{22})\/?$/.exec(u.pathname);
  return m ? `https://www.youtube-nocookie.com/embed/videoseries?list=UU${m[1]}` : null;
}

export function spotifyEmbed(url: string): string | null {
  const u = parse(url);
  if (!u || u.hostname !== "open.spotify.com") return null;
  const m = /^\/(?:intl-[a-z]{2}(?:-[a-z]{2})?\/)?artist\/([A-Za-z0-9]{22})\/?$/.exec(u.pathname);
  return m ? `https://open.spotify.com/embed/artist/${m[1]}` : null;
}

export function deezerEmbed(url: string): string | null {
  const u = parse(url);
  if (!u || !/^(www\.)?deezer\.com$/.test(u.hostname)) return null;
  const m = /^\/(?:[a-z]{2}\/)?artist\/(\d{1,12})\/?$/.exec(u.pathname);
  return m ? `https://widget.deezer.com/widget/dark/artist/${m[1]}/top_tracks` : null;
}

const BUILDERS: Record<EmbedProvider, { kind: string; build: (url: string) => string | null }> = {
  youtube: { kind: "youtube", build: youtubeEmbed },
  spotify: { kind: "spotify", build: spotifyEmbed },
  deezer: { kind: "deezer", build: deezerEmbed },
};

/**
 * One embed per provider, in D-05 order. When an artist has several links of one kind (MusicBrainz often lists two Spotify ids), the
 * lexicographically first valid URL wins, so the choice depends only on the data, not on response order.
 */
export function embedsFor(links: readonly Link[]): Embed[] {
  const out: Embed[] = [];
  for (const provider of EMBED_ORDER) {
    const { kind, build } = BUILDERS[provider];
    const candidates = links
      .filter((l) => l.kind.toLowerCase() === kind) // the API sends lower-case kinds
      .map((l) => ({ pageUrl: l.url, src: build(l.url) }))
      .filter((c): c is Embed & { src: string } => c.src !== null)
      .sort((a, b) => (a.pageUrl < b.pageUrl ? -1 : a.pageUrl > b.pageUrl ? 1 : 0));
    const first = candidates[0];
    if (first) out.push({ provider, src: first.src, pageUrl: first.pageUrl });
  }
  return out;
}
