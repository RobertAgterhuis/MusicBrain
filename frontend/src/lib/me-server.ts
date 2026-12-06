// FR-090 / FR-091: server-side access to the signed-in visitor's own data (/api/v1/me) with their access token (ADR 0004). Server components,
// server actions and route handlers only; the token never leaves the server. The API decides what belongs to whom (owner-access-v1, RLS).
import { cookies, headers } from "next/headers";
import { apiClient } from "@/lib/api-server";
import { accessToken, authEnv, getSession, needsRefresh, readSession, refreshOrKeep, writeSession } from "@/lib/auth/session";
import { clientIpHeader } from "@/lib/client-ip";
import type { components } from "@sonstellation/api-client";

export type MapSummary = components["schemas"]["MapSummaryDto"];
export type MapDetail = components["schemas"]["MapResponse"];
export type SharedMap = components["schemas"]["SharedMapResponse"];
export type Trail = components["schemas"]["TrailDto"];

/** For server components: the session as it is (the proxy refreshes a token that is about to expire before the page renders). */
export async function pageToken(): Promise<string | null> {
  return accessToken(await getSession());
}

/** For server actions and route handlers, which may write cookies: refreshes a token that is about to expire. */
export async function actionToken(): Promise<string | null> {
  const env = authEnv();
  if (!env) return null;
  const jar = await cookies();
  let session = await readSession(jar, env);
  if (session && needsRefresh(session)) {
    session = await refreshOrKeep(session);
    await writeSession(jar, env, session);
  }

  return accessToken(session);
}

/** The API with the bearer token and the visitor's vouched address (NFR-05). Without a token: the anonymous client (shared maps). */
export async function meApi(token: string | null) {
  const ip = clientIpHeader((await headers()).get("x-forwarded-for"));
  return apiClient(token ? { ...ip, Authorization: `Bearer ${token}` } : ip);
}

/** A share token as the API issues it (16 random bytes, base64url, 22 characters); anything else is not even asked for. */
export function isShareToken(value: string): boolean {
  return /^[A-Za-z0-9_-]{21}[AQgw]$/.test(value);
}

export const MAP_ID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
