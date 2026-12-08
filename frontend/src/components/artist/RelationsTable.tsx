import { getTranslations } from "next-intl/server";
import { ConnectionsTable, type ConnectionsModel } from "@/components/artist/ConnectionsTable";
import { confidenceDisplay, formatPeriodYears, licence, sourceName } from "@/lib/format";
import { genreColour } from "@/lib/genre";
import type { KnownRelationType, RelationGroup } from "@/lib/relations";
import { artistHref, trailAfterTravel, type Lens } from "@/state/url-state";

/**
 * The connections of the centre as a translated model (FR-003, FR-042): built once on the server for both the table in the page flow and
 * the list view over the sky (design 06). Each artist name travels there, keeping the trail and lens in the URL (FR-070).
 */
export async function connectionsModel({
  groups,
  hidden,
  centre,
  lens,
  trail,
  dateUnknown = [],
}: {
  groups: RelationGroup[];
  hidden: { type: KnownRelationType | "other"; count: number }[];
  centre: string;
  lens: Lens;
  trail: string[];
  /** FR-030: relations kept under the time slider whose dates cannot prove the year. */
  dateUnknown?: readonly string[];
}): Promise<ConnectionsModel> {
  const t = await getTranslations("relations");
  const tc = await getTranslations("common");
  const tk = await getTranslations("kind");
  const tp = await getTranslations("period");
  const words = { present: tp("present"), unknown: tp("unknown") };
  const undated = new Set(dateUnknown.map((id) => id.toLowerCase()));
  return {
    rowCount: groups.reduce((n, g) => n + g.rows.length, 0),
    labels: {
      artist: t("columnArtist"),
      role: t("columnRole"),
      period: t("columnPeriod"),
      source: t("columnSource"),
      confidence: t("columnConfidence"),
      dateUnknown: t("dateUnknown"),
      termsOfUse: t("termsOfUse"),
      newTab: tc("newTab"),
    },
    groups: groups.map((group) => {
      const more = hidden.find((h) => h.type === group.type)?.count ?? 0;
      return {
        key: group.key,
        type: group.type,
        label: t(`group.${group.key}` as `group.${KnownRelationType}_in`),
        more: more > 0 ? t("moreHidden", { count: more }) : null,
        rows: group.rows.map(({ relation, other }) => {
          const id = other.mbid.toLowerCase();
          const conf = confidenceDisplay(relation.confidence);
          return {
            id: relation.id,
            mbid: id,
            name: other.name,
            kind: tk.has(other.kind as "person") ? tk(other.kind as "person") : tk("other"),
            role: relation.role ?? null,
            period: formatPeriodYears(relation.period, words),
            dateUnknown: undated.has(relation.id.toLowerCase()),
            source: relation.derived ? t("derivedFrom") : (sourceName(relation.source) ?? relation.source),
            licence: licence(relation.license),
            confidence: Number(relation.confidence),
            confidenceLabel: t("confidence.label", { level: t(`confidence.${conf.level}`) }),
            href: artistHref(id, { lens, trail: trailAfterTravel(trail, centre, id) }),
            colour: genreColour(other.genreFamily),
          };
        }),
      };
    }),
  };
}

/**
 * Key relations grouped by type (FR-003): indexable server HTML in the page flow that doubles as the accessible list view without
 * JavaScript (FR-100); with JavaScript the same model also opens over the sky (`ListView`, design 06).
 */
export async function RelationsTable({ model, filtered = false }: { model: ConnectionsModel; filtered?: boolean }) {
  const t = await getTranslations("relations");
  const total = new Set(model.groups.flatMap((g) => g.rows.map((r) => r.mbid))).size;

  return (
    <section id="connections" aria-labelledby="connections-title" className="rounded-panel glass p-6 lg:p-8" tabIndex={-1}>
      <h2 id="connections-title" className="font-display text-[34px] leading-tight text-text-primary">
        {t("title")}
      </h2>
      <p className="mt-1 text-small text-text-secondary">{t("subtitle", { count: total })}</p>
      <p className="mt-1 text-caption text-text-muted">{t("keyboardHint")}</p>
      {model.groups.length === 0 ? (
        <p className="mt-6 text-body text-text-secondary" data-testid="relations-empty">
          {/* FR-021: filters narrow the neighbourhood, so an empty table says so (and the panel above offers to clear them). */}
          {filtered ? t("emptyFiltered") : t("empty")}
        </p>
      ) : (
        <ConnectionsTable model={model} />
      )}
    </section>
  );
}
