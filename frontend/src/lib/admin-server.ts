// FR-110, D-60: server-side access to the admin API with the signed-in person's access token (ADR 0004). Server components and server
// actions only; the token never leaves the server. Which sections the screen shows follows the person's rights on the user list (rule
// rights-matrix-v1, asked from the API); the API checks every call again, so a section it refuses is simply not shown.
import { headers } from "next/headers";
import { can, hasAdminRight, type Right } from "@/lib/access";
import { accessFor } from "@/lib/access-server";
import { adminSections, type AdminSection } from "@/lib/admin-sections";
import { apiClient } from "@/lib/api-server";
import { clientIpHeader } from "@/lib/client-ip";
import type { components } from "@sonstellation/api-client";
import { accessToken, getSession, type Session } from "@/lib/auth/session";

export type AdminSettings = components["schemas"]["AdminSettingsResponse"];
export type CredentialStatus = components["schemas"]["CredentialStatusDto"];
export type AuditEntry = components["schemas"]["AuditEntryDto"];
export type AccountDeletion = components["schemas"]["AccountDeletionDto"];
export type DataStatus = components["schemas"]["DataStatusResponse"];
export type DatabaseStatus = components["schemas"]["DatabaseStatusResponse"];

/** A section's data: `undefined` = not this person's to see (not shown at all), `null` = theirs, but the API could not answer. */
type Section<T> = T | null | undefined;

export type AdminView =
  | { state: "signedOut" }
  | { state: "forbidden"; session: Session }
  | { state: "unavailable"; session: Session }
  | {
      state: "ready";
      session: Session;
      rights: Right[];
      settings: Section<AdminSettings>;
      credentials: Section<CredentialStatus[]>;
      audit: Section<AuditEntry[]>;
      deletions: Section<AccountDeletion[]>;
      dataStatus: Section<DataStatus>;
      database: Section<DatabaseStatus>;
    };

export function adminApi(token: string, extraHeaders: Record<string, string> = {}) {
  return apiClient({ ...extraHeaders, Authorization: `Bearer ${token}` });
}

type Answer<T> = { data?: T; response: Response };

/** What the screen needs of one read: the data, "could not answer" (null), or "refused" (undefined: 403, the API's own word). */
function read<T>(answer: Answer<T> | null): Section<T> {
  if (answer === null || answer.response.status === 403) return undefined;
  return answer.data ?? null;
}

/**
 * Everything the admin screen shows for this person, or why it cannot. Only the sections their rights include are asked for; without
 * any administrative right the answer is "forbidden" and the API is not asked at all.
 */
export async function loadAdminView(sources: readonly string[] | null = null): Promise<AdminView> {
  const session = await getSession();
  const token = accessToken(session);
  if (!session || !token) return { state: "signedOut" };
  const ip = clientIpHeader(await headers());
  const access = await accessFor(token, ip);
  if (access === null) return { state: "unavailable", session };
  if (!hasAdminRight(access.rights)) return { state: "forbidden", session };

  const api = adminApi(token, ip);
  const shown = new Set<AdminSection>(adminSections(access.rights));
  const ask = <T>(section: AdminSection, call: () => Promise<Answer<T>>): Promise<Answer<T> | null> =>
    shown.has(section) ? call() : Promise.resolve(null);
  const [settings, credentials, audit, deletions, dataStatus, database] = await Promise.all([
    ask("settings", () => api.GET("/api/v1/admin/settings")),
    ask("settings", () => api.GET("/api/v1/admin/credentials")),
    ask("audit", () => api.GET("/api/v1/admin/audit", { params: { query: { limit: 50 } } })),
    ask("deletions", () => api.GET("/api/v1/admin/account-deletions")),
    ask("sourceData", () =>
      api.GET("/api/v1/admin/data-status", { params: { query: sources && sources.length > 0 ? { sources: sources.join(",") } : {} } }),
    ),
    ask("database", () => api.GET("/api/v1/admin/database")),
  ]);
  const answers = [settings, credentials, audit, deletions, dataStatus, database];
  if (answers.some((answer) => answer?.response.status === 401)) return { state: "signedOut" };
  const view = {
    settings: read(settings),
    credentials: read(credentials),
    audit: read(audit),
    deletions: read(deletions),
    dataStatus: read(dataStatus),
    database: read(database),
  };
  // Every section refused although the user list said otherwise a moment ago (a role just taken away): not allowed.
  const users = can(access.rights, "manage-users");
  if (!users && Object.values(view).every((section) => section === undefined)) return { state: "forbidden", session };
  return { state: "ready", session, rights: [...access.rights], ...view };
}
