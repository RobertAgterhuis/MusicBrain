// FR-095 / D-43: the playlist builder. Per service (D-05 order) the map's artists in map order as links to that service's own artist
// page — opened in a new tab, never an embedded player here and never one queue across services (RK-18). Server-rendered, no JavaScript.
import { getTranslations } from "next-intl/server";
import { isPlaylistProvider, PROVIDER_NAMES, safePlaylistUrl } from "@/lib/playlist";
import { ExternalAnchor } from "@/components/ExternalLink";

export interface PlaylistData {
  providers: { provider: string; entries: { artist: string; name: string; url: string }[]; missing: string[] }[];
}

export async function MapPlaylist({ playlist }: { playlist: PlaylistData | null }) {
  const t = await getTranslations("maps.playlist");
  if (!playlist) return <p className="text-small text-text-secondary">{t("unavailable")}</p>;
  return (
    <div className="space-y-5" data-testid="map-playlist">
      <p className="text-small text-text-secondary">{t("intro")}</p>
      {playlist.providers
        .filter((p) => isPlaylistProvider(p.provider))
        .map((p) => {
          const provider = p.provider as keyof typeof PROVIDER_NAMES;
          const name = PROVIDER_NAMES[provider];
          const entries = p.entries
            .map((e) => ({ ...e, href: safePlaylistUrl(provider, e.url) }))
            .filter((e): e is typeof e & { href: string } => e.href !== null);
          return (
            <div key={provider} data-testid={`playlist-${provider}`} data-count={entries.length}>
              <h3 id={`playlist-${provider}-title`} className="text-body font-medium text-text-primary">
                {t("onProvider", { provider: name, count: entries.length })}
              </h3>
              {entries.length > 0 ? (
                <ol aria-labelledby={`playlist-${provider}-title`} className="mt-2 list-decimal space-y-1 pl-6 text-small">
                  {entries.map((e) => (
                    <li key={e.artist}>
                      {/* The visible text already says it opens a new tab, so no hidden suffix (4.0m). */}
                      <ExternalAnchor href={e.href} className="underline text-text-secondary hover:text-text-primary">
                        {t("open", { artist: e.name, provider: name })}
                      </ExternalAnchor>
                    </li>
                  ))}
                </ol>
              ) : null}
              {p.missing.length > 0 ? (
                <p className="mt-1 text-small text-text-muted" data-testid={`playlist-${provider}-missing`}>
                  {t("missing", { count: p.missing.length, provider: name })}
                </p>
              ) : null}
            </div>
          );
        })}
    </div>
  );
}
