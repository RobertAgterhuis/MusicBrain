// Key relations of the centre grouped by type and direction (FR-003, FR-100 list view). Pure display grouping of API data:
// no ranking or filtering beyond "edges that touch the centre", ordered deterministically.
import type { components } from "@sonstellation/api-client";
import { toNumber } from "./format";

type Neighborhood = components["schemas"]["NeighborhoodResponse"];
type ArtistSummary = components["schemas"]["ArtistSummaryDto"];
type Relation = components["schemas"]["RelationDto"];

export const RELATION_ORDER = [
  "member_of",
  "side_project",
  "solo_project",
  "collaboration",
  "featured_on",
  "credit",
  "influenced_by",
  "similar_to",
] as const;
export type KnownRelationType = (typeof RELATION_ORDER)[number];

/** `in`: the edge points at the centre (e.g. a member → the centre group); `out`: the centre is the edge's `from`. */
export type Direction = "in" | "out";

export interface RelationRow {
  relation: Relation;
  other: ArtistSummary;
}

export interface RelationGroup {
  /** Message key suffix, e.g. `member_of_in`. */
  key: string;
  type: KnownRelationType | "other";
  direction: Direction;
  rows: RelationRow[];
}

export function knownType(type: string): KnownRelationType | "other" {
  return (RELATION_ORDER as readonly string[]).includes(type) ? (type as KnownRelationType) : "other";
}

const cmp = (a: string, b: string) => (a < b ? -1 : a > b ? 1 : 0);

export function groupRelations(neighborhood: Neighborhood, centre: string): RelationGroup[] {
  const c = centre.toLowerCase();
  const nodes = new Map(neighborhood.nodes.map((n) => [n.mbid.toLowerCase(), n]));
  const groups = new Map<string, RelationGroup>();
  for (const relation of neighborhood.edges) {
    const from = relation.from.toLowerCase();
    const to = relation.to.toLowerCase();
    if (from !== c && to !== c) continue;
    const direction: Direction = to === c ? "in" : "out";
    const other = nodes.get(direction === "in" ? from : to);
    if (!other || other.mbid.toLowerCase() === c) continue;
    const type = knownType(relation.type);
    const key = `${type}_${direction}`;
    const group = groups.get(key) ?? { key, type, direction, rows: [] };
    group.rows.push({ relation, other });
    groups.set(key, group);
  }
  const typeRank = (t: string) => {
    const i = (RELATION_ORDER as readonly string[]).indexOf(t);
    return i < 0 ? RELATION_ORDER.length : i;
  };
  const result = [...groups.values()].sort(
    (a, b) => typeRank(a.type) - typeRank(b.type) || (a.direction === b.direction ? 0 : a.direction === "in" ? -1 : 1),
  );
  for (const g of result) {
    g.rows.sort(
      (a, b) =>
        cmp(a.relation.period.begin ?? "9999", b.relation.period.begin ?? "9999") ||
        cmp(a.other.name.toLocaleLowerCase("en"), b.other.name.toLocaleLowerCase("en")) ||
        cmp(a.other.mbid, b.other.mbid) ||
        cmp(a.relation.id, b.relation.id),
    );
  }
  return result;
}

/** Hidden counts per relation type ("+N more", FR-013). */
export function hiddenCounts(neighborhood: Neighborhood): { type: KnownRelationType | "other"; count: number }[] {
  return neighborhood.clusters.map((c) => ({ type: knownType(c.relationType), count: toNumber(c.hiddenCount) })).filter((c) => c.count > 0);
}

/** Distinct artists connected to the centre (for the meta line). */
export function connectedCount(groups: readonly RelationGroup[]): number {
  return new Set(groups.flatMap((g) => g.rows.map((r) => r.other.mbid))).size;
}

/**
 * Neighbours for the mobile focus mode (FR-101): every connected artist once, in list-view order (group order, then row order), keeping
 * the first group an artist appears in. Deterministic, so the same URL steps through the same sequence.
 */
export function focusSequence(groups: readonly RelationGroup[]): { row: RelationRow; groupKey: string }[] {
  const seen = new Set<string>();
  const out: { row: RelationRow; groupKey: string }[] = [];
  for (const group of groups) {
    for (const row of group.rows) {
      if (seen.has(row.other.mbid)) continue;
      seen.add(row.other.mbid);
      out.push({ row, groupKey: group.key });
    }
  }
  return out;
}
