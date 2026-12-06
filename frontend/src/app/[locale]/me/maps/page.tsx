// FR-091 "My maps": the signed-in visitor's maps and latest trails (D-38: trails not kept are deleted 90 days after their last step).
// Server-rendered with the visitor's token; not indexed, never cached.
import type { Metadata } from "next";
import { hasLocale } from "next-intl";
import { getTranslations, setRequestLocale } from "next-intl/server";
import { notFound } from "next/navigation";
import { KeepTrail } from "@/components/maps/MapForms";
import { SiteHeader } from "@/components/SiteHeader";
import { Link } from "@/i18n/navigation";
import { routing } from "@/i18n/routing";
import { localeTag } from "@/lib/format";
import { meApi, pageToken, type MapSummary, type Trail } from "@/lib/me-server";

type Params = Promise<{ locale: string }>;

export const dynamic = "force-dynamic";

export async function generateMetadata({ params }: { params: Params }): Promise<Metadata> {
  const { locale } = await params;
  if (!hasLocale(routing.locales, locale)) notFound();
  const t = await getTranslations({ locale, namespace: "maps" });
  return { title: t("metaTitle"), robots: { index: false, follow: false } };
}

async function load(): Promise<
  { state: "signedOut" } | { state: "unavailable" } | { state: "ready"; maps: MapSummary[]; trails: Trail[] }
> {
  const token = await pageToken();
  if (!token) return { state: "signedOut" };
  const api = await meApi(token);
  const [maps, trails] = await Promise.all([api.GET("/api/v1/me/maps"), api.GET("/api/v1/me/trails")]);
  if (maps.response.status === 401 || trails.response.status === 401) return { state: "signedOut" };
  if (!maps.data || !trails.data) return { state: "unavailable" };
  return { state: "ready", maps: [...maps.data], trails: [...trails.data] };
}

export default async function MyMapsPage({ params }: { params: Params }) {
  const { locale } = await params;
  if (!hasLocale(routing.locales, locale)) notFound();
  setRequestLocale(locale);
  const t = await getTranslations("maps");
  const view = await load();
  const when = new Intl.DateTimeFormat(localeTag(locale), { dateStyle: "medium", timeStyle: "short" });
  const day = new Intl.DateTimeFormat(localeTag(locale), { dateStyle: "medium" });

  return (
    <div className="min-h-screen bg-sky-950">
      <SiteHeader href="/me/maps" locale={locale} />
      <main id="main" className="mx-auto max-w-[1100px] px-4 pb-16 pt-6 md:px-6 lg:px-8">
        <p className="eyebrow text-text-muted">{t("eyebrow")}</p>
        <h1 className="mt-2 font-display text-[clamp(36px,5vw,56px)] leading-tight text-text-primary">{t("title")}</h1>
        {view.state === "signedOut" ? (
          <p className="mt-6 text-body text-text-secondary" data-testid="maps-signed-out">
            {t("signInFirst")}{" "}
            <a className="underline" href={`/api/auth/login?returnTo=${encodeURIComponent(`/${locale}/me/maps`)}`}>
              {t("signIn")}
            </a>
          </p>
        ) : view.state === "unavailable" ? (
          <p className="mt-6 text-body text-text-secondary">{t("unavailable")}</p>
        ) : (
          <>
            <section aria-labelledby="maps-title" className="mt-8">
              <h2 id="maps-title" className="font-display text-h2 text-text-primary">
                {t("mapsTitle")}
              </h2>
              {view.maps.length === 0 ? <p className="mt-2 text-small text-text-secondary">{t("noMaps")}</p> : null}
              <ul className="mt-3 grid gap-2 md:grid-cols-2" data-testid="maps-list">
                {view.maps.map((m) => (
                  <li key={m.id} className="rounded-card glass px-4 py-3">
                    <Link href={`/map/${m.id}`} className="font-display text-h3 text-text-primary hover:underline">
                      {m.name}
                    </Link>
                    <p className="text-caption text-text-muted tabular">
                      {t("mapMeta", { count: Number(m.nodeCount), updated: when.format(new Date(m.updatedAt)) })}
                      {m.visibility === "shared_link" ? ` · ${t("shared")}` : ""}
                    </p>
                  </li>
                ))}
              </ul>
            </section>
            <section aria-labelledby="trails-title" className="mt-10">
              <h2 id="trails-title" className="font-display text-h2 text-text-primary">
                {t("trailsTitle")}
              </h2>
              <p className="mt-1 text-small text-text-secondary">{t("trailsHint")}</p>
              {view.trails.length === 0 ? <p className="mt-2 text-small text-text-secondary">{t("noTrails")}</p> : null}
              <ul className="mt-3 flex flex-col gap-2" data-testid="trails-list">
                {view.trails.map((trail) => (
                  <li key={trail.id} className="rounded-card glass px-4 py-3" data-testid="trail">
                    <p className="text-caption text-text-muted tabular">
                      {t("trailMeta", { steps: Number(trail.stepCount), started: when.format(new Date(trail.startedAt)) })}
                    </p>
                    <p className="mt-1 text-small text-text-primary">
                      {trail.artists.slice(0, 12).map((a, i) => (
                        <span key={a.mbid}>
                          {i > 0 ? " → " : ""}
                          <Link href={`/artist/${a.mbid.toLowerCase()}`} className="hover:underline">
                            {a.name}
                          </Link>
                        </span>
                      ))}
                      {trail.artists.length > 12 ? ` … +${trail.artists.length - 12}` : ""}
                    </p>
                    <div className="mt-2">
                      {trail.keptMapId ? (
                        <Link href={`/map/${trail.keptMapId}`} className="text-small underline" data-testid="trail-kept">
                          {t("keptAs")}
                        </Link>
                      ) : (
                        <KeepTrail
                          trailId={trail.id}
                          locale={locale}
                          defaultName={t("trailDefaultName", { date: day.format(new Date(trail.startedAt)) })}
                        />
                      )}
                    </div>
                  </li>
                ))}
              </ul>
            </section>
          </>
        )}
      </main>
    </div>
  );
}
