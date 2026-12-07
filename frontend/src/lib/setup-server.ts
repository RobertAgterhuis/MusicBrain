// First-run setup in the web tier (D-49, D-52, ADR 0018 "Slice 4.2"): the installation's phase for the proxy's redirect, and the server-side
// calls to the API's setup endpoints for the setup page and its BFF routes. The API decides; the web tier checks the same rules first
// (setup-access.ts) so a refused visitor never reaches the API and sees the right page.
import { createSonstellationClient, type components } from "@sonstellation/api-client";
import { clientIp, clientIpHeader } from "@/lib/client-ip";
import { trustedProxyHops } from "@/lib/proxy-config";
import { bindingOf, isAllowedSetupHost, isLocalAddress, isTrustedSetupOrigin, localNetworks } from "@/lib/setup-access";

export type SetupProgress = components["schemas"]["SetupProgressDto"];
export type SetupJob = components["schemas"]["JobDto"];
export type SetupEstimate = components["schemas"]["SetupEstimateDto"];
export type InstallationPhase = "not_started" | "in_progress" | "completed";

type HeaderSource = { get(name: string): string | null };

/** The web tier's public URL (AUTH_URL), or null when unset or malformed. */
export function publicUrl(raw: string | undefined = process.env.AUTH_URL): URL | null {
  if (!raw) return null;
  try {
    return new URL(raw);
  } catch {
    return null;
  }
}

/** Rules setup-host-v1 and setup-access-v2 for this request: a loopback or public host name, from this computer. */
export function isLocalSetupRequest(headers: HeaderSource): boolean {
  return (
    isAllowedSetupHost(headers.get("host"), publicUrl()) &&
    isLocalAddress(clientIp(headers), localNetworks(), bindingOf(), trustedProxyHops())
  );
}

/** Whether the web port is published beyond this computer (SONSTELLATION_BIND_ADDRESS is not a loopback address): setup then answers nobody. */
export function isSetupExposed(): boolean {
  return bindingOf() === "exposed";
}

/** Rule setup-origin-v1 for a change: not cross-site, and an Origin (when sent) on a loopback name or the public host. */
export function isTrustedSetupChange(headers: HeaderSource): boolean {
  return isTrustedSetupOrigin(headers.get("origin"), headers.get("sec-fetch-site"), publicUrl());
}

const PHASE_TTL_MS = 2000;
let completed = false;
let cached: { phase: InstallationPhase; at: number } | null = null;

/**
 * The installation's phase from the API's public status, or null when the API cannot be asked (unset, down, slow). Completed is final:
 * once the API answers 404 (setup locked for good) this process never asks again. Before that the answer is kept for two seconds.
 */
export async function installationPhase(now: number = Date.now()): Promise<InstallationPhase | null> {
  if (completed) return "completed";
  if (cached && now - cached.at < PHASE_TTL_MS) return cached.phase;
  const base = process.env.SONSTELLATION_API_URL;
  if (!base) return null;
  try {
    const response = await fetch(new URL("/api/v1/setup/status", base), { cache: "no-store", signal: AbortSignal.timeout(2000) });
    if (response.status === 404) {
      completed = true;
      return "completed";
    }
    if (!response.ok) return null;
    const body = (await response.json()) as { phase?: unknown };
    if (body.phase !== "not_started" && body.phase !== "in_progress") return null;
    cached = { phase: body.phase, at: now };
    return body.phase;
  } catch {
    return null;
  }
}

/** Tests only: forget what this process learnt. */
export function resetInstallationPhaseCache(): void {
  completed = false;
  cached = null;
}

/** The setup API with the visitor's vouched address (the API checks it again, D-52). */
export function setupApi(headers: HeaderSource) {
  const base = process.env.SONSTELLATION_API_URL;
  if (!base) throw new Error("SONSTELLATION_API_URL is not set (see .env.example).");
  return createSonstellationClient({ baseUrl: base, cache: "no-store", headers: clientIpHeader(headers) });
}

/** The progress for the setup page, or null when the API refuses (setup completed, or not local after all). */
export async function loadSetupProgress(headers: HeaderSource): Promise<SetupProgress | null> {
  const { data, response } = await setupApi(headers).GET("/api/v1/setup/progress", { signal: AbortSignal.timeout(5000) });
  if (response.status === 404) return null;
  if (!data) throw new Error(`GET setup progress failed with ${response.status}`);
  return data;
}
