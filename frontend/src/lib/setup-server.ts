// First-run setup in the web tier (D-49, D-52, ADR 0018 "Slice 4.2" and "Review of 4.2"): the installation's phase for the proxy's gate,
// and the server-side calls to the API's setup endpoints for the setup page and its BFF routes. The API decides; the web tier checks the
// same rules first (setup-access.ts) so a refused visitor never reaches the API and sees the right page.
import { createSonstellationClient, type components } from "@sonstellation/api-client";
import { clientIp, clientIpHeader, hasPeerStamp, isForwardedRequest } from "@/lib/client-ip";
import { trustedProxyHops } from "@/lib/proxy-config";
import { bindingOf, isAllowedSetupHost, isLocalAddress, isTrustedSetupOrigin, localNetworks } from "@/lib/setup-access";

export type SetupProgress = components["schemas"]["SetupProgressDto"];
export type SetupJob = components["schemas"]["JobDto"];
export type SetupEstimate = components["schemas"]["SetupEstimateDto"];
export type InstallationPhase = "not_started" | "in_progress" | "completed";

type HeaderSource = { get(name: string): string | null };

/**
 * Why setup does not answer this request (rules setup-access-v3 and setup-host-v2), the widest reason first, or null when it does:
 * exposed — the port is published beyond this computer; proxy — a reverse proxy is declared; no_peer — the server was started without the
 * peer stamp, so nobody can be vouched for; forwarded — the request was passed on by a proxy or tunnel; remote — not from this computer;
 * host — from this computer, but under a name other than localhost or a loopback address.
 */
export type SetupRefusal = "exposed" | "proxy" | "no_peer" | "forwarded" | "remote" | "host";

export function setupRefusal(headers: HeaderSource): SetupRefusal | null {
  const binding = bindingOf();
  const hops = trustedProxyHops();
  if (binding === "exposed") return "exposed";
  if (hops > 0) return "proxy";
  if (!hasPeerStamp()) return "no_peer";
  const forwarded = isForwardedRequest(headers);
  if (forwarded) return "forwarded";
  if (!isLocalAddress(clientIp(headers), localNetworks(), binding, hops, forwarded)) return "remote";
  return isAllowedSetupHost(headers.get("host")) ? null : "host";
}

/** Rules setup-host-v2 and setup-access-v3 for this request: under a loopback name, straight from this computer. */
export function isLocalSetupRequest(headers: HeaderSource): boolean {
  return setupRefusal(headers) === null;
}

/** Rule setup-origin-v2 for a change: not cross-site, and an Origin (when sent) equal to the origin the request was sent to. */
export function isTrustedSetupChange(headers: HeaderSource): boolean {
  return isTrustedSetupOrigin(headers.get("origin"), headers.get("sec-fetch-site"), headers.get("host"));
}

const PHASE_TTL_MS = 2000;
let completed = false;
let cached: { phase: InstallationPhase; at: number } | null = null;

/**
 * The installation's phase from the API's public status. `completed` is final, and only the API's explicit answer makes it so: this
 * process then never asks again. An open phase is kept for two seconds. `unavailable`: the API is starting, down, slow, or answered
 * something else (a 404 from an API that does not know the endpoint included) — never taken for completed (C-M3). `null`: no API is
 * configured at all.
 */
export async function installationPhase(now: number = Date.now()): Promise<InstallationPhase | "unavailable" | null> {
  if (completed) return "completed";
  if (cached && now - cached.at < PHASE_TTL_MS) return cached.phase;
  const base = process.env.SONSTELLATION_API_URL;
  if (!base) return null;
  try {
    const response = await fetch(new URL("/api/v1/setup/status", base), { cache: "no-store", signal: AbortSignal.timeout(2000) });
    if (!response.ok) return "unavailable";
    const body = (await response.json()) as { phase?: unknown };
    if (body.phase === "completed") {
      completed = true;
      return "completed";
    }
    if (body.phase !== "not_started" && body.phase !== "in_progress") return "unavailable";
    cached = { phase: body.phase, at: now };
    return body.phase;
  } catch {
    return "unavailable";
  }
}

/**
 * After Finish succeeded through this process (D-56): the open phase it kept for two seconds is out of date, so the next question goes
 * to the API at once — the first page after Finish must already know setup is completed (the "still adding data" notice depends on it).
 */
export function forgetOpenPhase(): void {
  cached = null;
}

/** Tests only: forget what this process learnt. */
export function resetInstallationPhaseCache(): void {
  completed = false;
  cached = null;
  hostRefusalLogged = false;
}

/** The setup API with the visitor's vouched address (the API checks it again, D-52). */
export function setupApi(headers: HeaderSource) {
  const base = process.env.SONSTELLATION_API_URL;
  if (!base) throw new Error("SONSTELLATION_API_URL is not set (see .env.example).");
  return createSonstellationClient({ baseUrl: base, cache: "no-store", headers: clientIpHeader(headers) });
}

/** The API's problem code for a 404 by rule setup-host-v2 alone (SetupEndpoints.HostRefusedCode). */
const HOST_REFUSED = "setup_host";
let hostRefusalLogged = false;

export type SetupLoad = { kind: "progress"; progress: SetupProgress } | { kind: "refused" } | { kind: "host" };

/**
 * The progress for the setup page. `refused`: the API does not answer this visitor (setup completed, or not local after all). `host`:
 * the API refused the name the web tier calls it by (SONSTELLATION_API_URL's host is neither loopback nor in Setup__AllowedHosts) — a
 * configuration error, logged once and shown as such instead of "not from this computer" (S-L5).
 */
export async function loadSetupProgress(headers: HeaderSource): Promise<SetupLoad> {
  const { data, error, response } = await setupApi(headers).GET("/api/v1/setup/progress", { signal: AbortSignal.timeout(5000) });
  if (response.status === 404) {
    const code = typeof error === "object" && error !== null ? (error as { code?: unknown }).code : undefined;
    if (code !== HOST_REFUSED) return { kind: "refused" };
    if (!hostRefusalLogged) {
      hostRefusalLogged = true;
      console.warn(
        "Setup: the API refused the host name the web tier calls it by (rule setup-host-v2). Add the host of SONSTELLATION_API_URL to the API's Setup__AllowedHosts, or call the API by a loopback name.",
      );
    }
    return { kind: "host" };
  }
  if (!data) throw new Error(`GET setup progress failed with ${response.status}`);
  return { kind: "progress", progress: data };
}
