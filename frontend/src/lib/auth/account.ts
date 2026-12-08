// FR-090: what the browser may know about its own session, and the sign-in helpers around it. Pure functions, unit-tested. Imported by the
// header's client component, so nothing here may pull in server modules (only a type from the session module).
//
// D-60: what the header shows follows the user list — the role and rights the API answered for this session — and no longer a role in
// the token. Display only: the API checks every call itself.
import { NO_ACCESS, parseAccess, type Access, type Right, type Role } from "@/lib/access";
import type { Session } from "@/lib/auth/session";

/**
 * The answer of GET /api/account: never a token, only what the header shows (the user's own name from their own session, and what the
 * user list gives them). While the API cannot say, a signed-in visitor is shown as somebody without rights.
 */
export type AccountStatus =
  { signedIn: false } | { signedIn: true; name: string | null; hasAccess: boolean; role: Role | null; rights: Right[] };

export function accountStatus(session: Session | null, access: Access | null = null): AccountStatus {
  if (!session) return { signedIn: false };
  const { hasAccess, role, rights } = access ?? NO_ACCESS;
  return { signedIn: true, name: session.name, hasAccess, role, rights: [...rights] };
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
  if (v.signedIn !== true || !(v.name === null || typeof v.name === "string")) return false;
  const access = parseAccess(v);
  // Exactly what parseAccess reads: an unknown right or a role without access is not the header's answer.
  return access !== null && Array.isArray(v.rights) && access.rights.length === v.rights.length && access.role === (v.role ?? null);
}
