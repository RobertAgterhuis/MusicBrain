"use server";

// FR-110 server actions (Next.js checks that they come from this site's own pages). Each one refreshes the session if needed, calls the API
// with the admin's token and answers with a status only — never a stored value.
import { revalidatePath } from "next/cache";
import { diskShortage } from "@/lib/admin-ops";
import { cookies, headers } from "next/headers";
import { isCredentialKind } from "@/lib/admin-kinds";
import { decimal, priceRows, type PriceRow } from "@/lib/admin-prices";
import { adminApi } from "@/lib/admin-server";
import { accessToken, authEnv, needsRefresh, readSession, refreshOrKeep, writeSession } from "@/lib/auth/session";
import { clientIpHeader } from "@/lib/client-ip";

export type SettingsState = {
  status: "idle" | "saved" | "unchanged" | "invalid" | "conflict" | "signedOut" | "error";
  fields?: string[];
  /** D-57: the provider or its address changed, so every user's own key (entered for the old one) is unusable until they enter one again. */
  endpointChanged?: boolean;
  /** The values as submitted, after a refused save: React resets the form after an action, and the form shows these again. */
  values?: Record<string, string>;
  prices?: PriceRow[];
};

const SETTING_FIELDS = [
  "provider",
  "narrationModel",
  "queryModel",
  "openAiCompatibleBaseUrl",
  "wikimediaContact",
  "narrationsPerUserPerDay",
  "queriesPerUserPerDay",
] as const;

export type CredentialState = { kind?: string; status: "idle" | "saved" | "kept" | "cleared" | "signedOut" | "error" };

async function token(): Promise<string | null> {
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

/** The admin API with the bearer token and the visitor's address for rate limiting (NFR-05), like every other server-side call. */
async function api(bearer: string) {
  return adminApi(bearer, clientIpHeader(await headers()));
}

function text(form: FormData, name: string): string {
  const value = form.get(name);
  return typeof value === "string" ? value.trim() : "";
}

/** A number as typed, or NaN; the API validates ranges (one place for the rules). */
function number(form: FormData, name: string): number {
  const raw = text(form, name).replace(",", ".");
  return /^-?\d+(\.\d+)?$/.test(raw) ? Number(raw) : Number.NaN;
}

export async function saveSettings(_previous: SettingsState, form: FormData): Promise<SettingsState> {
  const bearer = await token();
  if (!bearer) return { status: "signedOut" };
  const rows = priceRows(form);
  const body = {
    provider: text(form, "provider"),
    narrationModel: text(form, "narrationModel"),
    queryModel: text(form, "queryModel"),
    openAiCompatibleBaseUrl: text(form, "openAiCompatibleBaseUrl") || null,
    narrationsPerUserPerDay: number(form, "narrationsPerUserPerDay"),
    queriesPerUserPerDay: number(form, "queriesPerUserPerDay"),
    version: Number(text(form, "version")),
    // Slice 4.2: the form always shows the contact, so it is always sent; emptied = cleared (the Wikimedia download then cannot run).
    wikimediaContact: text(form, "wikimediaContact"),
    // The form always shows the table, so it is always sent: removing every row is a deliberate empty table (no model may be called).
    prices: rows.map((r) => ({ model: r.model, inputEurPerMillion: decimal(r.input), outputEurPerMillion: decimal(r.output) })),
  };
  const local = Object.entries(body)
    .filter(([k, v]) => typeof v === "number" && Number.isNaN(v) && k !== "version")
    .map(([k]) => k);
  if (body.prices.some((p) => p.model === "" || Number.isNaN(p.inputEurPerMillion) || Number.isNaN(p.outputEurPerMillion))) {
    local.push("prices");
  }
  const values = Object.fromEntries(SETTING_FIELDS.map((f) => [f, text(form, f).slice(0, 500)]));
  if (local.length > 0) return { status: "invalid", fields: local, values, prices: rows };

  const before = await (await api(bearer)).GET("/api/v1/admin/settings");
  const { data, error, response } = await (await api(bearer)).PUT("/api/v1/admin/settings", { body });
  revalidatePath("/[locale]/admin", "page");
  switch (response.status) {
    case 200: {
      const changed = data!.version !== body.version;
      // Rule own-ai-key-v1: a key belongs to the provider and the address it was entered for (the address only counts for openai-compatible).
      const endpoint = (s: { provider: string; openAiCompatibleBaseUrl?: string | null }) =>
        `${s.provider}|${s.provider === "openai-compatible" ? (s.openAiCompatibleBaseUrl ?? "") : ""}`;
      return {
        status: changed ? "saved" : "unchanged",
        endpointChanged: changed && before.data !== undefined && endpoint(before.data) !== endpoint(data!),
      };
    }
    case 400:
      return {
        status: "invalid",
        fields: Object.keys((error as { errors?: Record<string, unknown> } | undefined)?.errors ?? {}),
        values,
        prices: rows,
      };
    case 409:
      return { status: "conflict" };
    case 401:
      return { status: "signedOut" };
    default:
      return { status: "error" };
  }
}

export async function saveCredential(_previous: CredentialState, form: FormData): Promise<CredentialState> {
  const kind = text(form, "kind");
  if (!isCredentialKind(kind)) return { kind, status: "error" };
  const value = form.get("value");
  if (typeof value !== "string" || value.trim() === "") return { kind, status: "kept" };
  const bearer = await token();
  if (!bearer) return { kind, status: "signedOut" };
  const { response } = await (await api(bearer)).PUT("/api/v1/admin/credentials/{kind}", { params: { path: { kind } }, body: { value } });
  revalidatePath("/[locale]/admin", "page");
  if (response.status === 204) return { kind, status: "saved" };
  return { kind, status: response.status === 401 ? "signedOut" : "error" };
}

export async function clearCredential(_previous: CredentialState, form: FormData): Promise<CredentialState> {
  const kind = text(form, "kind");
  if (!isCredentialKind(kind)) return { kind, status: "error" };
  const bearer = await token();
  if (!bearer) return { kind, status: "signedOut" };
  const { response } = await (await api(bearer)).DELETE("/api/v1/admin/credentials/{kind}", { params: { path: { kind } } });
  revalidatePath("/[locale]/admin", "page");
  if (response.status === 204) return { kind, status: "cleared" };
  return { kind, status: response.status === 401 ? "signedOut" : "error" };
}

export type DeletionState = { status: "idle" | "done" | "gone" | "signedOut" | "error" };

/** NFR-06 / D-42: the admin confirms the deleted user's sign-in account is removed in Keycloak; the queue entry goes. */
export async function resolveDeletion(_previous: DeletionState, form: FormData): Promise<DeletionState> {
  const id = text(form, "id");
  if (!/^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(id)) return { status: "error" };
  const bearer = await token();
  if (!bearer) return { status: "signedOut" };
  const { response } = await (
    await api(bearer)
  ).DELETE("/api/v1/admin/account-deletions/{deletionId}", {
    params: { path: { deletionId: id } },
  });
  revalidatePath("/[locale]/admin", "page");
  if (response.status === 204) return { status: "done" };
  if (response.status === 404) return { status: "gone" };
  return { status: response.status === 401 ? "signedOut" : "error" };
}

export type OpsState = {
  status: "idle" | "started" | "busy" | "diskShort" | "invalid" | "signedOut" | "error";
  /** For diskShort: what the update needs and what the worker last measured, in bytes, and on which disk. */
  requiredBytes?: number;
  freeBytes?: number;
  disk?: string;
};

const SOURCE_NAMES = new Set(["musicbrainz", "wikimedia", "discogs"]);

function opsOutcome(status: number): OpsState {
  if (status === 202) return { status: "started" };
  if (status === 409) return { status: "busy" };
  if (status === 400) return { status: "invalid" };
  return { status: status === 401 ? "signedOut" : "error" };
}

/** Slice 4.3 (D-53): update the chosen sources now — download, import, maintenance — as one chain; the API checks the disk and the guard. */
export async function requestDataUpdate(_previous: OpsState, form: FormData): Promise<OpsState> {
  const sources = form.getAll("source").filter((s): s is string => typeof s === "string" && SOURCE_NAMES.has(s));
  if (sources.length === 0) return { status: "invalid" };
  const bearer = await token();
  if (!bearer) return { status: "signedOut" };
  const { response, error } = await (
    await api(bearer)
  ).POST("/api/v1/admin/data-updates", {
    body: { sources: [...new Set(sources)], allowLargeDelete: form.get("allowLargeDelete") === "on" },
  });
  revalidatePath("/[locale]/admin", "page");
  // The contract's typed 422 (DiskSpaceProblem); any other 422 falls through to the general outcome.
  const shortage = response.status === 422 ? diskShortage(error) : null;
  if (shortage) return { status: "diskShort", ...shortage };
  return opsOutcome(response.status);
}

/** Slice 4.3: check the sources for new releases now instead of waiting for the daily check. */
export async function checkForUpdates(): Promise<OpsState> {
  const bearer = await token();
  if (!bearer) return { status: "signedOut" };
  const { response } = await (await api(bearer)).POST("/api/v1/admin/data-status/check");
  revalidatePath("/[locale]/admin", "page");
  return opsOutcome(response.status);
}

/** Slice 4.4 (D-54): run database maintenance now. */
export async function runMaintenance(): Promise<OpsState> {
  const bearer = await token();
  if (!bearer) return { status: "signedOut" };
  const { response } = await (await api(bearer)).POST("/api/v1/admin/database/maintenance");
  revalidatePath("/[locale]/admin", "page");
  return opsOutcome(response.status);
}
