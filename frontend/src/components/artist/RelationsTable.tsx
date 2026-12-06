import { getTranslations } from "next-intl/server";
import { ArrowKeyList } from "@/components/ArrowKeyList";
import { Dots } from "@/components/Dots";
import { Link } from "@/i18n/navigation";
import { confidenceDisplay, formatPeriodYears, licence, sourceName } from "@/lib/format";
import { genreColour } from "@/lib/genre";
import type { KnownRelationType, RelationGroup } from "@/lib/relations";
import { artistHref, trailAfterTravel, type Lens } from "@/state/url-state";

/**
 * Key relations grouped by type (FR-003): indexable server HTML that doubles as the accessible list view (FR-100, screen 06).
 * Each artist name is a link that travels there, keeping the trail and lens in the URL (FR-070).
 */
export async function RelationsTable({
  groups,
  hidden,
  centre,
  lens,
  trail,
  dateUnknown = [],
  filtered = false,
}: {
  groups: RelationGroup[];
  hidden: { type: KnownRelationType | "other"; count: number }[];
  centre: string;
  lens: Lens;
  trail: string[];
  /** FR-030: relations kept under the time slider whose dates cannot prove the year. */
  dateUnknown?: readonly string[];
  /** FR-021: filters narrow the neighbourhood, so an empty table says so (and the panel above offers to clear them). */
  filtered?: boolean;
}) {
  const t = await getTranslations("relations");
  const tk = await getTranslations("kind");
  const tp = await getTranslations("period");
  const words = { present: tp("present"), unknown: tp("unknown") };
  const undated = new Set(dateUnknown.map((id) => id.toLowerCase()));
  const total = new Set(groups.flatMap((g) => g.rows.map((r) => r.other.mbid))).size;

  return (
    <section id="connections" aria-labelledby="connections-title" className="rounded-panel glass p-6 lg:p-8" tabIndex={-1}>
      <h2 id="connections-title" className="font-display text-[34px] leading-tight text-text-primary">
        {t("title")}
      </h2>
      <p className="mt-1 text-small text-text-secondary">{t("subtitle", { count: total })}</p>
      <p className="mt-1 text-caption text-text-muted">{t("keyboardHint")}</p>
      {groups.length === 0 ? (
        <p className="mt-6 text-body text-text-secondary" data-testid="relations-empty">
          {filtered ? t("emptyFiltered") : t("empty")}
        </p>
      ) : (
        <ArrowKeyList className="relative mt-6 overflow-x-auto">
          <table className="w-full min-w-[640px] border-collapse text-left text-small">
            <thead>
              <tr className="eyebrow text-text-muted">
                <th scope="col" className="py-2 pr-4 font-semibold">
                  {t("columnArtist")}
                </th>
                <th scope="col" className="py-2 pr-4 font-semibold">
                  {t("columnRole")}
                </th>
                <th scope="col" className="py-2 pr-4 font-semibold">
                  {t("columnPeriod")}
                </th>
                <th scope="col" className="py-2 pr-4 font-semibold">
                  {t("columnSource")}
                </th>
                <th scope="col" className="py-2 font-semibold">
                  {t("columnConfidence")}
                </th>
              </tr>
            </thead>
            {groups.map((group) => {
              const more = hidden.find((h) => h.type === group.type)?.count ?? 0;
              return (
                <tbody key={group.key} data-group={group.key} className="border-t border-glass-border">
                  <tr>
                    <th scope="colgroup" colSpan={5} className="pb-2 pt-5 text-body font-semibold text-text-primary">
                      {t(`group.${group.key}` as `group.${KnownRelationType}_in`)}{" "}
                      <span className="font-normal text-text-muted tabular">· {group.rows.length}</span>
                    </th>
                  </tr>
                  {group.rows.map(({ relation, other }) => {
                    const id = other.mbid.toLowerCase();
                    const conf = confidenceDisplay(relation.confidence);
                    const lic = licence(relation.license);
                    return (
                      <tr key={relation.id} className="align-top hover:bg-white/[0.03]">
                        <td className="py-2 pr-4">
                          <span className="flex items-center gap-2">
                            <span
                              aria-hidden="true"
                              className="size-2 shrink-0 rounded-full"
                              style={{ background: genreColour(other.genreFamily) }}
                            />
                            <Link
                              data-row-link
                              href={artistHref(id, { lens, trail: trailAfterTravel(trail, centre, id) })}
                              className="rounded font-medium text-text-primary hover:text-accent-starlight"
                            >
                              {other.name}
                            </Link>
                            <span className="text-caption text-text-muted">
                              {tk.has(other.kind as "person") ? tk(other.kind as "person") : tk("other")}
                            </span>
                          </span>
                        </td>
                        <td className="py-2 pr-4 text-text-secondary">{relation.role ?? "—"}</td>
                        <td className="py-2 pr-4 text-text-secondary tabular">
                          {formatPeriodYears(relation.period, words) || "—"}
                          {undated.has(relation.id.toLowerCase()) ? (
                            <span
                              className="ml-2 rounded-chip border border-glass-border px-1.5 py-0.5 text-caption text-text-muted"
                              data-date-unknown=""
                            >
                              {t("dateUnknown")}
                            </span>
                          ) : null}
                        </td>
                        <td className="py-2 pr-4 text-caption text-text-muted">
                          {relation.derived ? t("derivedFrom") : (sourceName(relation.source) ?? relation.source)} ·{" "}
                          {lic ? (
                            <a href={lic.url} rel="license noopener" className="underline hover:text-text-secondary">
                              {lic.label}
                            </a>
                          ) : (
                            t("termsOfUse")
                          )}
                        </td>
                        <td className="py-2">
                          <Dots value={Number(relation.confidence)} />
                          <span className="sr-only">{t("confidence.label", { level: t(`confidence.${conf.level}`) })}</span>
                        </td>
                      </tr>
                    );
                  })}
                  {more > 0 ? (
                    <tr>
                      <td colSpan={5} className="py-2 text-caption text-text-muted tabular">
                        {t("moreHidden", { count: more })}
                      </td>
                    </tr>
                  ) : null}
                </tbody>
              );
            })}
          </table>
        </ArrowKeyList>
      )}
    </section>
  );
}
