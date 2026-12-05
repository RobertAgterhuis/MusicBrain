// Shareable view state (FR-070, ADR 0005 §5): the URL is the single source of truth. The centre artist lives in the path
// (/[locale]/artist/{mbid}); the lens, the breadcrumb trail and the time-slider year live in the query. Pure functions of the URL: same
// URL → same view.
import { createLoader, createParser, createSerializer, parseAsStringLiteral } from "nuqs/server";
import { fnv1a } from "@/sky/prng";

export const LENSES = ["people", "sound", "credits"] as const;
export type Lens = (typeof LENSES)[number];
export const DEFAULT_LENS: Lens = "people";

/** Breadcrumbs kept in the URL (FR-015); older hops fall off so shared URLs stay short. */
export const MAX_TRAIL = 8;

const MBID_RE = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/;

/** A MusicBrainz id in canonical form (lower-case UUID), or null when the input is not one. */
export function normaliseMbid(value: string | null | undefined): string | null {
  if (typeof value !== "string") return null;
  const v = value.trim().toLowerCase();
  return MBID_RE.test(v) ? v : null;
}

function dedupeKeepLast(ids: readonly string[]): string[] {
  const out: string[] = [];
  for (const id of ids) {
    const at = out.indexOf(id);
    if (at >= 0) out.splice(at, 1);
    out.push(id);
  }
  return out;
}

/** Comma-separated MBIDs, oldest first. Invalid entries are dropped; duplicates keep their latest position. */
export const parseAsTrail = createParser<string[]>({
  parse: (value) => {
    const ids = value
      .split(",")
      .map((s) => normaliseMbid(s))
      .filter((s): s is string => s !== null);
    return dedupeKeepLast(ids).slice(-MAX_TRAIL);
  },
  serialize: (ids) => ids.join(","),
  eq: (a, b) => a.length === b.length && a.every((v, i) => v === b[i]),
});

/** The API's accepted range for `at` (FR-030). */
export const MIN_YEAR = 1000;
export const MAX_YEAR = 2100;

/** A year for the time slider (FR-030): digits only, inside the API's range; anything else means "all years". */
export const parseAsYear = createParser<number>({
  parse: (value) => {
    if (!/^\d{4}$/.test(value)) return null;
    const year = Number(value);
    return year >= MIN_YEAR && year <= MAX_YEAR ? year : null;
  },
  serialize: (year) => String(year),
});

export const artistViewParsers = {
  lens: parseAsStringLiteral(LENSES).withDefault(DEFAULT_LENS),
  trail: parseAsTrail.withDefault([]),
  at: parseAsYear,
};

export interface ArtistViewState {
  lens: Lens;
  trail: string[];
  /** The time-slider year, or null for all years. */
  at: number | null;
}

/** Reads the view state from a URL, URLSearchParams or Next's `searchParams` record. */
export const loadArtistView = createLoader(artistViewParsers);

const serialize = createSerializer(artistViewParsers, { clearOnDefault: true });

/**
 * Locale-less href of an artist page (pass it to next-intl's Link/router, which adds the locale). The year is kept only when given:
 * switching the lens keeps it, travelling to another artist does not (their years differ; Claude's choice, slice 2.5).
 */
export function artistHref(mbid: string, state: Partial<ArtistViewState> = {}): string {
  const trail = state.trail && state.trail.length > 0 ? state.trail.slice(-MAX_TRAIL) : null;
  return serialize(`/artist/${mbid}`, { lens: state.lens ?? null, trail, at: state.at ?? null });
}

/**
 * The trail after travelling from `centre` to `target` (FR-010, FR-015): the old centre is appended; travelling back to an artist
 * already on the trail cuts the trail at that point, so the breadcrumbs never loop.
 */
export function trailAfterTravel(trail: readonly string[], centre: string, target: string): string[] {
  const back = trail.indexOf(target);
  if (back >= 0) return trail.slice(0, back);
  return dedupeKeepLast([...trail.filter((id) => id !== target), centre]).slice(-MAX_TRAIL);
}

/** The trail that leads to breadcrumb `index` (the crumbs before it). */
export function trailBefore(trail: readonly string[], index: number): string[] {
  return trail.slice(0, Math.max(0, index));
}

/** Layout seed (ADR 0005 §3, NFR-02): a function of the centre, the lens and the data version — never of time or randomness. */
export function layoutSeed(centre: string, lens: Lens, dataVersion: string): number {
  return fnv1a(`${centre}|${lens}|${dataVersion}`);
}

// ---- Paths (FR-050, FR-070): /path?from={mbid}&to={mbid}&via=member_of,credit — same URL → same route (the API is deterministic).

/** Relation types a path may travel over, in the order the "travel via" chips show them (wire names, D-14). */
export const PATH_TYPES = [
  "member_of",
  "side_project",
  "solo_project",
  "collaboration",
  "featured_on",
  "credit",
  "influenced_by",
  "similar_to",
] as const;
export type PathType = (typeof PATH_TYPES)[number];

const parseAsMbid = createParser<string>({
  parse: (value) => normaliseMbid(value),
  serialize: (value) => value,
});

/** Comma-separated relation types; unknown names dropped, duplicates removed, kept in PATH_TYPES order (one URL per selection). */
export const parseAsPathTypes = createParser<PathType[]>({
  parse: (value) => {
    const wanted = new Set(value.split(",").map((s) => s.trim()));
    const types = PATH_TYPES.filter((t) => wanted.has(t));
    return types.length > 0 ? types : null;
  },
  serialize: (types) => types.join(","),
  eq: (a, b) => a.length === b.length && a.every((v, i) => v === b[i]),
});

export const pathViewParsers = {
  from: parseAsMbid,
  to: parseAsMbid,
  via: parseAsPathTypes.withDefault([...PATH_TYPES]),
};

export interface PathViewState {
  from: string | null;
  to: string | null;
  via: PathType[];
}

export const loadPathView = createLoader(pathViewParsers);

const serializePath = createSerializer(pathViewParsers, { clearOnDefault: true });

/** Locale-less href of the path page. All types = no `via` parameter. */
export function pathHref(state: Partial<PathViewState>): string {
  const via =
    state.via && state.via.length > 0 && state.via.length < PATH_TYPES.length ? PATH_TYPES.filter((t) => state.via!.includes(t)) : null;
  return serializePath("/path", { from: state.from ?? null, to: state.to ?? null, via });
}

/** The selection with `type` switched on or off; the last type cannot be switched off (a path needs at least one). */
export function toggleVia(via: readonly PathType[], type: PathType): PathType[] {
  if (via.includes(type)) return via.length === 1 ? [...via] : via.filter((t) => t !== type);
  return PATH_TYPES.filter((t) => t === type || via.includes(t));
}
