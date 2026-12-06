// Path page (FR-050, FR-051, FR-070; design screen 04): pick a start and a destination, choose which relation types the route may
// travel over, and see the shortest route — in the sky, left to right, and as an ordered, sourced list. Server-rendered from the URL
// alone, so the same URL gives the same route (the API is deterministic, NFR-02). The narration panel (FR-052) tells the route on request.
import type { Metadata } from "next";
import { hasLocale } from "next-intl";
import { getLocale, getTranslations, setRequestLocale } from "next-intl/server";
import { notFound } from "next/navigation";
import { Dots } from "@/components/Dots";
import { PathSky } from "@/components/path/PathSky";
import { NarrationPanel } from "@/components/path/NarrationPanel";
import { PathPicker } from "@/components/path/PathPicker";
import { NoteEditor } from "@/components/notes/NoteEditor";
import { SiteHeader } from "@/components/SiteHeader";
import { Link } from "@/i18n/navigation";
import { routing } from "@/i18n/routing";
import { getArtist, getPath, type PathResponse } from "@/lib/api-server";
import { confidenceDisplay, formatPeriodDetail, licence, sourceName } from "@/lib/format";
import { knownType } from "@/lib/relations";
import { toPathSkyGraph } from "@/sky/path-layout";
import { artistHref, loadPathView, PATH_TYPES, pathHref, toggleVia, type PathViewState } from "@/state/url-state";

type Params = Promise<{ locale: string }>;
type SearchParams = Promise<Record<string, string | string[] | undefined>>;

export const dynamic = "force-dynamic";

const MAX_HOPS = 6;

async function resolve(params: Params) {
  const { locale } = await params;
  if (!hasLocale(routing.locales, locale)) notFound();
  return locale;
}

async function names(view: PathViewState, locale: string) {
  const [from, to] = await Promise.all([
    view.from ? getArtist(view.from, locale).catch(() => null) : null,
    view.to ? getArtist(view.to, locale).catch(() => null) : null,
  ]);
  return { fromName: from?.artist.name ?? null, toName: to?.artist.name ?? null };
}

export async function generateMetadata({ params, searchParams }: { params: Params; searchParams: SearchParams }): Promise<Metadata> {
  const locale = await resolve(params);
  const view = await loadPathView(searchParams);
  const t = await getTranslations({ locale, namespace: "path" });
  const { fromName, toName } = await names(view, locale);
  return {
    title: fromName && toName ? t("metaTitle", { from: fromName, to: toName }) : t("metaTitleEmpty"),
    robots: { index: false },
  };
}

export default async function PathPage({ params, searchParams }: { params: Params; searchParams: SearchParams }) {
  const locale = await resolve(params);
  setRequestLocale(locale);
  const view = await loadPathView(searchParams);
  const t = await getTranslations("path");
  const tr = await getTranslations("relations");
  const { fromName, toName } = await names(view, locale);
  const ready = view.from && view.to && view.from !== view.to && fromName && toName;
  const path = ready ? await getPath(view.from!, view.to!, view.via, view.writers) : null;
  const current = pathHref(view);

  return (
    <div className="min-h-screen bg-sky-950">
      <SiteHeader href={current} locale={locale} />
      <main id="main" className="mx-auto max-w-[1400px] px-4 pb-16 pt-6 md:px-6 lg:px-8">
        <div role="group" aria-label={t("pickTitle")} className="flex flex-wrap items-center gap-3">
          <span className="text-small text-text-secondary" aria-hidden="true">
            {t("from")}
          </span>
          <PathPicker
            key={`from-${view.from ?? ""}`}
            view={view}
            field="from"
            label={t("fromLabel")}
            placeholder={t("fromPlaceholder")}
            initialText={fromName ?? ""}
          />
          <Link
            href={pathHref({ ...view, from: view.to, to: view.from })}
            className="rounded-pill glass px-3 py-1.5 text-text-secondary hover:text-text-primary"
            aria-label={t("swap")}
            title={t("swap")}
            data-testid="swap"
          >
            <span aria-hidden="true">⇄</span>
          </Link>
          <span className="text-small text-text-secondary" aria-hidden="true">
            {t("to")}
          </span>
          <PathPicker
            key={`to-${view.to ?? ""}`}
            view={view}
            field="to"
            label={t("toLabel")}
            placeholder={t("toPlaceholder")}
            initialText={toName ?? ""}
          />
        </div>

        <nav aria-labelledby="via-title" className="mt-4">
          <h2 id="via-title" className="eyebrow inline text-text-muted">
            {t("travelVia")}
          </h2>
          <p className="sr-only">{t("travelViaHint")}</p>
          <ul className="mt-2 flex flex-wrap gap-2">
            {PATH_TYPES.map((type) => {
              const on = view.via.includes(type);
              return (
                <li key={type}>
                  <Link
                    href={pathHref({ ...view, via: toggleVia(view.via, type) })}
                    aria-current={on ? "true" : undefined}
                    className={`inline-block rounded-pill border px-3 py-1 text-small ${
                      on
                        ? "border-accent-starlight/60 bg-accent-starlight/15 text-text-primary"
                        : "border-glass-border text-text-muted line-through"
                    }`}
                    data-testid={`via-${type}`}
                    data-on={on}
                  >
                    {tr(`type.${type}`)}
                    <span className="sr-only">{on ? ` (${t("viaOn")})` : ` (${t("viaOff")})`}</span>
                  </Link>
                </li>
              );
            })}
            {view.via.includes("credit") ? (
              <li>
                <Link
                  href={pathHref({ ...view, writers: !view.writers })}
                  aria-current={view.writers ? "true" : undefined}
                  className={`inline-block rounded-pill border px-3 py-1 text-small ${
                    view.writers
                      ? "border-accent-starlight/60 bg-accent-starlight/15 text-text-primary"
                      : "border-glass-border text-text-muted line-through"
                  }`}
                  data-testid="via-writer-credits"
                  data-on={view.writers}
                >
                  {t("writerCredits")}
                  <span className="sr-only">{view.writers ? ` (${t("viaOn")})` : ` (${t("viaOff")})`}</span>
                </Link>
              </li>
            ) : null}
          </ul>
          <p className="mt-2 text-caption text-text-muted">{t("writerCreditsHint")}</p>
        </nav>

        {!ready ? (
          <section className="mt-12 max-w-2xl">
            <h1 className="font-display text-[clamp(36px,5vw,56px)] leading-tight text-text-primary">{t("pickTitle")}</h1>
            <p className="mt-3 text-body text-text-secondary">
              {(view.from && !fromName) || (view.to && !toName) ? t("unknownArtist") : t("pickIntro")}
            </p>
          </section>
        ) : (
          <Route path={path} fromName={fromName!} toName={toName!} query={narrationQueryOf(view)} />
        )}
      </main>
    </div>
  );
}

/** The narration asks for exactly the route on screen: same ends, same allowed relation types, same writer-credit choice (D-33). */
function narrationQueryOf(view: PathViewState): string {
  const q = new URLSearchParams({ from: view.from!, to: view.to! });
  if (view.via.length < PATH_TYPES.length) q.set("types", view.via.join(","));
  if (view.writers) q.set("writerCredits", "true");
  return q.toString();
}

async function Route({ path, fromName, toName, query }: { path: PathResponse | null; fromName: string; toName: string; query: string }) {
  const t = await getTranslations("path");
  return (
    <>
      <section aria-labelledby="route-title" className="mt-8">
        <p className="eyebrow text-text-muted">{t("eyebrow")}</p>
        <h1 id="route-title" className="mt-2 font-display text-[clamp(36px,5vw,64px)] leading-[1.05] text-text-primary">
          {fromName} <em className="text-accent-starlight">{t("titleConnector")}</em> {toName}
        </h1>
        {path?.outcome === "found" ? (
          <p className="mt-2 text-body text-text-secondary tabular" data-testid="route-summary">
            {t("summary", { hops: path.hops.length, artists: path.nodes.length })} ·{" "}
            {Number(path.alternativeCount) >= 2147483647
              ? t("alternativesMany")
              : t("alternatives", { count: Number(path.alternativeCount) })}
          </p>
        ) : (
          <p
            className="mt-4 max-w-2xl rounded-card glass px-4 py-3 text-body text-text-secondary"
            role="status"
            data-testid="route-outcome"
          >
            {path?.outcome === "budget_exceeded" ? t("budgetExceeded") : t("noPath", { max: MAX_HOPS })}
          </p>
        )}
      </section>
      {path?.outcome === "found" ? <Found path={path} fromName={fromName} toName={toName} query={query} /> : null}
    </>
  );
}

async function Found({ path, fromName, toName, query }: { path: PathResponse; fromName: string; toName: string; query: string }) {
  const t = await getTranslations("path");
  const tr = await getTranslations("relations");
  const tp = await getTranslations("period");
  const locale = await getLocale();
  const graph = toPathSkyGraph(path);
  const order = graph.nodes.map((n) => n.id);
  const words = { present: tp("present"), unknown: tp("unknown") };
  return (
    <>
      <section
        className="relative mt-6 h-[min(56vh,560px)] min-h-[380px] overflow-hidden rounded-panel"
        aria-label={t("skyLabel", { from: fromName, to: toName })}
      >
        <PathSky graph={graph} order={order} label={t("skyLabel", { from: fromName, to: toName })} />
      </section>
      <section aria-labelledby="steps-title" className="mt-8 max-w-3xl">
        <h2 id="steps-title" className="eyebrow text-text-muted">
          {t("stepsTitle")}
        </h2>
        <ol className="mt-3 flex flex-col gap-3" data-testid="route-steps">
          {path.hops.map((hop, i) => {
            const r = hop.relation;
            const a = path.nodes[i]!;
            const b = path.nodes[i + 1]!;
            const conf = confidenceDisplay(r.confidence);
            const period = formatPeriodDetail(locale, r.period, words);
            return (
              <li key={r.id} id={`step-${i + 1}`} data-role={r.role ?? undefined} className="scroll-mt-6 rounded-card glass p-4">
                <p className="text-caption text-text-muted tabular">
                  {t("step", { index: i + 1 })} · {tr(`type.${knownType(r.type)}`)}
                  {r.role ? ` · ${r.role}` : null}
                  {r.derived ? <span className="ml-2 rounded-chip border border-glass-border px-1.5">{t("derivedNote")}</span> : null}
                </p>
                <p className="mt-1 text-body text-text-primary">
                  <Link href={artistHref(a.mbid.toLowerCase())} className="underline-offset-2 hover:underline">
                    {a.name}
                  </Link>{" "}
                  →{" "}
                  <Link href={artistHref(b.mbid.toLowerCase())} className="underline-offset-2 hover:underline">
                    {b.name}
                  </Link>
                </p>
                <p className="mt-2 text-caption text-text-secondary">
                  {sourceName(r.source) ?? tr("derivedFrom")} · {licence(r.license)?.label ?? tr("termsOfUse")}
                  {period ? <span className="tabular"> · {period}</span> : null} · <Dots value={Number(r.confidence)} />{" "}
                  <span className="sr-only">{tr("confidence.label", { level: tr(`confidence.${conf.level}`) })}</span>
                </p>
                <div className="mt-2">
                  <NoteEditor kind="relation" target={r.id.toLowerCase()} label={`${a.name} → ${b.name}`} compact />
                </div>
              </li>
            );
          })}
        </ol>
        <p className="mt-4 text-caption text-text-muted">{t("ruleNote", { rule: path.ruleVersion, version: path.dataVersion })}</p>
      </section>
      <NarrationPanel
        key={query}
        query={query}
        locale={locale}
        steps={path.hops.map((h, index) => ({ relationId: h.relation.id, index }))}
      />
    </>
  );
}
