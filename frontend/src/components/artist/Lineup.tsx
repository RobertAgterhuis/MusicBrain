// Line-up through the years (FR-031, design 05): a swimlane chart of the members, with a table that says the same thing for screen readers
// and keyboard users (WCAG 1.1.1; brief FR-100). Bars need a known start year; memberships without one are listed as "date unknown".
// Source: MusicBrainz, CC0 (FR-042).
import { getTranslations } from "next-intl/server";
import { Link } from "@/i18n/navigation";
import type { LineupResponse } from "@/lib/api-server";
import { formatPeriodYears } from "@/lib/format";
import { decadeTicks, lineupChart } from "@/lib/lineup";
import { artistHref, type Lens } from "@/state/url-state";

const ROW = 22;
const LABEL = 210;
const WIDTH = 1000;
const AXIS = 28;

export async function Lineup({ lineup, at, now, lens }: { lineup: LineupResponse; at: number | null; now: number; lens: Lens }) {
  const t = await getTranslations("lineup");
  const tp = await getTranslations("period");
  const words = { present: tp("present"), unknown: tp("unknown") };
  const chart = lineupChart(lineup, now);
  if (chart.rows.length === 0) return null;

  const span = chart.span;
  const plot = WIDTH - LABEL - 12;
  const x = (y: number) => (span ? LABEL + ((y - span.first) / Math.max(1, span.last + 1 - span.first)) * plot : LABEL);
  const height = AXIS + chart.rows.length * ROW + 8;
  const undatedCount = chart.rows.reduce((n, r) => n + r.undated.length, 0);

  return (
    <section aria-labelledby="lineup-title" className="rounded-panel glass p-6 lg:p-8" data-testid="lineup">
      <h2 id="lineup-title" className="eyebrow text-text-muted">
        {t("title")}
      </h2>
      {span ? (
        <svg
          role="img"
          aria-labelledby="lineup-svg-title"
          viewBox={`0 0 ${WIDTH} ${height}`}
          className="mt-4 w-full"
          data-testid="lineup-chart"
          data-first={span.first}
          data-last={span.last}
        >
          <title id="lineup-svg-title">{t("chartTitle", { first: span.first, last: span.last, count: chart.rows.length })}</title>
          {decadeTicks(span).map((y) => (
            <g key={y}>
              <line x1={x(y)} x2={x(y)} y1={AXIS - 6} y2={height} stroke="currentColor" className="text-glass-border" strokeWidth="1" />
              <text x={x(y)} y={AXIS - 12} textAnchor="middle" className="fill-text-muted text-[12px] tabular">
                {y}
              </text>
            </g>
          ))}
          {chart.rows.map((row, i) => {
            const cy = AXIS + i * ROW + ROW / 2;
            return (
              <g key={row.mbid}>
                <text x={0} y={cy + 4} className="fill-text-secondary text-[13px]">
                  {row.name.length > 26 ? `${row.name.slice(0, 25)}…` : row.name}
                </text>
                {row.bars.map((b) => (
                  <rect
                    key={b.relationId}
                    x={x(b.from)}
                    y={cy - 4}
                    width={Math.max(4, x(b.to + 1) - x(b.from))}
                    height={8}
                    rx={4}
                    className={b.endUnknown ? "fill-text-muted" : "fill-text-secondary"}
                    opacity={b.endUnknown ? 0.45 : 0.85}
                  />
                ))}
                {row.bars.length === 0 ? (
                  <text x={LABEL} y={cy + 4} className="fill-text-muted text-[12px] italic">
                    {t("dateUnknown")}
                  </text>
                ) : null}
              </g>
            );
          })}
          {at !== null && at >= span.first && at <= span.last ? (
            <line x1={x(at) + 1} x2={x(at) + 1} y1={AXIS - 6} y2={height} stroke="#F5C56B" strokeWidth="2" data-testid="lineup-marker" />
          ) : null}
        </svg>
      ) : (
        <p className="mt-3 text-body text-text-secondary">{t("noDates")}</p>
      )}
      {undatedCount > 0 ? <p className="mt-2 text-caption text-text-muted">{t("undatedNote", { count: undatedCount })}</p> : null}

      <details className="mt-4">
        <summary className="cursor-pointer text-small text-text-secondary hover:text-text-primary">{t("asTable")}</summary>
        <table className="mt-3 w-full text-left text-small" data-testid="lineup-table">
          <caption className="sr-only">{t("title")}</caption>
          <thead className="text-caption text-text-muted">
            <tr>
              <th scope="col" className="py-1 pr-4 font-normal">
                {t("member")}
              </th>
              <th scope="col" className="py-1 pr-4 font-normal">
                {t("role")}
              </th>
              <th scope="col" className="py-1 font-normal">
                {t("period")}
              </th>
            </tr>
          </thead>
          <tbody>
            {lineup.members.flatMap((m) =>
              m.memberships.map((r, j) => (
                <tr key={r.id} className="border-t border-glass-border">
                  {j === 0 ? (
                    <th scope="rowgroup" rowSpan={m.memberships.length} className="py-2 pr-4 align-top font-normal">
                      <Link href={artistHref(m.member.mbid.toLowerCase(), { lens })} className="text-text-primary hover:underline">
                        {m.member.name}
                      </Link>
                    </th>
                  ) : null}
                  <td className="py-2 pr-4 text-text-secondary">{r.role ?? "—"}</td>
                  <td className="py-2 text-text-secondary tabular">{formatPeriodYears(r.period, words) || t("dateUnknown")}</td>
                </tr>
              )),
            )}
          </tbody>
        </table>
      </details>
      <p className="mt-4 text-caption text-text-muted">{t("source")}</p>
    </section>
  );
}

const STRIP_ROW = 14;
const STRIP_LABEL = 290;

/**
 * The compact line-up of the time panel (design 05): one thin bar per membership, members active in `at` in full white, the year as a
 * gold line. Decorative next to the panel's caption and the Line-up tab's table, which say the same in text.
 */
export async function LineupStrip({ lineup, at, now }: { lineup: LineupResponse; at: number; now: number }) {
  const t = await getTranslations("lineup");
  const chart = lineupChart(lineup, now);
  const span = chart.span;
  if (!span) return null;
  const rows = chart.rows.filter((r) => r.bars.length > 0);
  const plot = WIDTH - STRIP_LABEL - 8;
  const x = (y: number) => STRIP_LABEL + ((y - span.first) / Math.max(1, span.last + 1 - span.first)) * plot;
  const height = rows.length * STRIP_ROW + 4;
  const active = (row: (typeof rows)[number]) => row.bars.some((b) => b.from <= at && at <= b.to);
  return (
    <svg
      role="img"
      aria-label={t("stripTitle", { year: at })}
      viewBox={`0 0 ${WIDTH} ${height}`}
      className="w-full"
      data-testid="lineup-strip"
    >
      {rows.map((row, i) => {
        const cy = i * STRIP_ROW + STRIP_ROW / 2 + 2;
        const on = active(row);
        return (
          <g key={row.mbid} data-active={on}>
            <text x={0} y={cy + 4} className={`text-[11px] ${on ? "fill-text-primary" : "fill-text-muted"}`}>
              {row.name.length > 24 ? `${row.name.slice(0, 23)}…` : row.name}
              {row.roles[0] ? (
                <tspan className="fill-text-muted"> · {shortRole(row.roles[0], 34 - Math.min(24, row.name.length))}</tspan>
              ) : null}
            </text>
            {row.bars.map((b) => (
              <rect
                key={b.relationId}
                x={x(b.from)}
                y={cy - 2.5}
                width={Math.max(4, x(b.to + 1) - x(b.from))}
                height={5}
                rx={2.5}
                className={on ? "fill-text-primary" : "fill-text-muted"}
                opacity={b.endUnknown ? 0.35 : on ? 0.85 : 0.5}
              />
            ))}
          </g>
        );
      })}
      {at >= span.first && at <= span.last ? (
        <line x1={x(at) + 1} x2={x(at) + 1} y1={0} y2={height} stroke="#F5C56B" strokeWidth="2" />
      ) : null}
    </svg>
  );
}

/** The first role, cut to what fits next to the name in the strip (the Line-up tab lists every role). */
function shortRole(role: string, room: number): string {
  const first = role.split(/[,(]/)[0]!.trim();
  return first.length > room ? `${first.slice(0, Math.max(1, room - 1))}…` : first;
}
