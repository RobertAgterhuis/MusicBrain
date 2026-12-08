// Server-side access to the Sonstellation API (ADR 0010): only through the generated client, base URL from the environment.
// Imported by server components and route handlers only; the browser reaches the API through the BFF routes under /api.
//
// D-60 / D-64 (ADR 0021): the user list is the gate, also for the catalogue — every call below carries the caller's access token, and
// an answer that says "not you" ends the page: 403 leads to the no-access page, 401 to the entry (the sign-in screen without a session).
import { headers } from "next/headers";
import { redirect } from "next/navigation";
import { getLocale } from "next-intl/server";
import { cache } from "react";
import { pageBearer } from "@/lib/auth/bearer";
import { parseCatalogStats, type CatalogStats } from "@/lib/catalog-stats";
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

/**
 * SSR calls carry the visitor's own access token (the user list decides, D-60) and are charged to the visitor's rate-limit partition,
 * like BFF calls (NFR-05): a page view cannot fan out on someone else's budget.
 */
async function ssrClient() {
  return apiClient({ ...clientIpHeader(await headers()), ...(await pageBearer()) });
}

/** Where a page goes when the API refuses the caller: `no-access` for 403, `entry` for 401, null for every other status. */
export function refusalTarget(status: number, locale: string): string | null {
  if (status === 403) return `/${locale}/no-access`;
  return status === 401 ? `/${locale}` : null;
}

/**
 * Ends the render when the API refused the caller (rule access-gate-v1). The proxy asks the user list before a page renders; this is for
 * the seconds in which its remembered answer is older than the truth. The no-access page asks afresh, so nothing can loop.
 */
async function leaveWhenRefused(status: number): Promise<void> {
  if (status !== 401 && status !== 403) return;
  const target = refusalTarget(status, await getLocale());
  if (target) redirect(target);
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
  await leaveWhenRefused(response.status);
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
    await leaveWhenRefused(response.status);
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
  await leaveWhenRefused(response.status);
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
    await leaveWhenRefused(response.status);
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
  await leaveWhenRefused(response.status);
  if (!data) throw new UpstreamError(response.status, `GET surprise ${from} #${seed} failed with ${response.status}`);
  return data;
});

/**
 * The catalogue counts for the landing footer, or null when the API is unset, unreachable, slow, refuses the caller or answers something
 * else: the footer then simply leaves them out. Asked per caller with the caller's own headers (token and vouched address) and never
 * kept in a cache shared between callers (D-60: the catalogue, its size included, is for people on the user list) — the BFF route
 * /api/catalog/stats lets the caller's own browser keep the answer.
 */
export async function getCatalogStats(callerHeaders: Record<string, string>): Promise<CatalogStats | null> {
  try {
    const { data } = await apiClient(callerHeaders).GET("/api/v1/catalog/stats", { signal: AbortSignal.timeout(3000) });
    return data ? parseCatalogStats(data) : null;
  } catch {
    return null;
  }
}
