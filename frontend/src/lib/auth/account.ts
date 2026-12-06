// FR-090: what the browser may know about its own session, and the sign-in helpers around it. Pure functions, unit-tested. Imported by the
// header's client component, so nothing here may pull in server modules (only a type from the session module).
import type { Session } from "@/lib/auth/session";

const ADMIN_ROLE = "sonstellation-admin";

/** The answer of GET /api/account: never a token, only what the header shows (the user's own name from their own session). */
export type AccountStatus = { signedIn: false } | { signedIn: true; name: string | null; isAdmin: boolean };

export function accountStatus(session: Session | null): AccountStatus {
  return session ? { signedIn: true, name: session.name, isAdmin: session.roles.includes(ADMIN_ROLE) } : { signedIn: false };
}

/** Keycloak's login pages follow the page the visitor came from (D-06: en and nl); anything else is English. */
export function uiLocaleFor(returnTo: string): "en" | "nl" {
  return /^\/nl(\/|$|\?)/.test(returnTo) ? "nl" : "en";
}

/** The guard for the account status answer: the shape the header expects, nothing more. */
export function isAccountStatus(value: unknown): value is AccountStatus {
  if (typeof value !== "object" || value === null) return false;
  const v = value as Record<string, unknown>;
  if (v.signedIn === false) return true;
  return v.signedIn === true && (v.name === null || typeof v.name === "string") && typeof v.isAdmin === "boolean";
}
