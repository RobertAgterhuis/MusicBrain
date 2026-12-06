// FR-091: shapes the browser may send to the personal BFF routes. Pure; validated here, decided by the API.
import { normaliseMbid, LENSES, MIN_YEAR, MAX_YEAR, type Lens } from "@/state/url-state";

export const MAX_MAP_NAME = 100;
export const MAX_MAP_DESCRIPTION = 1000;
export const MAX_MAP_ARTISTS = 200;

export type TrailStep = { artist: string; lens: Lens; year: number | null };
export type AddToMap = { artist: string; mapId: string } | { artist: string; name: string };

const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/;

function record(body: unknown): Record<string, unknown> | null {
  return typeof body === "object" && body !== null && !Array.isArray(body) ? (body as Record<string, unknown>) : null;
}

export function trailStep(body: unknown): TrailStep | null {
  const b = record(body);
  const artist = typeof b?.artist === "string" ? normaliseMbid(b.artist) : null;
  const lens = LENSES.find((l) => l === b?.lens);
  const year = b?.year ?? null;
  if (!artist || !lens) return null;
  if (year !== null && (typeof year !== "number" || !Number.isInteger(year) || year < MIN_YEAR || year > MAX_YEAR)) return null;
  return { artist, lens, year: year as number | null };
}

/** A map name as the API accepts it: trimmed, 1..100 characters, no control characters. Null when invalid. */
export function mapName(raw: unknown): string | null {
  if (typeof raw !== "string") return null;
  const name = raw.replace(/[\u0000-\u001f\u007f]/g, " ").trim();
  return name.length >= 1 && name.length <= MAX_MAP_NAME ? name : null;
}

export function addToMap(body: unknown): AddToMap | null {
  const b = record(body);
  const artist = typeof b?.artist === "string" ? normaliseMbid(b.artist) : null;
  if (!artist) return null;
  if (typeof b?.mapId === "string" && UUID.test(b.mapId.toLowerCase())) return { artist, mapId: b.mapId.toLowerCase() };
  const name = mapName(b?.name);
  return name ? { artist, name } : null;
}

/** The map's artists with one more at the end; unchanged when it is already on the map. */
export function withArtist(artists: readonly string[], artist: string): string[] {
  const ids = artists.map((a) => a.toLowerCase());
  return ids.includes(artist) ? ids : [...ids, artist];
}
