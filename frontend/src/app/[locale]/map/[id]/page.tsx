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

async function load(
  id: string,
): Promise<{ state: "signedOut" } | { state: "ready"; map: MapDetail; playlist: PlaylistData | null } | null> {
  const token = await pageToken();
  if (!token) return { state: "signedOut" };
  const api = await meApi(token);
  const path = { params: { path: { mapId: id } } };
  // FR-095: the playlist is read alongside the map; when it fails the rest of the page still works.
  const [{ data, response }, playlist] = await Promise.all([
    api.GET("/api/v1/me/maps/{mapId}", path),
    api.GET("/api/v1/me/maps/{mapId}/playlist", path).then(
      (r) => r.data ?? null,
      () => null,
    ),
  ]);
  if (response.status === 401) return { state: "signedOut" };
  return data ? { state: "ready", map: data, playlist } : null;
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

  return (
    <div className="min-h-screen bg-sky-950">
      <SiteHeader href={`/map/${id}`} locale={locale} />
      <main id="main">
        <section aria-labelledby="map-name" className="relative h-[min(60vh,620px)] min-h-[420px] overflow-hidden">
          {graph.nodes.length > 0 ? <MapSky graph={graph} label={t("skyLabel", { name: map.name })} /> : null}
          <div className="pointer-events-none absolute left-6 top-6 max-w-[560px] lg:left-8">
            <p className="eyebrow text-text-secondary">
              <Link href="/me/maps" className="pointer-events-auto hover:underline">
                {t("title")}
              </Link>
              {map.visibility === "shared_link" ? ` · ${t("shared")}` : ` · ${t("private")}`}
            </p>
            <h1
              id="map-name"
              className="mt-2 font-display text-[clamp(36px,5vw,60px)] leading-[1.05] text-text-primary"
              data-testid="map-name"
            >
              {map.name}
            </h1>
            {map.description ? <p className="mt-2 text-body text-text-secondary">{map.description}</p> : null}
          </div>
        </section>
        <div className="mx-auto max-w-[1400px] px-4 pb-16 pt-6 md:px-6 lg:px-8">
          <MapContents
            artists={map.artists}
            relations={map.relations}
            complete={map.relationsComplete}
            notes={map.notes}
            personalLinks={map.personalLinks}
            marks={{ favourites: map.favourites, tags: map.tags }}
            filter={filter}
            filterHref={filterHref}
            artistAction={(a) => (
              <RemoveArtist mapId={id} locale={locale} version={version} artist={a.mbid.toLowerCase()} artistName={a.name} />
            )}
          />
          <div className="mt-10 grid gap-8 md:grid-cols-2">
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
