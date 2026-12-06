// Path page (FR-050, FR-051, FR-070; design screen 04): pick a start and a destination, choose which relation types the route may
// travel over, and see the shortest route — in the sky, left to right, and as an ordered, sourced list. Server-rendered from the URL
// alone, so the same URL gives the same route (the API is deterministic, NFR-02). The narration panel (FR-052) tells the route on request.
import type { Metadata } from "next";
import { hasLocale } from "next-intl";
import { getLocale, getTranslations, setRequestLocale } from "next-intl/server";
import { notFound, redirect } from "next/navigation";
import { Dots } from "@/components/Dots";
import { PathSky } from "@/components/path/PathSky";
import { NarrationPanel } from "@/components/path/NarrationPanel";
import { PathPicker } from "@/components/path/PathPicker";
import { NoteEditor } from "@/components/notes/NoteEditor";
import { SiteHeader } from "@/components/SiteHeader";
import { HelpLink } from "@/components/help/HelpLink";
import { Link } from "@/i18n/navigation";
import { routing } from "@/i18n/routing";
import { getArtist, getPath, type PathResponse } from "@/lib/api-server";
import { confidenceDisplay, formatPeriodDetail, licence, sourceName } from "@/lib/format";
import { PANEL_INSET_PX } from "@/lib/panel";
import { knownType } from "@/lib/relations";
import { routeLabelIndexes, routeRelationHops } from "@/lib/route-labels";
import { toPathSkyGraph } from "@/sky/path-layout";
import { artistHref, loadPathView, PATH_TYPES, pathHref, selectedRoute, toggleVia, type PathViewState } from "@/state/url-state";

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
  const { fromName, toName } = await names(view, locale);
  const ready = view.from && view.to && view.from !== view.to && fromName && toName;
  const path = ready ? await getPath(view.from!, view.to!, view.via, view.writers) : null;
  const current = pathHref(view);
  const found = ready && path?.outcome === "found";

  const pickers = (
    <div role="group" aria-label={t("pickTitle")} className="flex flex-wrap items-center gap-2 md:flex-nowrap">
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
        href={pathHref({ ...view, from: view.to, to: view.from, route: 1 })}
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
  );

  return (
    <div className="min-h-screen bg-sky-950">
      <SiteHeader href={current} locale={locale}>
        {pickers}
      </SiteHeader>
      <main id="main">
        {found ? (
          <Found path={path} view={view} fromName={fromName!} toName={toName!} query={narrationQueryOf(view)} />
        ) : (
          <div className="mx-auto max-w-[1400px] px-4 pb-16 pt-6 md:px-6 lg:px-8">
            <ViaChips view={view} />
            {!ready ? (
              <section className="mt-12 max-w-2xl">
                <div className="flex items-start gap-4">
                  <h1 className="font-display text-[clamp(36px,5vw,56px)] leading-tight text-text-primary">{t("pickTitle")}</h1>
                  <HelpLink guide="paths" section="find-route" topic="path" className="mt-3" />
                </div>
                <p className="mt-3 text-body text-text-secondary">
                  {(view.from && !fromName) || (view.to && !toName) ? t("unknownArtist") : t("pickIntro")}
                </p>
              </section>
            ) : (
              <section aria-labelledby="route-title" className="mt-8">
                <p className="eyebrow text-text-muted">{t("eyebrow")}</p>
                <h1 id="route-title" className="mt-2 font-display text-[clamp(36px,5vw,64px)] leading-[1.05] text-text-primary">
                  {fromName} <em className="text-accent-starlight">{t("titleConnector")}</em> {toName}
                </h1>
                <p
                  className="mt-4 max-w-2xl rounded-card glass px-4 py-3 text-body text-text-secondary"
                  role="status"
                  data-testid="route-outcome"
                >
                  {path?.outcome === "budget_exceeded" ? t("budgetExceeded") : t("noPath", { max: MAX_HOPS })}
                </p>
              </section>
            )}
          </div>
        )}
      </main>
    </div>
  );
}

/** Which relation types the route may travel over (FR-050), each a link to the URL with that type switched (FR-070). */
async function ViaChips({ view }: { view: PathViewState }) {
  const t = await getTranslations("path");
  const tr = await getTranslations("relations");
  const chip = (on: boolean) =>
    `inline-block rounded-pill border px-3 py-1 text-small ${
      on ? "border-accent-starlight/60 bg-accent-starlight/15 text-text-primary" : "border-glass-border text-text-muted line-through"
    }`;
  return (
    <nav aria-labelledby="via-title" className="pointer-events-auto">
      <div className="inline-flex flex-wrap items-center gap-2 rounded-[22px] glass py-1.5 pl-4 pr-2">
        <h2 id="via-title" className="eyebrow text-text-muted">
          {t("travelVia")}
        </h2>
        <p className="sr-only">{t("travelViaHint")}</p>
        <ul className="flex flex-wrap gap-1.5">
          {PATH_TYPES.map((type) => {
            const on = view.via.includes(type);
            return (
              <li key={type}>
                <Link
                  href={pathHref({ ...view, via: toggleVia(view.via, type), route: 1 })}
                  aria-current={on ? "true" : undefined}
                  className={chip(on)}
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
                href={pathHref({ ...view, writers: !view.writers, route: 1 })}
                aria-current={view.writers ? "true" : undefined}
                className={chip(view.writers)}
                data-testid="via-writer-credits"
                data-on={view.writers}
              >
                {t("writerCredits")}
                <span className="sr-only">{view.writers ? ` (${t("viaOn")})` : ` (${t("viaOff")})`}</span>
              </Link>
            </li>
          ) : null}
        </ul>
      </div>
      <p className="mt-2 max-w-[640px] text-caption text-text-muted">{t("writerCreditsHint")}</p>
    </nav>
  );
}

/** The narration asks for exactly the route on screen: same ends, same allowed relation types, same writer-credit choice (D-33). */
function narrationQueryOf(view: PathViewState): string {
  const q = new URLSearchParams({ from: view.from!, to: view.to! });
  if (view.via.length < PATH_TYPES.length) q.set("types", view.via.join(","));
  if (view.writers) q.set("writerCredits", "true");
  return q.toString();
}

// Design 04 (D-47): the route fills the screen as a golden band across the sky; the story and the sourced steps sit in a panel on the
// right, the steps again as a strip along the bottom, the other routes of equal length in a card bottom left. `?route=N` picks which
// of the returned routes (path-alternatives-v1) is drawn and listed. Below `lg` everything stacks under the sky.
async function Found({
  path,
  view,
  fromName,
  toName,
  query,
}: {
  path: PathResponse;
  view: PathViewState;
  fromName: string;
  toName: string;
  query: string;
}) {
  const t = await getTranslations("path");
  const tr = await getTranslations("relations");
  const tp = await getTranslations("period");
  const locale = await getLocale();
  const routes = [{ nodes: path.nodes, hops: path.hops }, ...path.alternatives];
  const index = selectedRoute(view.route, routes.length);
  // One view, one URL (FR-070): a route number this answer does not have (data changed, or typed by hand) goes to the canonical URL.
  if (index !== view.route) redirect(`/${locale}${pathHref({ ...view, route: index })}`);
  const route = routes[index - 1]!;
  const graph = toPathSkyGraph(route);
  const order = graph.nodes.map((n) => n.id);
  const words = { present: tp("present"), unknown: tp("unknown") };
  return (
    <section
      aria-labelledby="route-title"
      className="relative lg:h-[calc(100vh-64px)] lg:min-h-[680px] lg:overflow-hidden"
      data-testid="route"
    >
      <div
        className="relative h-[min(60vh,600px)] min-h-[400px] overflow-hidden lg:absolute lg:inset-0 lg:h-auto lg:min-h-0"
        aria-label={t("skyLabel", { from: fromName, to: toName })}
        role="region"
      >
        <PathSky graph={graph} order={order} label={t("skyLabel", { from: fromName, to: toName })} panelInset={PANEL_INSET_PX} />
      </div>

      <div className="pointer-events-none absolute left-4 right-4 top-4 md:left-6 lg:left-8 lg:right-[528px]">
        <ViaChips view={view} />
        <div className="mt-6 flex items-center gap-3">
          <p className="eyebrow text-text-muted">{t("eyebrow")}</p>
          <HelpLink guide="paths" section="find-route" topic="path" className="pointer-events-auto" />
        </div>
        <h1 id="route-title" className="mt-2 font-display text-[clamp(36px,4.6vw,64px)] leading-[1.02] text-text-primary">
          {fromName} <em className="text-accent-starlight">{t("titleConnector")}</em>
          <br />
          {toName}
        </h1>
        <p className="mt-2 text-body text-text-secondary tabular" data-testid="route-summary">
          {t("summary", { hops: path.hops.length, artists: path.nodes.length })} ·{" "}
          {Number(path.alternativeCount) >= 2147483647
            ? t("alternativesMany")
            : t("alternatives", { count: Number(path.alternativeCount) })}
          {routes.length > 1 ? <span data-testid="route-of"> · {t("routeOf", { index, count: routes.length })}</span> : null}
        </p>
      </div>

      <ol
        className="mx-4 mt-4 flex gap-2 overflow-x-auto rounded-panel glass-strong p-3 md:mx-6 lg:absolute lg:bottom-6 lg:left-8 lg:right-[528px] lg:mx-0 lg:mt-0"
        aria-label={t("stepsTitle")}
        data-testid="route-strip"
      >
        {route.hops.map((hop, i) => (
          <li key={hop.relation.id} className="min-w-[150px] flex-1">
            <a href={`#step-${i + 1}`} className="block rounded-card px-3 py-2 hover:bg-glass-fill">
              <span className="flex items-center gap-1.5 text-[11px] font-semibold uppercase tracking-[0.12em] text-text-muted">
                <span aria-hidden="true" className="h-1.5 w-1.5 rounded-full bg-accent-starlight" />
                {i + 1} · {tr(`type.${knownType(hop.relation.type)}`)}
              </span>
              <span className="mt-0.5 block truncate text-small text-text-primary">{route.nodes[i + 1]!.name}</span>
            </a>
          </li>
        ))}
      </ol>

      {routes.length > 1 ? <OtherRoutes routes={routes} index={index} view={view} /> : null}

      <aside
        aria-label={t("panelLabel")}
        className="relative z-10 mx-4 mt-6 flex flex-col overflow-hidden rounded-panel glass-strong md:mx-6 lg:absolute lg:bottom-6 lg:right-6 lg:top-6 lg:mx-0 lg:mt-0 lg:w-[480px]"
        data-testid="route-panel"
      >
        <div className="panel-body flex min-h-0 flex-1 flex-col gap-6 overflow-y-auto px-6 py-5">
          {index === 1 ? (
            <NarrationPanel
              key={query}
              query={query}
              locale={locale}
              steps={path.hops.map((h, step) => ({ relationId: h.relation.id, index: step }))}
            />
          ) : (
            <section aria-labelledby="narration-title" className="rounded-panel glass p-5" data-testid="narration-other-route">
              <h2 id="narration-title" className="eyebrow text-text-muted">
                {t("narration.title")}
              </h2>
              <p className="mt-2 text-small text-text-secondary">
                {t("narration.routeOneOnly")}{" "}
                <Link
                  href={pathHref({ ...view, route: 1 })}
                  className="underline hover:text-text-primary"
                  data-testid="narration-route-one"
                >
                  {t("narration.routeOneLink")}
                </Link>
              </p>
            </section>
          )}
          <section aria-labelledby="steps-title">
            <h2 id="steps-title" className="eyebrow text-text-muted">
              {t("stepsTitle")}
            </h2>
            <ol className="mt-3 flex flex-col gap-3" data-testid="route-steps">
              {route.hops.map((hop, i) => {
                const r = hop.relation;
                const a = route.nodes[i]!;
                const b = route.nodes[i + 1]!;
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
        </div>
      </aside>
    </section>
  );
}

type Route = { nodes: PathResponse["nodes"]; hops: PathResponse["hops"] };

/**
 * Design 04: every returned route of equal length (path-alternatives-v1), the one on screen marked, the others links to `?route=N`.
 * A route is named by the artist that sets it apart (`route-label-v1`); the second line shows how it arrives at the destination.
 */
async function OtherRoutes({ routes, index, view }: { routes: readonly Route[]; index: number; view: PathViewState }) {
  const t = await getTranslations("path");
  const tr = await getTranslations("relations");
  const hops = routes[0]!.hops.length;
  const labels = routeLabelIndexes(routes);
  const relationHops = routeRelationHops(routes);
  return (
    <nav
      aria-labelledby="other-routes-title"
      className="relative z-10 mx-4 mt-4 rounded-panel glass-strong px-4 py-3 md:mx-6 lg:absolute lg:bottom-[108px] lg:left-8 lg:mx-0 lg:mt-0 lg:w-[360px]"
      data-testid="other-routes"
    >
      <div className="flex items-baseline justify-between gap-3">
        <h2 id="other-routes-title" className="eyebrow text-text-muted">
          {t("otherRoutes.title")}
        </h2>
        <span className="text-caption text-text-muted tabular">{t("otherRoutes.stepsEach", { hops })}</span>
      </div>
      <ol className="mt-2 flex flex-col gap-1">
        {routes.map((route, i) => {
          const n = i + 1;
          const current = n === index;
          const inner = route.nodes.slice(1, -1);
          const destination = route.nodes[route.nodes.length - 1]!;
          const label = labels[i];
          const base =
            label != null
              ? t("otherRoutes.via", { name: route.nodes[label]!.name })
              : t("otherRoutes.direct", { type: tr(`type.${knownType(route.hops[0]!.relation.type)}`) });
          const differing = relationHops[i];
          const relation = differing != null ? route.hops[differing]!.relation : null;
          const title = relation ? `${base} · ${relation.role ?? tr(`type.${knownType(relation.type)}`)}` : base;
          const tail = inner.length > 0 ? `… → ${inner[inner.length - 1]!.name} → ${destination.name}` : `… → ${destination.name}`;
          const body = (
            <>
              <span className="flex items-baseline justify-between gap-3">
                <span className="truncate text-small font-medium text-text-primary">{title}</span>
                <span className={`shrink-0 text-caption ${current ? "text-accent-starlight" : "text-text-muted"}`}>
                  {current ? t("otherRoutes.showing") : t("otherRoutes.show")}
                </span>
              </span>
              <span className="mt-0.5 block truncate text-caption text-text-secondary">{tail}</span>
            </>
          );
          const box = "block rounded-card border px-3 py-1.5";
          return (
            <li key={n} data-testid={`other-route-${n}`}>
              {current ? (
                <div aria-current="true" className={`${box} border-accent-starlight/60 bg-accent-starlight/10`}>
                  {body}
                </div>
              ) : (
                <Link href={pathHref({ ...view, route: n })} className={`${box} border-glass-border hover:bg-glass-fill`}>
                  {body}
                </Link>
              )}
            </li>
          );
        })}
      </ol>
    </nav>
  );
}
