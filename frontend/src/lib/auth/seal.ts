// ADR 0004 / D-29: sealed cookies. Pure functions (no Next.js imports) so they are unit-tested: encryption with a key derived from
// AUTH_SECRET, expiry inside the sealed payload, and splitting a sealed value over several cookies (browsers cap one cookie at ~4 KB).
import { EncryptJWT, jwtDecrypt } from "jose";

/** Separate keys per use, so a login-transaction cookie can never be replayed as a session cookie (and vice versa). */
export type SealPurpose = "session-v1" | "login-v1";

const encoder = new TextEncoder();

/** HKDF-SHA-256 from AUTH_SECRET; the secret must be at least 32 characters (generate it with `openssl rand -base64 32`). */
export async function deriveKey(secret: string, purpose: SealPurpose): Promise<Uint8Array> {
  if (!secret || secret.length < 32) throw new Error("AUTH_SECRET must be set and at least 32 characters (ADR 0009).");
  const base = await crypto.subtle.importKey("raw", encoder.encode(secret), "HKDF", false, ["deriveBits"]);
  const bits = await crypto.subtle.deriveBits(
    { name: "HKDF", hash: "SHA-256", salt: encoder.encode("sonstellation"), info: encoder.encode(purpose) },
    base,
    256,
  );
  return new Uint8Array(bits);
}

/** Encrypts and authenticates (JWE dir + A256GCM) a payload that expires after `maxAgeSeconds`. */
export async function seal(payload: Record<string, unknown>, key: Uint8Array, maxAgeSeconds: number, now = Date.now()): Promise<string> {
  const iat = Math.floor(now / 1000);
  return new EncryptJWT(payload)
    .setProtectedHeader({ alg: "dir", enc: "A256GCM" })
    .setIssuedAt(iat)
    .setExpirationTime(iat + maxAgeSeconds)
    .encrypt(key);
}

/** The payload, or null when the value was tampered with, sealed with another key, or has expired. */
export async function unseal<T>(sealed: string | undefined | null, key: Uint8Array, now = Date.now()): Promise<T | null> {
  if (!sealed) return null;
  try {
    const { payload } = await jwtDecrypt(sealed, key, { currentDate: new Date(now), clockTolerance: 0 });
    return payload as T;
  } catch {
    return null;
  }
}

/** Stays below the ~4,096-byte cookie limit including name and attributes. */
export const CHUNK_SIZE = 3800;
export const MAX_CHUNKS = 5;

/** Splits a sealed value into named cookie values: name.0, name.1, … */
export function toChunks(name: string, value: string): Array<[string, string]> {
  const parts: Array<[string, string]> = [];
  for (let i = 0; i * CHUNK_SIZE < value.length; i++) parts.push([`${name}.${i}`, value.slice(i * CHUNK_SIZE, (i + 1) * CHUNK_SIZE)]);
  if (parts.length > MAX_CHUNKS) throw new Error(`Session too large (${value.length} characters).`);
  return parts;
}

/** Joins name.0 … name.n back together; stops at the first gap. Undefined when there is no name.0. */
export function fromChunks(name: string, get: (cookieName: string) => string | undefined): string | undefined {
  let value = "";
  for (let i = 0; i < MAX_CHUNKS; i++) {
    const part = get(`${name}.${i}`);
    if (part === undefined) break;
    value += part;
  }
  return value || undefined;
}

/** Every chunk name that may exist, so sign-out and re-sealing remove stale chunks of a longer earlier value. */
export function chunkNames(name: string): string[] {
  return Array.from({ length: MAX_CHUNKS }, (_, i) => `${name}.${i}`);
}

/**
 * Open-redirect guard for `returnTo` after sign-in and sign-out: only a path on this site. Rejects absolute and protocol-relative URLs,
 * backslash tricks and control characters; anything else falls back to `fallback`.
 */
export function safeReturnTo(raw: string | null | undefined, fallback: string): string {
  if (!raw || raw.length > 512) return fallback;
  if (!raw.startsWith("/") || raw.startsWith("//") || raw.startsWith("/\\")) return fallback;
  if (/[\u0000-\u001f\u007f\\]/.test(raw)) return fallback;
  try {
    const url = new URL(raw, "http://sonstellation.invalid");
    const path = url.pathname + url.search;
    // Check the normalised path again: "/.//evil.example" becomes "//evil.example", which a browser reads as another host.
    if (url.origin !== "http://sonstellation.invalid" || path.startsWith("//") || path.includes("\\")) return fallback;
    return path;
  } catch {
    return fallback;
  }
}

/** Realm roles from an access-token payload (claim `roles`, ADR 0004 §4). For the UI only: the API checks the role itself. */
export function rolesOf(claims: Record<string, unknown>): string[] {
  const roles = claims.roles;
  return Array.isArray(roles) ? roles.filter((r): r is string => typeof r === "string") : [];
}

export const ADMIN_ROLE = "sonstellation-admin";
