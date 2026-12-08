// Landing footer counts (design 01, D-48). Pure: the server reads the API's answer with it, the browser the BFF's.

/** The API's int64 fields may arrive as JSON numbers or strings; both become numbers here. */
export type CatalogStats = { artists: number; connections: number; dataVersion: string };

/** How long the caller's own browser keeps the counts: they change only when a new data version is imported. */
export const CATALOG_STATS_MAX_AGE_SECONDS = 3600;

/** The counts, or null when the value is not that: whole, non-negative, safe numbers and a data version. */
export function parseCatalogStats(value: unknown): CatalogStats | null {
  if (typeof value !== "object" || value === null) return null;
  const v = value as Record<string, unknown>;
  if (typeof v.dataVersion !== "string") return null;
  const count = (raw: unknown) =>
    typeof raw === "number" || (typeof raw === "string" && /^\d{1,16}$/.test(raw)) ? Number(raw) : Number.NaN;
  const artists = count(v.artists);
  const connections = count(v.connections);
  if (![artists, connections].every((n) => Number.isSafeInteger(n) && n >= 0)) return null;
  return { artists, connections, dataVersion: v.dataVersion };
}
