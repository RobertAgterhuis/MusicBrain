// Slice 4.0h (design 06, FR-100, FR-070): the list view over the dimmed sky. Pure rules shared by the header button, the dialog and tests.
import { fnv1a } from "@/sky/prng";

/** Window event: open the list view; `detail.returnFocus` is the element to focus again when it closes (the trigger). */
export const LIST_VIEW_OPEN = "sonstellation:list-view-open";
export interface ListViewOpenDetail {
  returnFocus?: HTMLElement | null;
}

/** The query with `view=list` added last (open) or removed (closed); every other parameter keeps its place. "" when nothing is left. */
export function withListView(search: string, open: boolean): string {
  const params = new URLSearchParams(search);
  params.delete("view");
  if (open) params.append("view", "list");
  const s = params.toString();
  return s ? `?${s}` : "";
}

export interface ShortcutEvent {
  key: string;
  ctrlKey: boolean;
  metaKey: boolean;
  altKey: boolean;
  /** A held key repeats; only the first press toggles (review of 4.0h: holding L made the dialog flicker). */
  repeat?: boolean;
  target: { tagName?: string; isContentEditable?: boolean; getAttribute?: (name: string) => string | null } | null;
}

const TYPING = new Set(["INPUT", "TEXTAREA", "SELECT"]);
/** Custom text fields (ARIA) count as typing too. */
const TYPING_ROLES = new Set(["textbox", "combobox", "searchbox", "spinbutton"]);

/** The `L` shortcut opens and closes the list view — never while typing in a field and never with a modifier (browser shortcuts). */
export function togglesListView(e: ShortcutEvent): boolean {
  if (e.key !== "l" && e.key !== "L") return false;
  if (e.ctrlKey || e.metaKey || e.altKey || e.repeat) return false;
  const t = e.target;
  if (t && (TYPING.has((t.tagName ?? "").toUpperCase()) || t.isContentEditable)) return false;
  if (t && TYPING_ROLES.has(t.getAttribute?.("role") ?? "")) return false;
  return true;
}

/** A SHOW chip switched: on adds the group back in `all`'s order; off removes it, except the last one shown (a list is never empty). */
export function toggleGroup(shown: readonly string[], key: string, all: readonly string[]): string[] {
  if (shown.includes(key)) return shown.length === 1 ? [...shown] : shown.filter((k) => k !== key);
  return all.filter((k) => k === key || shown.includes(k));
}

/** The groups the chips leave visible; a choice that names no existing group (the groups changed) shows them all. */
export function shownGroups<G extends { key: string }>(groups: readonly G[], shown: readonly string[]): G[] {
  const picked = groups.filter((g) => shown.includes(g.key));
  return picked.length > 0 ? picked : [...groups];
}

/**
 * Ring radius per relation type, as a fraction of the mini map's radius: the same rings as the sky (`RING_BY_TYPE` in
 * `src/sky/layout.ts`, sky-layout-v2), plus the visitor's own links on the outermost ring. Kept here so the mini map never loads the layout.
 */
export const MINI_MAP_RING: Readonly<Record<string, number>> = {
  member_of: 0.48,
  side_project: 0.72,
  solo_project: 0.68,
  collaboration: 0.82,
  featured_on: 0.86,
  credit: 0.88,
  influenced_by: 0.92,
  similar_to: 0.96,
  personal: 1,
};
const RING_DEFAULT = 0.9;
/** Leaves room for the dot and its glow at the edge. */
const MARGIN = 0.9;

export interface MiniMapPoint {
  mbid: string;
  x: number;
  y: number;
  colour: string;
}

/**
 * Decorative mini map (design 06): each artist once (its first group), on its type's ring, at an angle from its id alone — cheap and
 * deterministic, no force layout on the main thread; an artist keeps its place when the chips hide other groups.
 */
export function miniMapPoints(nodes: readonly { mbid: string; type: string; colour: string }[], size: number): MiniMapPoint[] {
  const half = size / 2;
  const seen = new Set<string>();
  const out: MiniMapPoint[] = [];
  for (const n of nodes) {
    const id = n.mbid.toLowerCase();
    if (seen.has(id)) continue;
    seen.add(id);
    const angle = (fnv1a(id) / 4294967296) * Math.PI * 2;
    const r = (MINI_MAP_RING[n.type] ?? RING_DEFAULT) * half * MARGIN;
    out.push({ mbid: n.mbid, x: half + r * Math.cos(angle), y: half + r * Math.sin(angle), colour: n.colour });
  }
  return out;
}
