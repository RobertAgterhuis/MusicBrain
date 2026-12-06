// Server-side access to the Sonstellation API (ADR 0010): only through the generated client, base URL from the environment.
// Imported by server components and route handlers only; the browser reaches the API through the BFF routes under /api.
import { headers } from "next/headers";
import { cache } from "react";
import { clientIpHeader } from "@/lib/client-ip";
import { createSonstellationClient, type components } from "@sonstellation/api-client";
import { NO_FILTERS, type ArtistFilters, type Lens } from "@/state/url-state";

export type ArtistDetail = components["schemas"]["ArtistDetailDto"];
export type Neighborhood = components["schemas"]["NeighborhoodResponse"];
export type ArtistSummary = components["schemas"]["ArtistSummaryDto"];
export type Relation = components["schemas"]["RelationDto"];
export type SearchResponse = components["schemas"]["SearchResponse"];
export type LineupResponse = components["schemas"]["LineupResponse"];

/** SONSTELLATION_API_URL, e.g. http://localhost:8080 (see .env.example). Fails loudly when missing: no silent default. */
export function apiBaseUrl(): string {
  const url = process.env.SONSTELLATION_API_URL;
  if (!url) throw new Error("SONSTELLATION_API_URL is not set (see .env.example).");
  return url;
}

export function apiClient(extraHeaders: Record<string, string> = {}) {
  return createSonstellationClient({ baseUrl: apiBaseUrl(), cache: "no-store", headers: extraHeaders });
}

/** SSR calls are charged to the visitor's rate-limit partition, like BFF calls (NFR-05): a page view cannot fan out on someone else's budget. */
async function ssrClient() {
  return apiClient(clientIpHeader((await headers()).get("x-forwarded-for")));
}

export class UpstreamError extends Error {
  constructor(
    readonly status: number,
    message: string,
  ) {
    super(message);
    this.name = "UpstreamError";
  }
}

/** The artist detail, or null when the API says 404. Deduplicated per request (page + generateMetadata + breadcrumbs). */
export const getArtist = cache(async (mbid: string, lang: string): Promise<ArtistDetail | null> => {
  const { data, response } = await (
    await ssrClient()
  ).GET("/api/v1/artists/{mbid}", {
    params: { path: { mbid }, query: { lang } },
  });
  if (response.status === 404) return null;
  if (!data) throw new UpstreamError(response.status, `GET artist ${mbid} failed with ${response.status}`);
  return data;
});

/**
 * The depth-1 neighbourhood of the centre for a lens (FR-002, FR-013), at a year when given (FR-030), narrowed by the filters (FR-021), or
 * null when the API says 404. `filters` is compared by identity in React's cache: pass the object from the page, not a fresh literal.
 */
export const getNeighborhood = cache(
  async (mbid: string, lens: Lens, at: number | null = null, filters: ArtistFilters = NO_FILTERS): Promise<Neighborhood | null> => {
    const query = {
      depth: 1,
      lens,
      ...(at === null ? {} : { at }),
      ...(filters.types ? { types: filters.types.join(",") } : {}),
      ...(filters.genre ? { genre: filters.genre.join(",") } : {}),
      ...(filters.country ? { country: filters.country.join(",") } : {}),
      ...(filters.era ? { era: `${filters.era.from}-${filters.era.to}` } : {}),
    };
    const { data, response } = await (await ssrClient()).GET("/api/v1/artists/{mbid}/neighborhood", { params: { path: { mbid }, query } });
    if (response.status === 404) return null;
    if (!data) throw new UpstreamError(response.status, `GET neighbourhood ${mbid} failed with ${response.status}`);
    return data;
  },
);

/** The line-up of a group (FR-031), or null when the API says 404. */
export const getLineup = cache(async (mbid: string): Promise<LineupResponse | null> => {
  const { data, response } = await (
    await ssrClient()
  ).GET("/api/v1/groups/{mbid}/lineup", {
    params: { path: { mbid } },
  });
  if (response.status === 404) return null;
  if (!data) throw new UpstreamError(response.status, `GET lineup ${mbid} failed with ${response.status}`);
  return data;
});

export type PathResponse = components["schemas"]["PathResponse"];

/** The shortest path (FR-050) over the given relation types, or null when the API says 404 (an unknown artist). */
export const getPath = cache(
  async (from: string, to: string, types: readonly string[], writerCredits = false): Promise<PathResponse | null> => {
    const { data, response } = await (
      await ssrClient()
    ).GET("/api/v1/paths", {
      params: { query: { from, to, types: types.join(","), ...(writerCredits ? { writerCredits: true } : {}) } },
    });
    if (response.status === 404) return null;
    if (!data) throw new UpstreamError(response.status, `GET path ${from} → ${to} failed with ${response.status}`);
    return data;
  },
);

export type SurpriseResponse = components["schemas"]["SurpriseResponse"];

/** FR-060: the seeded surprise jump from `from` over the lens's relation types, or null when the API says 404 (an unknown artist). */
export const getSurprise = cache(async (from: string, seed: number, lens: string): Promise<SurpriseResponse | null> => {
  const { data, response } = await (
    await ssrClient()
  ).GET("/api/v1/surprise", {
    params: { query: { from, seed, lens } },
  });
  if (response.status === 404) return null;
  if (!data) throw new UpstreamError(response.status, `GET surprise ${from} #${seed} failed with ${response.status}`);
  return data;
});

/** Landing footer counts (design 01, D-48). The API's int64 fields may arrive as JSON numbers or strings; both become numbers here. */
export type CatalogStats = { artists: number; connections: number; dataVersion: string };

/** How long the landing keeps the counts: they change only when a new data version is imported. */
export const CATALOG_STATS_REVALIDATE_SECONDS = 3600;

/**
 * The catalogue counts for the landing footer, or null when the API is unset, unreachable, slow or answers something else: the footer then
 * simply leaves them out. No visitor headers, so the landing stays static (ISR); Next caches the answer for an hour.
 */
export async function getCatalogStats(): Promise<CatalogStats | null> {
  try {
    const client = createSonstellationClient({
      baseUrl: apiBaseUrl(),
      requestInitExt: { next: { revalidate: CATALOG_STATS_REVALIDATE_SECONDS } },
    });
    const { data } = await client.GET("/api/v1/catalog/stats", { signal: AbortSignal.timeout(3000) });
    if (!data) return null;
    const artists = Number(data.artists);
    const connections = Number(data.connections);
    if (![artists, connections].every((n) => Number.isSafeInteger(n) && n >= 0)) return null;
    return { artists, connections, dataVersion: data.dataVersion };
  } catch {
    return null;
  }
}
