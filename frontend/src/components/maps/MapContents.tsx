// FR-091 / FR-100: a map's artists and the sourced relations among them as lists — the accessible alternative to the sky. Server component.
// FR-093 / FR-094: the owner's own links (pink, dotted, apart from the sourced relations), favourites and tags, and a filter on them.
import { getTranslations } from "next-intl/server";
import type { ReactNode } from "react";
import { NoteMarkdown } from "@/components/notes/NoteMarkdown";
import { Link } from "@/i18n/navigation";
import type { ArtistSummary, Relation } from "@/lib/api-server";
import { formatPeriodYears, sourceName } from "@/lib/format";
import { genreColour } from "@/lib/genre";
import { keeps, type MarkFilter } from "@/lib/marks";
import { knownType } from "@/lib/relations";
import { artistHref } from "@/state/url-state";

export async function MapContents({
  artists,
  relations,
  complete,
  notes,
  personalLinks,
  marks,
  filter = null,
  filterHref,
  artistAction,
  stacked = false,
}: {
  artists: readonly ArtistSummary[];
  relations: readonly Relation[];
  complete: boolean;
  /** The map owner's notes on the map's artists (FR-092), shown under each artist, rendered sanitised. */
  notes: readonly { artist: string; body: string }[];
  /** FR-093: the owner's own links among the map's artists (on a shared map too). */
  personalLinks: readonly { from: string; to: string; label: string }[];
  /** FR-094: the owner's favourites and tags (never on a shared map). */
  marks?: { favourites: readonly string[]; tags: readonly { artist: string; names: readonly string[] }[] };
  /** FR-094: show only favourites or one tag in the artist list. */
  filter?: MarkFilter;
  /** The URL of this map with a filter (owner only). */
  filterHref?: (filter: MarkFilter) => string;
  /** The owner's per-artist control (remove); absent on a shared map. */
  artistAction?: (artist: ArtistSummary) => ReactNode;
  /** One column (the map page's side panel, design 08) instead of two. */
  stacked?: boolean;
}) {
  const t = await getTranslations("maps");
  const tc = await getTranslations("common");
  const tr = await getTranslations("relations");
  const tp = await getTranslations("period");
  const names = new Map(artists.map((a) => [a.mbid.toLowerCase(), a.name]));
  const noteOf = new Map(notes.map((n) => [n.artist.toLowerCase(), n.body]));
  const favourites = new Set((marks?.favourites ?? []).map((f) => f.toLowerCase()));
  const tagsOf = new Map((marks?.tags ?? []).map((x) => [x.artist.toLowerCase(), x.names]));
  const allTags = [...new Map([...tagsOf.values()].flat().map((n) => [n.toLowerCase(), n])).values()].sort((a, b) => a.localeCompare(b));
  const shown = artists.filter((a) => keeps(filter, favourites.has(a.mbid.toLowerCase()), tagsOf.get(a.mbid.toLowerCase()) ?? []));
  const options: { key: string; label: string; value: MarkFilter }[] = [
    { key: "all", label: t("filterAll"), value: null },
    ...(favourites.size > 0 ? [{ key: "fav", label: t("filterFavourites"), value: { only: "favourites" as const } }] : []),
    ...allTags.map((tag) => ({ key: `tag:${tag.toLowerCase()}`, label: t("filterTag", { tag }), value: { tag } })),
  ];
  const current = !filter ? "all" : "only" in filter ? "fav" : `tag:${filter.tag.toLowerCase()}`;
  return (
    <div className={`grid gap-8 ${stacked ? "" : "md:grid-cols-2"}`}>
      <section aria-labelledby="map-artists">
        <h2 id="map-artists" className="font-display text-h3 text-text-primary">
          {t("artistsTitle", { count: artists.length })}
        </h2>
        {artists.length === 0 ? <p className="mt-2 text-small text-text-secondary">{t("noArtists")}</p> : null}
        {filterHref && options.length > 1 ? (
          <nav aria-label={t("filterLabel")} className="mt-3 flex flex-wrap items-center gap-2 text-caption" data-testid="map-filter">
            <span className="text-text-muted">{t("filterLabel")}</span>
            {options.map((o) => (
              <Link
                key={o.key}
                href={filterHref(o.value)}
                aria-current={o.key === current ? "true" : undefined}
                className={`rounded-pill border px-2 py-0.5 ${o.key === current ? "border-personal-aurora text-text-primary" : "border-glass-border text-text-secondary hover:text-text-primary"}`}
              >
                {o.label}
              </Link>
            ))}
          </nav>
        ) : null}
        {filter ? (
          <p className="mt-2 text-caption text-text-muted" data-testid="map-filtered">
            {t("filtered", { shown: shown.length, total: artists.length })}
          </p>
        ) : null}
        <ol className="mt-3 flex flex-col gap-1" data-testid="map-artists">
          {shown.map((a) => (
            <li key={a.mbid} className="rounded-card glass px-3 py-2 text-small">
              <div className="flex items-center gap-3">
                <Link
                  href={artistHref(a.mbid.toLowerCase())}
                  className="text-text-primary hover:underline"
                  style={{ color: genreColour(a.genreFamily) }}
                >
                  {a.name}
                </Link>
                {favourites.has(a.mbid.toLowerCase()) ? (
                  <span className="text-personal-aurora" data-testid="map-favourite" title={t("favouriteMark")}>
                    <span aria-hidden="true">★</span>
                    <span className="sr-only">{t("favouriteMark")}</span>
                  </span>
                ) : null}
                <span className="ml-auto" />
                {artistAction ? artistAction(a) : null}
              </div>
              {(tagsOf.get(a.mbid.toLowerCase()) ?? []).length > 0 ? (
                <ul className="mt-1 flex flex-wrap gap-1 text-caption" aria-label={t("tagsOn", { name: a.name })}>
                  {tagsOf.get(a.mbid.toLowerCase())!.map((tag) => (
                    <li key={tag} className="rounded-chip border border-personal-aurora/50 px-1.5 text-text-secondary">
                      #{tag}
                    </li>
                  ))}
                </ul>
              ) : null}
              {noteOf.has(a.mbid.toLowerCase()) ? (
                <div
                  className="mt-2 border-l-2 border-glass-border pl-3"
                  data-testid="map-note"
                  role="note"
                  aria-label={t("noteOn", { name: a.name })}
                >
                  <NoteMarkdown body={noteOf.get(a.mbid.toLowerCase())!} newTabLabel={tc("newTab")} />
                </div>
              ) : null}
            </li>
          ))}
        </ol>
      </section>
      <section aria-labelledby="map-relations">
        <h2 id="map-relations" className="font-display text-h3 text-text-primary">
          {t("relationsTitle", { count: relations.length })}
        </h2>
        {relations.length === 0 ? <p className="mt-2 text-small text-text-secondary">{t("noRelations")}</p> : null}
        {!complete ? (
          <p className="mt-2 text-caption text-text-muted" data-testid="map-relations-incomplete">
            {t("relationsIncomplete")}
          </p>
        ) : null}
        <ul className="mt-3 flex flex-col gap-1" data-testid="map-relations">
          {relations.map((r) => {
            const period = formatPeriodYears(r.period, { present: tp("present"), unknown: tp("unknown") });
            return (
              <li key={r.id} className="rounded-card glass px-3 py-2 text-small text-text-secondary">
                <span className="text-text-primary">{names.get(r.from.toLowerCase()) ?? "?"}</span>
                {" · "}
                {tr(`type.${knownType(r.type)}`)}
                {r.role ? ` (${r.role})` : ""}
                {" · "}
                <span className="text-text-primary">{names.get(r.to.toLowerCase()) ?? "?"}</span>
                <span className="block text-caption text-text-muted tabular">
                  {[period, sourceName(r.source)].filter(Boolean).join(" · ")}
                </span>
              </li>
            );
          })}
        </ul>
        {personalLinks.length > 0 ? (
          <>
            <h3 className="mt-6 eyebrow text-personal-aurora">{marks ? t("yourLinks") : t("sharedLinks")}</h3>
            <ul className="mt-2 flex flex-col gap-1" data-testid="map-personal-links">
              {personalLinks.map((l) => (
                <li
                  key={`${l.from}:${l.to}`}
                  className="rounded-card border border-dotted border-personal-aurora/60 px-3 py-2 text-small text-text-secondary"
                >
                  <span className="text-text-primary">“{l.label}”</span>
                  {" · "}
                  {t("linkBetween", { a: names.get(l.from.toLowerCase()) ?? "?", b: names.get(l.to.toLowerCase()) ?? "?" })}
                </li>
              ))}
            </ul>
          </>
        ) : null}
      </section>
    </div>
  );
}
