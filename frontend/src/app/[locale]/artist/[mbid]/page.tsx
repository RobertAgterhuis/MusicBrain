// Artist page (FR-003, FR-010–FR-015, FR-042, FR-070, FR-100): server-rendered and indexable (name, bio with attribution,
// key relations, sources), then hydrated into the sky. The centre is in the path; lens, trail and time-slider year in the query.
import type { Metadata } from "next";
import { hasLocale } from "next-intl";
import { getTranslations, setRequestLocale } from "next-intl/server";
import { notFound } from "next/navigation";
import { AddToMap } from "@/components/artist/AddToMap";
import { HelpLink } from "@/components/help/HelpLink";
import { ArtistPanel } from "@/components/artist/ArtistPanel";
import { About, ExternalLinks, Facts, Sources } from "@/components/artist/ArtistSections";
import { FocusMode, type FocusItem } from "@/components/artist/FocusMode";
import { Discography } from "@/components/artist/Discography";
import { ListenPanel } from "@/components/artist/ListenPanel";
import { FilterPanel } from "@/components/artist/FilterPanel";
import { Lineup, LineupStrip } from "@/components/artist/Lineup";
import { ListView } from "@/components/artist/ListView";
import { connectionsModel, RelationsTable } from "@/components/artist/RelationsTable";
import { TimeSlider } from "@/components/artist/TimeSlider";
import { TrailRecorder } from "@/components/artist/TrailRecorder";
import { Breadcrumbs, EdgeLegend, LensSwitch } from "@/components/artist/SkyChrome";
import { ArtistMarks } from "@/components/marks/ArtistMarks";
import { PersonalLinks } from "@/components/marks/PersonalLinks";
import { NoteEditor } from "@/components/notes/NoteEditor";
import { SearchBox } from "@/components/SearchBox";
import { SiteHeader } from "@/components/SiteHeader";
import { PersonalSky } from "@/components/sky/PersonalSky";
import { Link } from "@/i18n/navigation";
import { routing } from "@/i18n/routing";
import { getArtist, getLineup, getNeighborhood, type Neighborhood } from "@/lib/api-server";
import { embedsFor } from "@/lib/embeds";
import { PANEL_INSET_PX, parsePanelTab } from "@/lib/panel";
import { formatPeriodYears, localeTag, toNumber } from "@/lib/format";
import { changesIn, lineupChart, lineupEvents } from "@/lib/lineup";
import { genreColour, genreFamily } from "@/lib/genre";
import { connectedCount, focusSequence, groupRelations, hiddenCounts, type KnownRelationType } from "@/lib/relations";
import { toSkyGraph, withLineupMarks } from "@/sky/graph-model";
import {
  activeFilterCount,
  artistHref,
  layoutSeed,
  loadArtistView,
  MAX_TRAIL,
  normaliseMbid,
  pathHref,
  surpriseHref,
  trailAfterTravel,
} from "@/state/url-state";

type Params = Promise<{ locale: string; mbid: string }>;
type SearchParams = Promise<Record<string, string | string[] | undefined>>;

export const dynamic = "force-dynamic";

async function resolve(params: Params) {
  const { locale, mbid: raw } = await params;
  if (!hasLocale(routing.locales, locale)) notFound();
  const mbid = normaliseMbid(raw);
  if (!mbid) notFound();
  return { locale, mbid };
}

export async function generateMetadata({ params, searchParams }: { params: Params; searchParams: SearchParams }): Promise<Metadata> {
  const { locale, mbid } = await resolve(params);
  const { lens } = await loadArtistView(searchParams);
  const detail = await getArtist(mbid, locale);
  if (!detail) return {};
  const t = await getTranslations({ locale, namespace: "artist" });
  const tk = await getTranslations({ locale, namespace: "kind" });
  const a = detail.artist;
  const kind = tk.has(a.kind as "person") ? tk(a.kind as "person") : tk("other");
  const path = (l: string) => `/${l}${artistHref(mbid, { lens })}`;
  return {
    title: t("metaTitle", { name: a.name }),
    description:
      detail.bio?.text.slice(0, 200) ?? t("metaDescription", { name: a.name, kind: kind.toLowerCase(), origin: detail.origin ?? "none" }),
    alternates: {
      canonical: path(locale),
      languages: Object.fromEntries(routing.locales.map((l) => [localeTag(l), path(l)])),
    },
    openGraph: { title: a.name, type: "profile" },
  };
}

/** Names for the breadcrumbs: from the neighbourhood when present, otherwise from the API (cached per request). */
// Every crumb needs its name, so the cap is the trail length itself (MAX_TRAIL): at most 8 artist reads per page view on top of the page's
// own two, all charged to the visitor's rate-limit partition (client-ip.ts). A batch endpoint would make it one call (BACKLOG).
const MAX_CRUMB_LOOKUPS = MAX_TRAIL;

async function crumbsFor(trail: string[], hood: Neighborhood, locale: string) {
  // Names come from the neighbourhood already loaded, the rest from at most MAX_CRUMB_LOOKUPS artist reads (NFR-05: bounded work per
  // request). A crumb whose artist is unknown (404) is left out rather than shown as an id.
  const known = new Map(hood.nodes.map((n) => [n.mbid.toLowerCase(), n.name]));
  const toLookUp = new Set(trail.filter((id) => !known.has(id)).slice(-MAX_CRUMB_LOOKUPS));
  const names = await Promise.all(
    trail.map(
      async (id) => known.get(id) ?? (toLookUp.has(id) ? ((await getArtist(id, locale).catch(() => null))?.artist.name ?? null) : null),
    ),
  );
  return trail.flatMap((mbid, i) => (names[i] ? [{ mbid, name: names[i] }] : []));
}

export default async function ArtistPage({ params, searchParams }: { params: Params; searchParams: SearchParams }) {
  const { locale, mbid } = await resolve(params);
  setRequestLocale(locale);
  const { lens, trail: rawTrail, at, surprise, types, genre, country, era, view } = await loadArtistView(searchParams);
  const trail = rawTrail.filter((id) => id !== mbid);
  const filters = { types, genre, country, era };
  const [detail, hood] = await Promise.all([getArtist(mbid, locale), getNeighborhood(mbid, lens, at, filters)]);
  if (!detail || !hood) notFound();
  // FR-031: groups, orchestras and choirs have a line-up. The current year closes still-going bars; read once per render.
  const hasMembers = ["group", "orchestra", "choir"].includes(detail.artist.kind);
  const lineup = hasMembers ? await getLineup(mbid) : null;
  const now = new Date().getUTCFullYear();
  const crumbs = await crumbsFor(trail, hood, locale);
  const previous = crumbs.at(-1) ?? null;

  const t = await getTranslations("artist");
  const tk = await getTranslations("kind");
  const tg = await getTranslations("genre");
  const tp = await getTranslations("period");
  const ts = await getTranslations("nav");
  const tpath = await getTranslations("path");
  const a = detail.artist;
  const groups = groupRelations(hood, mbid);
  const hidden = hiddenCounts(hood);
  const graph = toSkyGraph({ centre: a, neighborhood: hood, lens, previous });
  const seed = layoutSeed(mbid, lens, hood.dataVersion);
  const family = genreFamily(a.genreFamily);
  const colour = genreColour(a.genreFamily);
  const years = formatPeriodYears(a.lifeSpan, { present: tp("present"), unknown: tp("unknown") });
  const kind = tk.has(a.kind as "person") ? tk(a.kind as "person") : tk("other");
  const currentHref = artistHref(mbid, { lens, trail, at, surprise, ...filters });
  const listViewHref = artistHref(mbid, { lens, trail, at, surprise, ...filters, view: "list" });
  const tsur = await getTranslations("surprise");
  // FR-060: the jump that led here started at the last trail entry; its seeded URL reproduces it.
  const surpriseFrom = surprise !== null && trail.length > 0 ? trail[trail.length - 1]! : null;
  const surpriseFromName = surpriseFrom ? (crumbs.find((c) => c.mbid === surpriseFrom)?.name ?? null) : null;
  const tt = await getTranslations("time");
  const range = hood.years
    ? {
        first: toNumber(hood.years.first),
        last: hood.years.stillGoing ? Math.max(toNumber(hood.years.last), now) : toNumber(hood.years.last),
      }
    : null;
  const chart = lineup ? lineupChart(lineup, now) : null;
  const changes = at !== null && chart ? changesIn(chart, at) : null;
  const events = chart ? lineupEvents(chart) : [];
  const caption =
    at === null
      ? null
      : changes && (changes.joins.length > 0 || changes.leaves.length > 0)
        ? [
            changes.joins.length > 0 ? tt("joins", { names: changes.joins.join(", "), count: changes.joins.length }) : null,
            changes.leaves.length > 0 ? tt("leaves", { names: changes.leaves.join(", "), count: changes.leaves.length }) : null,
          ]
            .filter(Boolean)
            .join(" · ")
        : hood.dateUnknownEdges.length > 0
          ? tt("undatedKept", { count: hood.dateUnknownEdges.length })
          : null;
  const tr = await getTranslations("relations");
  const periodWords = { present: tp("present"), unknown: tp("unknown") };
  const focusItems: FocusItem[] = focusSequence(groups).map(({ row, groupKey }) => ({
    mbid: row.other.mbid,
    name: row.other.name,
    label: tr(`group.${groupKey}` as `group.${KnownRelationType}_in`),
    period: formatPeriodYears(row.relation.period, periodWords),
    colour: genreColour(row.other.genreFamily),
    href: artistHref(row.other.mbid, { lens, trail: trailAfterTravel(trail, mbid, row.other.mbid) }),
  }));

  const connections = await connectionsModel({ groups, hidden, centre: mbid, lens, trail, dateUnknown: hood.dateUnknownEdges });
  const tl = await getTranslations("lens");

  const tabParam = parsePanelTab((await searchParams).tab);
  const hasLineup = lineup !== null && lineup.members.length > 0;
  const initialTab = tabParam ?? "about";

  const panelHeader = (
    <div className="pr-10" data-testid="panel-header">
      <p className="eyebrow text-text-muted tabular">
        {kind}
        {years ? ` · ${years}` : ""}
      </p>
      <p aria-hidden="true" className="mt-1 font-display text-[40px] leading-[1.05] text-text-primary">
        {a.name}
      </p>
      <p className="mt-1 text-small text-text-secondary">
        {detail.origin ? <span>{detail.origin} · </span> : null}
        <span style={{ color: colour }}>{tg(family)}</span>
      </p>
      <div className="mt-3 flex flex-wrap items-center gap-2">
        <Link
          href={pathHref({ from: mbid })}
          className="inline-block rounded-pill glass px-3 py-1 text-caption text-text-secondary hover:text-text-primary"
          data-testid="path-from-here"
        >
          {tpath("fromHere")}
        </Link>
        <HelpLink guide="explore" section="panel" topic="artist" />
      </div>
      <AddToMap artist={mbid} artistName={a.name} />
    </div>
  );

  return (
    <div className="min-h-screen bg-sky-950">
      <SiteHeader
        href={currentHref}
        locale={locale}
        listViewHref={listViewHref}
        lens={{
          label: tl(lens),
          current: lens,
          menu: <LensSwitch mbid={mbid} lens={lens} trail={trail} at={at} filters={filters} layout="menu" />,
        }}
      >
        <SearchBox variant="bar" />
        <div className="shrink-0 max-md:hidden">
          <LensSwitch mbid={mbid} lens={lens} trail={trail} at={at} filters={filters} />
        </div>
        <Link
          href={surpriseHref({ from: mbid, lens })}
          prefetch={false}
          title={tsur("buttonHint")}
          className="hidden items-center gap-2 rounded-pill glass px-4 py-2 text-small text-text-secondary hover:text-text-primary xl:inline-flex"
          data-testid="surprise-me"
        >
          <svg aria-hidden="true" width="14" height="14" viewBox="0 0 16 16" fill="none" stroke="currentColor" strokeWidth="1.5">
            <path d="M8 1.5l1.6 4.1 4.4.3-3.4 2.8 1.1 4.3L8 10.6 4.3 13l1.1-4.3L2 5.9l4.4-.3z" />
          </svg>
          {tsur("button")}
        </Link>
      </SiteHeader>
      <main id="main" className="max-md:pb-28">
        <TrailRecorder artist={mbid} lens={lens} year={at} />
        {/* Design 03 (D-47): from `lg` the sky fills the screen under the header and the panel lies over its right side. */}
        <section aria-labelledby="artist-name" className="relative lg:h-[calc(100vh-64px)] lg:min-h-[680px] lg:overflow-hidden">
          <div className="relative h-[52svh] min-h-[360px] overflow-hidden md:h-[min(74vh,760px)] md:min-h-[540px] lg:absolute lg:inset-0 lg:h-auto lg:min-h-0">
            <PersonalSky
              graph={withLineupMarks(graph, changes)}
              seed={seed}
              lens={lens}
              trail={trail}
              centreName={a.name}
              panelInset={PANEL_INSET_PX}
            />
            <div
              aria-hidden="true"
              className="pointer-events-none absolute inset-x-0 bottom-0 h-28 bg-gradient-to-t from-sky-950 md:hidden"
            />
            <div className="absolute left-4 right-4 top-3 md:hidden">
              <Breadcrumbs crumbs={crumbs} current={a.name} lens={lens} />
            </div>
            <div className="pointer-events-none absolute bottom-4 right-6 max-md:hidden lg:bottom-auto lg:right-[528px] lg:top-6">
              <EdgeLegend />
            </div>
          </div>
          <div className="pointer-events-none relative z-[1] -mt-14 px-6 text-center md:absolute md:left-6 md:top-6 md:mt-0 md:max-w-[580px] md:px-0 md:text-left lg:left-8">
            <p className="eyebrow text-text-secondary tabular">
              {kind}
              {years ? ` · ${years}` : ""}
            </p>
            <h1
              id="artist-name"
              className="mt-2 font-display text-[clamp(44px,6vw,72px)] leading-[1.02] text-text-primary"
              style={{ textShadow: `0 0 36px ${colour}55` }}
            >
              {a.name}
            </h1>
            {a.disambiguation ? <p className="mt-1 text-small text-text-secondary">{a.disambiguation}</p> : null}
            <p className="mt-3 text-body text-text-secondary">
              {detail.origin ? <span>{detail.origin} · </span> : null}
              <span style={{ color: colour }}>{tg(family)}</span>
            </p>
            <p className="mt-1 text-small text-text-muted tabular">{t("connectionsCount", { count: connectedCount(groups) })}</p>
            <a
              href="#connections"
              className="pointer-events-auto sr-only inline-block rounded-pill glass px-3 py-1 text-caption text-text-secondary hover:text-text-primary focus:not-sr-only"
            >
              {ts("skipToConnections")}
            </a>
            {surpriseFrom && surpriseFromName ? (
              <p className="pointer-events-auto mt-3 text-caption text-text-muted tabular" data-testid="surprise-landed">
                {tsur("landed", { from: surpriseFromName, seed: String(surprise) })}
                {" · "}
                <Link
                  href={surpriseHref({ from: surpriseFrom, seed: surprise, lens })}
                  prefetch={false}
                  className="underline hover:text-text-primary"
                  data-testid="surprise-again"
                >
                  {tsur("again")}
                </Link>
              </p>
            ) : null}
            {/* Design 07 (D-47): on phones one connection at a time under the title; the sky above rings it. */}
            <div className="pointer-events-auto -mx-2 mt-5 text-left md:hidden">
              <FocusMode items={focusItems} centreName={a.name} />
            </div>
            <div className="pointer-events-auto mx-auto mt-4 w-[min(560px,calc(100vw-3rem))] max-w-[560px] text-left md:mx-0">
              <FilterPanel
                mbid={mbid}
                lens={lens}
                trail={trail}
                at={at}
                filters={filters}
                appliedTypes={hood.types}
                facets={hood.facets.map((f) => ({ dimension: f.dimension, value: f.code, count: toNumber(f.count) }))}
              />
            </div>
          </div>
          <div className="flex flex-col gap-3 px-4 pt-6 md:px-6 lg:pointer-events-none lg:absolute lg:bottom-6 lg:left-8 lg:right-[528px] lg:px-0 lg:pt-0">
            <div className="max-md:hidden">
              <Breadcrumbs crumbs={crumbs} current={a.name} lens={lens} />
            </div>
            {range && range.first < range.last ? (
              <div className="lg:pointer-events-auto">
                <TimeSlider
                  mbid={mbid}
                  lens={lens}
                  trail={trail}
                  at={at}
                  first={range.first}
                  last={range.last}
                  caption={caption}
                  filters={filters}
                  events={events}
                  lineup={lineup && at !== null ? <LineupStrip lineup={lineup} at={at} now={now} /> : undefined}
                />
              </div>
            ) : null}
          </div>
          <ArtistPanel
            initial={initialTab}
            header={panelHeader}
            tabs={{
              listen: <ListenPanel embeds={embedsFor(detail.links)} artistName={a.name} />,
              about: (
                <>
                  <About detail={detail} />
                  <ArtistMarks mbid={mbid} name={a.name} />
                  <NoteEditor kind="artist" target={mbid} label={a.name} />
                </>
              ),
              facts: (
                <>
                  <Facts detail={detail} kind={kind} />
                  <Sources detail={detail} />
                </>
              ),
              ...(hasLineup ? { lineup: <Lineup lineup={lineup} at={at} now={now} lens={lens} /> } : {}),
              discography: <Discography discography={detail.discography} />,
              links: (
                <>
                  <PersonalLinks mbid={mbid} name={a.name} />
                  <ExternalLinks detail={detail} />
                </>
              ),
            }}
          />
        </section>

        <div className="mx-auto max-w-[1400px] px-4 py-10 md:px-6 lg:px-8">
          <RelationsTable model={connections} filtered={activeFilterCount(filters) > 0} />
        </div>
        {/* Keyed by the centre: travelling from the list lands in the sky of the next artist (the URL drops `view`). */}
        <ListView
          key={mbid}
          mbid={mbid}
          name={a.name}
          kindLine={[kind, detail.origin].filter(Boolean).join(" · ")}
          genre={{ label: tg(family), colour }}
          lens={lens}
          lensLabel={tl(lens)}
          trail={trail}
          year={at}
          model={connections}
          initialOpen={view === "list"}
          closeHref={currentHref}
        />
      </main>
    </div>
  );
}
