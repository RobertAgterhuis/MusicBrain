// Artist page (FR-003, FR-010–FR-015, FR-042, FR-070, FR-100): server-rendered and indexable (name, bio with attribution,
// key relations, sources), then hydrated into the sky. The centre is in the path; lens, trail and time-slider year in the query.
import type { Metadata } from "next";
import { hasLocale } from "next-intl";
import { getTranslations, setRequestLocale } from "next-intl/server";
import { notFound } from "next/navigation";
import { AddToMap } from "@/components/artist/AddToMap";
import { FocusMode, type FocusItem } from "@/components/artist/FocusMode";
import { Discography } from "@/components/artist/Discography";
import { ListenPanel } from "@/components/artist/ListenPanel";
import { FilterPanel } from "@/components/artist/FilterPanel";
import { Lineup } from "@/components/artist/Lineup";
import { RelationsTable } from "@/components/artist/RelationsTable";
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
import { getArtist, getLineup, getNeighborhood, type ArtistDetail, type Neighborhood } from "@/lib/api-server";
import { embedsFor } from "@/lib/embeds";
import { formatPeriodYears, licence, localeTag, sourceName, toNumber } from "@/lib/format";
import { changesIn, lineupChart } from "@/lib/lineup";
import { genreColour, genreFamily } from "@/lib/genre";
import { connectedCount, focusSequence, groupRelations, hiddenCounts, type KnownRelationType } from "@/lib/relations";
import { toSkyGraph } from "@/sky/graph-model";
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
  const { lens, trail: rawTrail, at, surprise, types, genre, country, era } = await loadArtistView(searchParams);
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
  const changes = at !== null && lineup ? changesIn(lineupChart(lineup, now), at) : null;
  const caption =
    at === null
      ? null
      : changes && (changes.joins.length > 0 || changes.leaves.length > 0)
        ? [
            changes.joins.length > 0 ? tt("joins", { names: changes.joins.join(", ") }) : null,
            changes.leaves.length > 0 ? tt("leaves", { names: changes.leaves.join(", ") }) : null,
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

  return (
    <div className="min-h-screen bg-sky-950">
      <SiteHeader href={currentHref} locale={locale}>
        <SearchBox variant="bar" />
        <LensSwitch mbid={mbid} lens={lens} trail={trail} at={at} filters={filters} />
      </SiteHeader>
      <main id="main">
        <TrailRecorder artist={mbid} lens={lens} year={at} />
        <section aria-labelledby="artist-name" className="relative h-[min(74vh,760px)] min-h-[540px] overflow-hidden">
          <PersonalSky graph={graph} seed={seed} lens={lens} trail={trail} centreName={a.name} />
          <div className="pointer-events-none absolute left-6 top-6 max-w-[560px] lg:left-8">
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
              className="pointer-events-auto mt-3 inline-block rounded-pill glass px-3 py-1 text-caption text-text-secondary hover:text-text-primary"
            >
              {ts("skipToConnections")}
            </a>
            <Link
              href={pathHref({ from: mbid })}
              className="pointer-events-auto ml-2 mt-3 inline-block rounded-pill glass px-3 py-1 text-caption text-text-secondary hover:text-text-primary"
              data-testid="path-from-here"
            >
              {tpath("fromHere")}
            </Link>
            <Link
              href={surpriseHref({ from: mbid, lens })}
              prefetch={false}
              title={tsur("buttonHint")}
              className="pointer-events-auto ml-2 mt-3 inline-block rounded-pill glass px-3 py-1 text-caption text-text-secondary hover:text-text-primary"
              data-testid="surprise-me"
            >
              {tsur("button")}
            </Link>
            <div className="block">
              <AddToMap artist={mbid} artistName={a.name} />
            </div>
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
          </div>
          <div className="absolute inset-x-4 bottom-4 md:hidden">
            <FocusMode items={focusItems} centreName={a.name} />
          </div>
          <div className="pointer-events-none absolute bottom-6 left-6 right-6 flex flex-wrap items-end justify-between gap-4 max-md:hidden lg:left-8 lg:right-8">
            <Breadcrumbs crumbs={crumbs} current={a.name} lens={lens} />
            <div className="ml-auto">
              <EdgeLegend />
            </div>
          </div>
        </section>

        <div className="mx-auto max-w-[1400px] px-4 pt-6 md:px-6 lg:px-8">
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
        {range && range.first < range.last ? (
          <div className="mx-auto max-w-[1400px] px-4 pt-6 md:px-6 lg:px-8">
            <TimeSlider
              mbid={mbid}
              lens={lens}
              trail={trail}
              at={at}
              first={range.first}
              last={range.last}
              caption={caption}
              filters={filters}
            />
          </div>
        ) : null}
        {lineup && lineup.members.length > 0 ? (
          <div className="mx-auto max-w-[1400px] px-4 pt-6 md:px-6 lg:px-8">
            <Lineup lineup={lineup} at={at} now={now} lens={lens} />
          </div>
        ) : null}

        <div className="mx-auto grid max-w-[1400px] grid-cols-[minmax(0,1fr)] gap-6 px-4 py-10 md:px-6 lg:grid-cols-[minmax(0,5fr)_minmax(0,8fr)] lg:px-8">
          <div className="flex flex-col gap-6">
            <About detail={detail} />
            <ListenPanel embeds={embedsFor(detail.links)} artistName={a.name} />
            <ArtistMarks mbid={mbid} name={a.name} />
            <NoteEditor kind="artist" target={mbid} label={a.name} />
            <PersonalLinks mbid={mbid} name={a.name} />
            <Discography discography={detail.discography} />
            <Sources detail={detail} />
          </div>
          <RelationsTable
            groups={groups}
            hidden={hidden}
            centre={mbid}
            lens={lens}
            trail={trail}
            dateUnknown={hood.dateUnknownEdges}
            filtered={activeFilterCount(filters) > 0}
          />
        </div>
      </main>
    </div>
  );
}

async function About({ detail }: { detail: ArtistDetail }) {
  const t = await getTranslations("artist");
  const bio = detail.bio;
  const lic = bio ? licence(bio.attribution.license) : null;
  return (
    <section aria-labelledby="about-title" className="rounded-panel glass p-6 lg:p-8">
      <h2 id="about-title" className="eyebrow text-text-muted">
        {t("about")}
      </h2>
      {bio ? (
        <>
          <p
            className="mt-3 text-[17px] leading-relaxed text-text-primary"
            lang={bio.language === "nl" ? "nl-NL" : bio.language === "en" ? "en" : bio.language}
          >
            {bio.text}
          </p>
          <p className="mt-3 text-caption text-text-muted">
            {t("bioAttribution", {
              source: sourceName(bio.attribution.source) ?? bio.attribution.source,
              licence: lic?.label ?? bio.attribution.license,
              revision: bio.revisionId,
            })}
            {bio.attribution.url ? (
              <>
                {" · "}
                <a href={bio.attribution.url} rel="noopener" className="underline hover:text-text-secondary">
                  {t("revisionLink")}
                </a>
              </>
            ) : null}
            {lic ? (
              <>
                {" · "}
                <a href={lic.url} rel="license noopener" className="underline hover:text-text-secondary">
                  {t("licenceLink")}
                </a>
              </>
            ) : null}
          </p>
        </>
      ) : (
        <p className="mt-3 text-body text-text-secondary">{t("noBio")}</p>
      )}
      {detail.genres.length > 0 ? (
        <>
          <h3 className="eyebrow mt-6 text-text-muted">{t("genres")}</h3>
          <ul className="mt-2 flex flex-wrap gap-2">
            {detail.genres.map((g) => (
              <li key={g} className="rounded-chip border border-glass-border px-2 py-0.5 text-caption text-text-secondary">
                {g}
              </li>
            ))}
          </ul>
        </>
      ) : null}
    </section>
  );
}

/** Attribution per fact category (FR-042, NFR-07), exactly as the API's licence policy returns it. */
async function Sources({ detail }: { detail: ArtistDetail }) {
  const t = await getTranslations("artist");
  return (
    <section aria-labelledby="sources-title" className="rounded-panel glass p-6 lg:p-8">
      <h2 id="sources-title" className="eyebrow text-text-muted">
        {t("sources")}
      </h2>
      <p className="mt-2 text-small text-text-secondary">{t("sourcesIntro")}</p>
      <ul className="mt-3 flex flex-col gap-2 text-small">
        {detail.attributions.map((attr) => {
          const lic = licence(attr.license);
          return (
            <li key={`${attr.source}-${attr.license}-${attr.url ?? ""}`} className="text-text-secondary">
              {attr.url ? (
                <a href={attr.url} rel="noopener" className="underline hover:text-text-primary">
                  {attr.text}
                </a>
              ) : (
                attr.text
              )}
              {lic ? (
                <>
                  {" "}
                  <a href={lic.url} rel="license noopener" className="text-caption text-text-muted underline">
                    {lic.label}
                  </a>
                </>
              ) : null}
            </li>
          );
        })}
      </ul>
      {detail.links.length > 0 ? (
        <>
          <h3 className="eyebrow mt-6 text-text-muted">{t("links")}</h3>
          <ul className="mt-2 flex flex-wrap gap-2 text-caption">
            {detail.links.map((l) => (
              <li key={l.url}>
                <a
                  href={l.url}
                  rel="noopener nofollow"
                  className="rounded-chip border border-glass-border px-2 py-0.5 text-text-secondary hover:text-text-primary"
                >
                  {hostOf(l.url)}
                </a>
              </li>
            ))}
          </ul>
        </>
      ) : null}
      <p className="mt-4 text-caption text-text-muted">{t("dataVersion", { version: detail.dataVersion })}</p>
    </section>
  );
}

function hostOf(url: string): string {
  try {
    return new URL(url).hostname.replace(/^www\./, "");
  } catch {
    return url;
  }
}
