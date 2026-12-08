// Line-up chart model (FR-031): the API's ordered line-up (lineup-order-v1) → swimlane rows. Pure and deterministic; drawing lives in
// components/artist/Lineup.tsx. A bar needs a known start year: memberships without one are listed as "date unknown", never placed on a
// guessed year (RK-17).
import type { components } from "@sonstellation/api-client";
import { yearOf } from "@/lib/format";

type Lineup = components["schemas"]["LineupResponse"];
type Relation = components["schemas"]["RelationDto"];

export interface LineupBar {
  relationId: string;
  from: number;
  /** Last year of the bar: the end year, `now` while still going, or the start year when it ended on an unknown date. */
  to: number;
  stillGoing: boolean;
  /** Ended, but on an unknown date: drawn as a fading stub. */
  endUnknown: boolean;
  role: string | null;
}

export interface LineupRow {
  mbid: string;
  name: string;
  roles: string[];
  bars: LineupBar[];
  /** Memberships of this member without a known start year. */
  undated: Relation[];
}

export interface LineupChart {
  rows: LineupRow[];
  /** Year span of the bars; null when no membership has a known start (table only). */
  span: { first: number; last: number } | null;
}

const year = (value: string | null | undefined): number | null => {
  const y = yearOf(value);
  return y === null ? null : Number(y);
};

export function lineupChart(lineup: Lineup, now: number): LineupChart {
  let first = Number.POSITIVE_INFINITY;
  let last = Number.NEGATIVE_INFINITY;
  const rows = lineup.members.map((m): LineupRow => {
    const bars: LineupBar[] = [];
    const undated: Relation[] = [];
    for (const r of m.memberships) {
      const from = year(r.period.begin);
      if (from === null) {
        undated.push(r);
        continue;
      }
      const end = year(r.period.end);
      const stillGoing = end === null && !r.period.ended;
      const to = end ?? (stillGoing ? Math.max(from, now) : from);
      bars.push({ relationId: r.id, from, to, stillGoing, endUnknown: end === null && r.period.ended, role: r.role ?? null });
      first = Math.min(first, from);
      last = Math.max(last, to);
    }
    const roles = [...new Set(m.memberships.map((r) => r.role).filter((r): r is string => !!r))];
    return { mbid: m.member.mbid.toLowerCase(), name: m.member.name, roles, bars, undated };
  });
  return { rows, span: Number.isFinite(first) ? { first, last } : null };
}

export interface LineupChanges {
  joins: string[];
  leaves: string[];
  /** The same members by MBID (lower case), for the joins/leaves rings in the sky (design 05). */
  joinIds: string[];
  leaveIds: string[];
}

/** Who joins and who leaves in `at` (known start or end year equal to it): the caption under the slider (design 05). */
export function changesIn(chart: LineupChart, at: number): LineupChanges {
  const out: LineupChanges = { joins: [], leaves: [], joinIds: [], leaveIds: [] };
  for (const row of chart.rows) {
    if (row.bars.some((b) => b.from === at)) {
      out.joins.push(row.name);
      out.joinIds.push(row.mbid);
    }
    if (row.bars.some((b) => !b.stillGoing && !b.endUnknown && b.to === at && b.from !== at)) {
      out.leaves.push(row.name);
      out.leaveIds.push(row.mbid);
    }
  }
  return out;
}

export interface LineupEvent {
  year: number;
  joins: number;
  leaves: number;
}

/** Every year in which someone joins or leaves, in year order: the event dots on the time panel's axis (design 05). */
export function lineupEvents(chart: LineupChart): LineupEvent[] {
  const years = new Set<number>();
  for (const row of chart.rows)
    for (const b of row.bars) {
      years.add(b.from);
      if (!b.stillGoing && !b.endUnknown && b.to !== b.from) years.add(b.to);
    }
  return [...years]
    .sort((p, q) => p - q)
    .map((year) => {
      const c = changesIn(chart, year);
      return { year, joins: c.joins.length, leaves: c.leaves.length };
    })
    .filter((e) => e.joins + e.leaves > 0);
}

/** Play through time: the year after `at` (from the first year when none is chosen), or null at the end. */
export function nextPlayYear(at: number | null, first: number, last: number): number | null {
  if (at === null || at >= last) return at === null ? first : null;
  return Math.max(first, at + 1);
}

/** Decade ticks inside a span, e.g. 1968–2023 → 1970, 1980, …, 2020. */
export function decadeTicks(span: { first: number; last: number }): number[] {
  const ticks: number[] = [];
  for (let y = Math.ceil(span.first / 10) * 10; y <= span.last; y += 10) ticks.push(y);
  return ticks;
}
