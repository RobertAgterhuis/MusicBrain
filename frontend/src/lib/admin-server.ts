// FR-110: server-side access to the admin API with the signed-in admin's access token (ADR 0004). Server components and server actions
// only; the token never leaves the server.
import { headers } from "next/headers";
import { apiClient } from "@/lib/api-server";
import { clientIpHeader } from "@/lib/client-ip";
import type { components } from "@sonstellation/api-client";
import { accessToken, getSession, isAdmin, type Session } from "@/lib/auth/session";

export type AdminSettings = components["schemas"]["AdminSettingsResponse"];
export type CredentialStatus = components["schemas"]["CredentialStatusDto"];
export type AuditEntry = components["schemas"]["AuditEntryDto"];
export type AccountDeletion = components["schemas"]["AccountDeletionDto"];
export type DataStatus = components["schemas"]["DataStatusResponse"];
export type DatabaseStatus = components["schemas"]["DatabaseStatusResponse"];

export type AdminView =
  | { state: "signedOut" }
  | { state: "forbidden"; session: Session }
  | { state: "unavailable"; session: Session }
  | {
      state: "ready";
      session: Session;
      settings: AdminSettings;
      credentials: CredentialStatus[];
      audit: AuditEntry[];
      deletions: AccountDeletion[];
      /** Slices 4.3 and 4.4; null when the API could not answer (the cards say so, the rest of the screen still works). */
      dataStatus: DataStatus | null;
      database: DatabaseStatus | null;
    };

export function adminApi(token: string, extraHeaders: Record<string, string> = {}) {
  return apiClient({ ...extraHeaders, Authorization: `Bearer ${token}` });
}

/** Everything the admin screen shows, or why it cannot. The API decides access; the role check here only picks the message. */
export async function loadAdminView(sources: readonly string[] | null = null): Promise<AdminView> {
  const session = await getSession();
  const token = accessToken(session);
  if (!session || !token) return { state: "signedOut" };
  if (!isAdmin(session)) return { state: "forbidden", session };
  const api = adminApi(token, clientIpHeader((await headers()).get("x-forwarded-for")));
  const [settings, credentials, audit, deletions, dataStatus, database] = await Promise.all([
    api.GET("/api/v1/admin/settings"),
    api.GET("/api/v1/admin/credentials"),
    api.GET("/api/v1/admin/audit", { params: { query: { limit: 50 } } }),
    api.GET("/api/v1/admin/account-deletions"),
    api.GET("/api/v1/admin/data-status", { params: { query: sources && sources.length > 0 ? { sources: sources.join(",") } : {} } }),
    api.GET("/api/v1/admin/database"),
  ]);
  const statuses = [settings.response.status, credentials.response.status, audit.response.status, deletions.response.status];
  if (statuses.includes(401)) return { state: "signedOut" };
  if (statuses.includes(403)) return { state: "forbidden", session };
  if (!settings.data || !credentials.data || !audit.data || !deletions.data) return { state: "unavailable", session };
  return {
    state: "ready",
    session,
    settings: settings.data,
    credentials: [...credentials.data],
    audit: [...audit.data],
    deletions: [...deletions.data],
    dataStatus: dataStatus.data ?? null,
    database: database.data ?? null,
  };
}
