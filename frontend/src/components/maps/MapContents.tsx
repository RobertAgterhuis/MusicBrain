// FR-091 / FR-100: a map's artists and the sourced relations among them as lists — the accessible alternative to the sky. Server component.
import { getTranslations } from "next-intl/server";
import type { ReactNode } from "react";
import { NoteMarkdown } from "@/components/notes/NoteMarkdown";
import { Link } from "@/i18n/navigation";
import type { ArtistSummary, Relation } from "@/lib/api-server";
import { formatPeriodYears, sourceName } from "@/lib/format";
import { genreColour } from "@/lib/genre";
import { knownType } from "@/lib/relations";
import { artistHref } from "@/state/url-state";

export async function MapContents({
  artists,
  relations,
  complete,
  notes,
  artistAction,
}: {
  artists: readonly ArtistSummary[];
  relations: readonly Relation[];
  complete: boolean;
  /** The map owner's notes on the map's artists (FR-092), shown under each artist, rendered sanitised. */
  notes: readonly { artist: string; body: string }[];
  /** The owner's per-artist control (remove); absent on a shared map. */
  artistAction?: (artist: ArtistSummary) => ReactNode;
}) {
  const t = await getTranslations("maps");
  const tr = await getTranslations("relations");
  const tp = await getTranslations("period");
  const names = new Map(artists.map((a) => [a.mbid.toLowerCase(), a.name]));
  const noteOf = new Map(notes.map((n) => [n.artist.toLowerCase(), n.body]));
  return (
    <div className="grid gap-8 md:grid-cols-2">
      <section aria-labelledby="map-artists">
        <h2 id="map-artists" className="font-display text-h3 text-text-primary">
          {t("artistsTitle", { count: artists.length })}
        </h2>
        {artists.length === 0 ? <p className="mt-2 text-small text-text-secondary">{t("noArtists")}</p> : null}
        <ol className="mt-3 flex flex-col gap-1" data-testid="map-artists">
          {artists.map((a) => (
            <li key={a.mbid} className="rounded-card glass px-3 py-2 text-small">
              <div className="flex items-center justify-between gap-3">
                <Link
                  href={artistHref(a.mbid.toLowerCase())}
                  className="text-text-primary hover:underline"
                  style={{ color: genreColour(a.genreFamily) }}
                >
                  {a.name}
                </Link>
                {artistAction ? artistAction(a) : null}
              </div>
              {noteOf.has(a.mbid.toLowerCase()) ? (
                <div
                  className="mt-2 border-l-2 border-glass-border pl-3"
                  data-testid="map-note"
                  role="note"
                  aria-label={t("noteOn", { name: a.name })}
                >
                  <NoteMarkdown body={noteOf.get(a.mbid.toLowerCase())!} />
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
      </section>
    </div>
  );
}
