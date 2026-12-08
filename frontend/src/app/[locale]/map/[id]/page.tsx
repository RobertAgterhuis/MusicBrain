// FR-091 / D-41: one of the visitor's maps — the sky (map-layout-v1), the artists and the relations among them, and the owner's controls.
// Someone else's map, or a map that does not exist, is the same 404 (owner-access-v1). Not indexed, never cached.
import type { Metadata } from "next";
import { hasLocale } from "next-intl";
import { getTranslations, setRequestLocale } from "next-intl/server";
import { notFound } from "next/navigation";
import { MapContents } from "@/components/maps/MapContents";
import { DeleteMap, RemoveArtist, RenameForm, ShareControls } from "@/components/maps/MapForms";
import { MapSky } from "@/components/maps/MapSky";
import { MapPlaylist, type PlaylistData } from "@/components/maps/MapPlaylist";
import { VaultExport } from "@/components/maps/VaultExport";
import { VaultImport } from "@/components/maps/VaultImport";
import { SiteHeader } from "@/components/SiteHeader";
import { Link } from "@/i18n/navigation";
import { routing } from "@/i18n/routing";
import { authEnv } from "@/lib/auth/session";
import { MAP_ID, meApi, pageToken, type MapDetail } from "@/lib/me-server";
import { markFilter, type MarkFilter } from "@/lib/marks";
import { exportOutcome } from "@/lib/vault";
import { toMapSkyGraph } from "@/sky/map-layout";

type Params = Promise<{ locale: string; id: string }>;
type Search = Promise<{ only?: string | string[]; tag?: string | string[]; export?: string | string[] }>;

const one = (v: string | string[] | undefined) => (Array.isArray(v) ? v[0] : v);

export const dynamic = "force-dynamic";

async function resolve(params: Params) {
  const { locale, id } = await params;
  if (!hasLocale(routing.locales, locale) || !MAP_ID.test(id)) notFound();
  return { locale, id: id.toLowerCase() };
}

type MapSummary = { id: string; name: string; nodeCount: number | string; visibility: string };
type KeptTrail = {
  id: string;
  startedAt: string;
  stepCount: number | string;
  keptMapId?: string | null;
  artists: { mbid: string; name: string }[];
};

async function load(
  id: string,
): Promise<
  | { state: "signedOut" }
  | { state: "ready"; map: MapDetail; playlist: PlaylistData | null; maps: MapSummary[]; trail: KeptTrail | null }
  | null
> {
  const token = await pageToken();
  if (!token) return { state: "signedOut" };
  const api = await meApi(token);
  const path = { params: { path: { mapId: id } } };
  // FR-095: the playlist is read alongside the map; when it fails the rest of the page still works.
  // Design 08: the visitor's other maps (left column) and the trail kept as this map (bottom strip) are extras: when they fail, the
  // page still works without them.
  const [{ data, response }, playlist, maps, trails] = await Promise.all([
    api.GET("/api/v1/me/maps/{mapId}", path),
    api.GET("/api/v1/me/maps/{mapId}/playlist", path).then(
      (r) => r.data ?? null,
      () => null,
    ),
    api.GET("/api/v1/me/maps").then(
      (r) => (r.data ? [...r.data] : []),
      () => [],
    ),
    api.GET("/api/v1/me/trails").then(
      (r) => (r.data ? [...r.data] : []),
      () => [],
    ),
  ]);
  if (response.status === 401) return { state: "signedOut" };
  if (!data) return null;
  const trail = (trails as KeptTrail[]).find((tr) => tr.keptMapId?.toLowerCase() === id) ?? null;
  return { state: "ready", map: data, playlist, maps: maps as MapSummary[], trail };
}

export async function generateMetadata({ params }: { params: Params }): Promise<Metadata> {
  const { locale } = await resolve(params);
  const t = await getTranslations({ locale, namespace: "maps" });
  return { title: t("mapMetaTitle"), robots: { index: false, follow: false } };
}

export default async function MapPage({ params, searchParams }: { params: Params; searchParams: Search }) {
  const { locale, id } = await resolve(params);
  const search = await searchParams;
  const filter = markFilter(one(search.only), one(search.tag));
  setRequestLocale(locale);
  const t = await getTranslations("maps");
  const view = await load(id);
  if (!view) notFound();
  const publicUrl = authEnv()?.publicUrl;

  if (view.state === "signedOut") {
    return (
      <div className="min-h-screen bg-sky-950">
        <SiteHeader href={`/map/${id}`} locale={locale} />
        <main id="main" className="mx-auto max-w-[1100px] px-4 pb-16 pt-6 md:px-6 lg:px-8">
          <h1 className="font-display text-h1 text-text-primary">{t("title")}</h1>
          <p className="mt-6 text-body text-text-secondary" data-testid="maps-signed-out">
            {t("signInFirst")}{" "}
            <a className="underline" href={`/api/auth/login?returnTo=${encodeURIComponent(`/${locale}/map/${id}`)}`}>
              {t("signIn")}
            </a>
          </p>
        </main>
      </div>
    );
  }

  const map = view.map;
  const graph = toMapSkyGraph(map.artists, map.relations, map.personalLinks);
  const filterHref = (f: MarkFilter) =>
    !f ? `/map/${id}` : "only" in f ? `/map/${id}?only=favourites` : `/map/${id}?tag=${encodeURIComponent(f.tag)}`;
  const version = Number(map.version);
  const shareUrl = map.shareToken && publicUrl ? new URL(`/${locale}/shared/${map.shareToken}`, publicUrl).toString() : null;
  const day = new Intl.DateTimeFormat(locale, { day: "numeric", month: "short", year: "numeric" });
  const shared = map.visibility === "shared_link";

  // Design 08 (D-47): header carries where you are, who can see the map and the export.
  const headerTools = (
    <div className="flex min-w-0 flex-1 items-center justify-between gap-4">
      <nav aria-label={t("breadcrumbLabel")} className="min-w-0 max-md:hidden">
        <ol className="flex items-center gap-2 text-small text-text-secondary">
          <li>
            <Link href="/me/maps" className="hover:text-text-primary">
              {t("title")}
            </Link>
          </li>
          <li aria-hidden="true" className="text-text-muted">
            ›
          </li>
          <li className="truncate text-text-primary" aria-current="page">
            {map.name}
          </li>
        </ol>
      </nav>
      <div className="flex items-center gap-3">
        <span className="text-caption text-text-muted max-lg:hidden" data-testid="map-visibility">
          {shared ? t("sharedByLink") : t("privateOnlyYou")}
        </span>
        <form method="post" action={`/api/me/maps/${id}/export/obsidian`} data-testid="vault-export-header">
          <input type="hidden" name="locale" value={locale} />
          <button
            type="submit"
            className="inline-flex items-center gap-2 rounded-pill bg-accent-starlight px-4 py-2 text-small font-semibold text-sky-950 hover:brightness-110"
          >
            {t("exportToObsidian")}
          </button>
        </form>
      </div>
    </div>
  );

  return (
    <div className="min-h-screen bg-sky-950">
      <SiteHeader href={`/map/${id}`} locale={locale}>
        {headerTools}
      </SiteHeader>
      <main id="main">
        <section aria-labelledby="map-name" className="relative lg:h-[calc(100vh-64px)] lg:min-h-[680px] lg:overflow-hidden">
          <div className="relative h-[min(60vh,620px)] min-h-[420px] overflow-hidden lg:absolute lg:inset-0 lg:h-auto lg:min-h-0">
            {graph.nodes.length > 0 ? (
              <MapSky
                graph={graph}
                label={t("skyLabel", { name: map.name })}
                panelInset={MAP_PANEL_INSET_PX}
                leftInset={MAP_SIDEBAR_INSET_PX}
              />
            ) : null}
          </div>

          <div className="pointer-events-none absolute left-6 top-6 max-w-[560px] lg:left-[296px] lg:right-[492px] lg:max-w-none">
            <p className="eyebrow text-text-secondary tabular">
              {t("startedOn", { date: day.format(new Date(map.createdAt)) })}
              <span className="lg:hidden">{shared ? ` · ${t("shared")}` : ` · ${t("private")}`}</span>
            </p>
            <h1
              id="map-name"
              className="mt-2 font-display text-[clamp(36px,4.4vw,60px)] leading-[1.05] text-text-primary"
              data-testid="map-name"
            >
              {map.name}
            </h1>
            {map.description ? <p className="mt-2 text-body text-text-secondary">{map.description}</p> : null}
          </div>

          <aside
            aria-label={t("yourMaps")}
            className="relative z-10 mx-4 mt-6 rounded-panel glass-strong p-5 md:mx-6 lg:absolute lg:left-6 lg:top-6 lg:m-0 lg:w-[248px]"
            data-testid="map-sidebar"
          >
            <h2 className="eyebrow text-text-muted">{t("yourMaps")}</h2>
            <ul className="mt-3 flex max-h-[220px] flex-col gap-1 overflow-y-auto">
              {view.maps.slice(0, 20).map((m) => {
                const here = m.id.toLowerCase() === id;
                return (
                  <li key={m.id}>
                    <Link
                      href={`/map/${m.id.toLowerCase()}`}
                      aria-current={here ? "page" : undefined}
                      className={`flex items-center justify-between gap-2 rounded-card px-3 py-1.5 text-small ${
                        here
                          ? "border border-accent-starlight/50 bg-accent-starlight/10 text-text-primary"
                          : "text-text-secondary hover:text-text-primary"
                      }`}
                    >
                      <span className="truncate">{m.name}</span>
                      <span className="text-caption text-text-muted tabular">{Number(m.nodeCount)}</span>
                    </Link>
                  </li>
                );
              })}
            </ul>
            <h2 className="eyebrow mt-5 border-t border-glass-border pt-4 text-text-muted">{t("onThisMap")}</h2>
            <dl className="mt-3 flex flex-col gap-2 text-small text-text-secondary" data-testid="map-legend">
              <div className="flex items-center gap-3">
                <span aria-hidden="true" className="h-px w-6 bg-accent-starlight" />
                <dt className="flex-1">{t("legendSourced")}</dt>
                <dd className="text-caption text-text-muted tabular">{map.relations.length}</dd>
              </div>
              <div className="flex items-center gap-3">
                <span aria-hidden="true" className="w-6 border-t border-dotted border-personal-aurora" />
                <dt className="flex-1">{t("legendLink")}</dt>
                <dd className="text-caption text-text-muted tabular">{map.personalLinks.length}</dd>
              </div>
              <div className="flex items-center gap-3">
                <span aria-hidden="true" className="w-6 text-center text-personal-aurora">
                  ✎
                </span>
                <dt className="flex-1">{t("legendNote")}</dt>
                <dd className="text-caption text-text-muted tabular">{map.notes.length}</dd>
              </div>
            </dl>
          </aside>

          <aside
            aria-label={t("panelLabel")}
            className="relative z-10 mx-4 mt-6 flex flex-col overflow-hidden rounded-panel glass-strong md:mx-6 lg:absolute lg:right-6 lg:top-6 lg:m-0 lg:w-[444px] lg:bottom-[var(--map-strip)]"
            style={{ ["--map-strip" as string]: view.trail ? "132px" : "24px" }}
            data-testid="map-panel"
          >
            <div className="panel-body flex min-h-0 flex-1 flex-col overflow-y-auto px-6 py-5">
              <MapContents
                artists={map.artists}
                relations={map.relations}
                complete={map.relationsComplete}
                notes={map.notes}
                personalLinks={map.personalLinks}
                marks={{ favourites: map.favourites, tags: map.tags }}
                filter={filter}
                filterHref={filterHref}
                stacked
                artistAction={(a) => (
                  <RemoveArtist mapId={id} locale={locale} version={version} artist={a.mbid.toLowerCase()} artistName={a.name} />
                )}
              />
            </div>
          </aside>

          {view.trail ? (
            <section
              aria-labelledby="map-trail"
              className="relative z-10 mx-4 mt-6 rounded-panel glass-strong px-5 py-4 md:mx-6 lg:absolute lg:bottom-6 lg:left-6 lg:right-6 lg:m-0"
              data-testid="map-trail"
            >
              <h2 id="map-trail" className="eyebrow text-text-muted">
                {t("trailStrip")}{" "}
                <span className="ml-2 normal-case tracking-normal text-text-muted tabular">
                  {t("trailMeta", { steps: Number(view.trail.stepCount), started: day.format(new Date(view.trail.startedAt)) })}
                </span>
              </h2>
              <ol className="mt-3 flex items-center gap-2 overflow-x-auto whitespace-nowrap text-small">
                {view.trail.artists.slice(0, 30).map((a, i) => (
                  <li key={`${a.mbid}-${i}`} className="flex items-center gap-2">
                    {i > 0 ? (
                      <span aria-hidden="true" className="text-text-muted">
                        —
                      </span>
                    ) : null}
                    <span aria-hidden="true" className="h-1.5 w-1.5 rounded-full bg-accent-starlight" />
                    <Link href={`/artist/${a.mbid.toLowerCase()}`} className="text-text-primary hover:underline">
                      {a.name}
                    </Link>
                  </li>
                ))}
              </ol>
            </section>
          ) : null}
        </section>

        <div className="mx-auto max-w-[1400px] px-4 pb-16 pt-10 md:px-6 lg:px-8">
          <h2 className="eyebrow text-text-muted">{t("toolsTitle")}</h2>
          <div className="mt-4 grid gap-8 md:grid-cols-2">
            <section aria-labelledby="map-edit" className="rounded-card glass p-4">
              <h2 id="map-edit" className="font-display text-h3 text-text-primary">
                {t("editTitle")}
              </h2>
              <div className="mt-3">
                <RenameForm mapId={id} locale={locale} version={version} name={map.name} description={map.description ?? null} />
              </div>
              <div className="mt-6">
                <DeleteMap mapId={id} locale={locale} />
              </div>
            </section>
            <section aria-labelledby="map-share" className="rounded-card glass p-4">
              <h2 id="map-share" className="font-display text-h3 text-text-primary">
                {t("shareTitle")}
              </h2>
              <div className="mt-3">
                <ShareControls mapId={id} locale={locale} shareUrl={shareUrl} />
              </div>
            </section>
            <section aria-labelledby="map-vault" className="rounded-card glass p-4">
              <h2 id="map-vault" className="font-display text-h3 text-text-primary">
                {t("vaultTitle")}
              </h2>
              <div className="mt-3">
                <VaultExport mapId={id} locale={locale} outcome={exportOutcome(one(search.export))} />
              </div>
            </section>
            <section aria-labelledby="map-vault-import" className="rounded-card glass p-4">
              <h2 id="map-vault-import" className="font-display text-h3 text-text-primary">
                {t("vaultImportTitle")}
              </h2>
              <div className="mt-3">
                <VaultImport locale={locale} />
              </div>
            </section>
            <section aria-labelledby="map-playlist-title" className="rounded-card glass p-4 md:col-span-2">
              <h2 id="map-playlist-title" className="font-display text-h3 text-text-primary">
                {t("playlistTitle")}
              </h2>
              <div className="mt-3">
                <MapPlaylist playlist={view.playlist} />
              </div>
            </section>
          </div>
        </div>
      </main>
    </div>
  );
}

/** Design 08: the right-hand panel (444 px) and its 24 px margins; the sky centres the map in what stays visible. */
const MAP_PANEL_INSET_PX = 444 + 24 + 24;
const MAP_SIDEBAR_INSET_PX = 248 + 24 + 24;
