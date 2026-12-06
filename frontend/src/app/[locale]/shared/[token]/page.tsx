// D-41: a map shared through its read-only link. No account needed; nothing about the owner is shown or sent. Not indexed, no referrer
// onwards (the link is the secret), never cached, so a revoked link stops at once.
import type { Metadata } from "next";
import { hasLocale } from "next-intl";
import { getTranslations, setRequestLocale } from "next-intl/server";
import { notFound } from "next/navigation";
import { MapContents } from "@/components/maps/MapContents";
import { MapSky } from "@/components/maps/MapSky";
import { SiteHeader } from "@/components/SiteHeader";
import { routing } from "@/i18n/routing";
import { isShareToken, meApi, type SharedMap } from "@/lib/me-server";
import { toMapSkyGraph } from "@/sky/map-layout";

type Params = Promise<{ locale: string; token: string }>;

export const dynamic = "force-dynamic";

async function resolve(params: Params) {
  const { locale, token } = await params;
  if (!hasLocale(routing.locales, locale) || !isShareToken(token)) notFound();
  return { locale, token };
}

async function load(token: string): Promise<SharedMap | null> {
  const { data } = await (await meApi(null)).GET("/api/v1/shared/maps/{token}", { params: { path: { token } } });
  return data ?? null;
}

export async function generateMetadata({ params }: { params: Params }): Promise<Metadata> {
  const { locale } = await resolve(params);
  const t = await getTranslations({ locale, namespace: "maps" });
  return { title: t("sharedMetaTitle"), robots: { index: false, follow: false }, referrer: "no-referrer" };
}

export default async function SharedMapPage({ params }: { params: Params }) {
  const { locale, token } = await resolve(params);
  setRequestLocale(locale);
  const t = await getTranslations("maps");
  const map = await load(token);
  if (!map) notFound();
  const graph = toMapSkyGraph(map.artists, map.relations, map.personalLinks);

  return (
    <div className="min-h-screen bg-sky-950">
      {/* The header's language switch must not put the secret into another URL than this one. */}
      <SiteHeader href={`/shared/${token}`} locale={locale} />
      <main id="main">
        <section aria-labelledby="map-name" className="relative h-[min(60vh,620px)] min-h-[420px] overflow-hidden">
          {graph.nodes.length > 0 ? <MapSky graph={graph} label={t("skyLabel", { name: map.name })} /> : null}
          <div className="pointer-events-none absolute left-6 top-6 max-w-[560px] lg:left-8">
            <p className="eyebrow text-text-secondary" data-testid="shared-eyebrow">
              {t("sharedEyebrow")}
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
          />
        </div>
      </main>
    </div>
  );
}
