// D-60 / D-64 (ADR 0021): what the user list gives a signed-in caller, as the web tier reads it from GET /api/v1/access, and rule
// access-gate-v1 — what the proxy does with that answer, right after the sign-in wall (lib/wall.ts). Pure functions (the proxy and client
// components load this module: no Node-only imports), tested in test/access.test.ts.
//
// The API is the gate: it checks the user list on every call. This layer only decides what a person *sees* — the app, or the page that
// says they have no access — so that nobody is shown a broken app or a redirect loop. Deny by default: a right this module does not know
// is dropped, an answer it cannot read is no answer, and only a path the wall itself calls open is never asked about.
import type { WallLocale, WallRoute } from "@/lib/wall";

/** The rights of rule rights-matrix-v1, by their wire names, in the API's order. */
export const RIGHTS = [
  "use-app",
  "manage-users",
  "change-settings",
  "run-data-updates",
  "run-maintenance",
  "see-audit",
  "handle-deleted-accounts",
] as const;
export type Right = (typeof RIGHTS)[number];

/** Everything beyond using the app: any of these puts "Administration" in the menu. */
export const ADMIN_RIGHTS: readonly Right[] = RIGHTS.filter((right) => right !== "use-app");

export const ROLES = ["user", "data-manager", "administrator"] as const;
export type Role = (typeof ROLES)[number];

export type Access = { hasAccess: boolean; role: Role | null; rights: Right[] };

/** Not on the list, or disabled: the API does not say which, and neither does anything here. */
export const NO_ACCESS: Access = { hasAccess: false, role: null, rights: [] };

const isRight = (value: unknown): value is Right => typeof value === "string" && (RIGHTS as readonly string[]).includes(value);
const isRole = (value: unknown): value is Role => typeof value === "string" && (ROLES as readonly string[]).includes(value);

/** The API's answer, or null when it is not one. Without access there is no role and no right, whatever the body says. */
export function parseAccess(value: unknown): Access | null {
  if (typeof value !== "object" || value === null || Array.isArray(value)) return null;
  const v = value as Record<string, unknown>;
  if (typeof v.hasAccess !== "boolean") return null;
  if (!v.hasAccess) return NO_ACCESS;
  if (!isRole(v.role) || !Array.isArray(v.rights)) return null;
  return { hasAccess: true, role: v.role, rights: v.rights.filter(isRight) };
}

export function can(rights: readonly string[], right: Right): boolean {
  return rights.includes(right);
}

export function hasAdminRight(rights: readonly string[]): boolean {
  return ADMIN_RIGHTS.some((right) => rights.includes(right));
}

/** The page that tells a signed-in person the user list gives them nothing; null for any other path. */
export function noAccessLocale(pathname: string): WallLocale | null {
  return (/^\/(en|nl)\/no-access$/.exec(pathname)?.[1] ?? null) as WallLocale | null;
}

/**
 * `pass` — on to the page or route. `no-access-page` — the no-access page in place of the page asked for (403, by rewrite: the address
 * stays, so nothing can loop). `forbidden` — 403 problem+json with code `no_access`. `unavailable-page` / `unavailable` — the API could
 * not say (503): never the app on a guess, and never "no access" for somebody who may well have it. `to-entry` — somebody with access on
 * the no-access page: there is nothing for them there.
 */
export type GateOutcome = "pass" | "no-access-page" | "forbidden" | "unavailable-page" | "unavailable" | "to-entry";

/**
 * Rule access-gate-v1, for a request the wall let through with a valid session. `answer` is what GET /api/v1/access said for that
 * session's token, or null when it could not be asked. Open paths (the wall's own list) are never asked about.
 */
export function accessGate(route: WallRoute, pathname: string, answer: Access | null): GateOutcome {
  if (route.access === "open") return "pass";
  const page = route.kind === "page";
  if (answer === null) return page ? "unavailable-page" : "unavailable";
  if (!answer.hasAccess) return page ? "no-access-page" : "forbidden";
  return page && noAccessLocale(pathname) !== null ? "to-entry" : "pass";
}
