// Shareable view state (FR-070, ADR 0005 §5): the URL is the single source of truth. The centre artist lives in the path
// (/[locale]/artist/{mbid}); the lens, the breadcrumb trail and the time-slider year live in the query. Pure functions of the URL: same
// URL → same view.
import { createLoader, createParser, createSerializer, parseAsBoolean, parseAsStringLiteral } from "nuqs/server";
import { GENRE_FAMILIES, type GenreFamily } from "@/lib/genre";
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

/** A comma-separated subset of a fixed list, kept in the list's order (one URL per selection); unknown names dropped; empty = no filter. */
function parseAsSubset<T extends string>(all: readonly T[]) {
  return createParser<T[]>({
    parse: (value) => {
      const wanted = new Set(value.split(",").map((s) => s.trim()));
      const picked = all.filter((v) => wanted.has(v));
      return picked.length > 0 ? picked : null;
    },
    serialize: (values) => all.filter((v) => values.includes(v)).join(","),
    eq: (a, b) => a.length === b.length && a.every((v, i) => v === b[i]),
  });
}

export const MAX_COUNTRIES = 10;

/** FR-021: ISO 3166-1 alpha-2 codes, upper case, sorted, at most MAX_COUNTRIES. */
export const parseAsCountries = createParser<string[]>({
  parse: (value) => {
    const codes = [...new Set(value.split(",").map((s) => s.trim().toUpperCase()))].filter((c) => /^[A-Z]{2}$/.test(c)).sort();
    return codes.length > 0 ? codes.slice(0, MAX_COUNTRIES) : null;
  },
  serialize: (codes) => [...codes].sort().join(","),
  eq: (a, b) => a.length === b.length && a.every((v, i) => v === b[i]),
});

export interface Era {
  from: number;
  to: number;
}

/** FR-021: "1960-1979" — two years inside the API's range, the first not after the second. */
export const parseAsEra = createParser<Era>({
  parse: (value) => {
    const m = /^(\d{4})-(\d{4})$/.exec(value);
    if (!m) return null;
    const from = Number(m[1]);
    const to = Number(m[2]);
    return from >= MIN_YEAR && to <= MAX_YEAR && from <= to ? { from, to } : null;
  },
  serialize: (era) => `${era.from}-${era.to}`,
  eq: (a, b) => a.from === b.from && a.to === b.to,
});

/** Relation types a neighbourhood can be narrowed to (wire names, D-14). */
export const RELATION_TYPES = [
  "member_of",
  "side_project",
  "solo_project",
  "collaboration",
  "featured_on",
  "credit",
  "influenced_by",
  "similar_to",
] as const;
export type RelationType = (typeof RELATION_TYPES)[number];

/** Largest surprise seed (FR-060): 2^53 − 1, the largest integer a JavaScript number holds exactly; the API refuses more. */
export const MAX_SEED = Number.MAX_SAFE_INTEGER;

/** A surprise seed: digits only, 0 … 2^53 − 1, no leading zeros (one spelling per seed, so one URL per jump). */
export const parseAsSeed = createParser<number>({
  parse: (value) => {
    if (!/^(0|[1-9]\d{0,15})$/.test(value)) return null;
    const seed = Number(value);
    return seed <= MAX_SEED ? seed : null;
  },
  serialize: (seed) => String(seed),
});

/** A fresh surprise seed from the platform's cryptographic random source (the only randomness; everything after it is deterministic). */
export function randomSeed(): number {
  const [hi, lo] = crypto.getRandomValues(new Uint32Array(2));
  return (hi! & 0x1fffff) * 0x1_0000_0000 + lo!;
}

/** FR-100 (design 06): the list view over the sky; absent = the sky. Last in the query, so it never reorders the other parameters. */
export const ARTIST_VIEWS = ["list"] as const;
export type ArtistView = (typeof ARTIST_VIEWS)[number];

export const artistViewParsers = {
  lens: parseAsStringLiteral(LENSES).withDefault(DEFAULT_LENS),
  trail: parseAsTrail.withDefault([]),
  at: parseAsYear,
  surprise: parseAsSeed,
  types: parseAsSubset(RELATION_TYPES),
  genre: parseAsSubset(GENRE_FAMILIES),
  country: parseAsCountries,
  era: parseAsEra,
  view: parseAsStringLiteral(ARTIST_VIEWS),
};

/** FR-021 neighbour filters; null = not filtered. */
export interface ArtistFilters {
  /** Relation types; null = the lens default. */
  types: RelationType[] | null;
  genre: GenreFamily[] | null;
  country: string[] | null;
  era: Era | null;
}

export interface ArtistViewState extends ArtistFilters {
  lens: Lens;
  trail: string[];
  /** The time-slider year, or null for all years. */
  at: number | null;
  /** FR-060: the seed of the surprise jump that led here (the jump started at the last trail entry), or null. */
  surprise: number | null;
  /** FR-100: "list" when the list view is open over the sky, or null. */
  view: ArtistView | null;
}

export const NO_FILTERS: ArtistFilters = { types: null, genre: null, country: null, era: null };

export function activeFilterCount(f: ArtistFilters): number {
  return (f.types ? 1 : 0) + (f.genre?.length ?? 0) + (f.country?.length ?? 0) + (f.era ? 1 : 0);
}

/** Reads the view state from a URL, URLSearchParams or Next's `searchParams` record. */
export const loadArtistView = createLoader(artistViewParsers);

const serialize = createSerializer(artistViewParsers, { clearOnDefault: true });

/**
 * Locale-less href of an artist page (pass it to next-intl's Link/router, which adds the locale). The year and the filters are kept only
 * when given: switching the lens keeps the year and the neighbour filters (not the types, which belong to a lens); travelling to another
 * artist keeps neither (their years and neighbours differ; Claude's choices, slices 2.5 and 2.6).
 */
export function artistHref(mbid: string, state: Partial<ArtistViewState> = {}): string {
  const trail = state.trail && state.trail.length > 0 ? state.trail.slice(-MAX_TRAIL) : null;
  const list = <T>(v: T[] | null | undefined) => (v && v.length > 0 ? v : null);
  return serialize(`/artist/${mbid}`, {
    lens: state.lens ?? null,
    trail,
    at: state.at ?? null,
    surprise: state.surprise ?? null,
    types: list(state.types),
    genre: list(state.genre),
    country: list(state.country),
    era: state.era ?? null,
    view: state.view ?? null,
  });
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

/** The API returns the chosen route and at most three more of the same length (rule path-alternatives-v1). */
export const MAX_PATH_ROUTES = 4;

/** Which of the returned routes is shown, 1-based; anything but a plain 1 … MAX_PATH_ROUTES falls back to the default (route 1). */
export const parseAsRoute = createParser<number>({
  parse: (value) => {
    if (!/^[1-9][0-9]?$/.test(value)) return null;
    const n = Number(value);
    return n <= MAX_PATH_ROUTES ? n : null;
  },
  serialize: (n) => String(n),
});

export const pathViewParsers = {
  from: parseAsMbid,
  to: parseAsMbid,
  via: parseAsPathTypes.withDefault([...PATH_TYPES]),
  /** D-33 (path-rule-v2): Discogs writer credits are left out of a route unless `writers=true`. */
  writers: parseAsBoolean.withDefault(false),
  /** Design 04: which route of equal length is drawn and listed; 1 (the chosen route) is left out of the URL. */
  route: parseAsRoute.withDefault(1),
};

export interface PathViewState {
  from: string | null;
  to: string | null;
  via: PathType[];
  writers: boolean;
  route: number;
}

export const loadPathView = createLoader(pathViewParsers);

const serializePath = createSerializer(pathViewParsers, { clearOnDefault: true });

/**
 * Locale-less href of the path page. All types = no `via` parameter; route 1 = no `route` parameter. Parameters in a fixed order
 * (from, to, via, writers, route), so one view has one URL. A different start, destination or selection is a different set of
 * routes: callers pass `route: 1` (or leave it out) when they change any of those.
 */
export function pathHref(state: Partial<PathViewState>): string {
  const via =
    state.via && state.via.length > 0 && state.via.length < PATH_TYPES.length ? PATH_TYPES.filter((t) => state.via!.includes(t)) : null;
  const route =
    state.route !== undefined && Number.isInteger(state.route) && state.route > 1 && state.route <= MAX_PATH_ROUTES ? state.route : null;
  return serializePath("/path", { from: state.from ?? null, to: state.to ?? null, via, writers: state.writers ? true : null, route });
}

/** The route to show: the one asked for when the API returned that many, else route 1. */
export function selectedRoute(route: number, available: number): number {
  return Number.isInteger(route) && route >= 1 && route <= available ? route : 1;
}

/** The selection with `type` switched on or off; the last type cannot be switched off (a path needs at least one). */
export function toggleVia(via: readonly PathType[], type: PathType): PathType[] {
  if (via.includes(type)) return via.length === 1 ? [...via] : via.filter((t) => t !== type);
  return PATH_TYPES.filter((t) => t === type || via.includes(t));
}

export const surpriseViewParsers = {
  from: parseAsMbid,
  seed: parseAsSeed,
  lens: parseAsStringLiteral(LENSES).withDefault(DEFAULT_LENS),
};
export const loadSurpriseView = createLoader(surpriseViewParsers);
const serializeSurprise = createSerializer(surpriseViewParsers, { clearOnDefault: true });

/**
 * Locale-less href of a surprise jump (FR-060). Without a seed the page draws one and redirects to the seeded URL; the seeded URL is
 * the shareable one: same centre + seed + lens + data version → same artist.
 */
export function surpriseHref(state: { from: string; seed?: number | null; lens?: Lens }): string {
  return serializeSurprise("/surprise", { from: state.from, seed: state.seed ?? null, lens: state.lens ?? null });
}
