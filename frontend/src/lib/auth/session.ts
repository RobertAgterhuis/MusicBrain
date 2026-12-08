// ADR 0004 / D-29: the only module that touches tokens. Authorisation code + PKCE with openid-client (confidential client); tokens live in
// an encrypted HttpOnly cookie and never reach browser JavaScript. Server components read the session; only route handlers, server actions
// and the proxy write it (Next.js lets only those set cookies).
import * as oidc from "openid-client";
import { decodeJwt } from "jose";
import { cookies } from "next/headers";
import { ADMIN_ROLE, chunkNames, deriveKey, fromChunks, rolesOf, seal, toChunks, unseal } from "@/lib/auth/seal";

export type Session = {
  sub: string;
  name: string | null;
  roles: string[];
  accessToken: string;
  /** Epoch seconds. */
  accessExpiresAt: number;
  refreshToken: string | null;
  idToken: string | null;
};

export type LoginTransaction = { verifier: string; state: string; nonce: string; returnTo: string };

const SESSION_NAME = "sst_session";
const LOGIN_NAME = "sst_login";

/**
 * Cookie names. On https they carry the `__Host-` prefix: the browser then insists on Secure, Path=/ and no Domain, so a sibling
 * subdomain cannot plant a session of its own (cookie tossing). Plain http is only accepted for a local AUTH_URL (see authEnv).
 */
export function sessionCookie(env: AuthEnv): string {
  return env.publicUrl.protocol === "https:" ? `__Host-${SESSION_NAME}` : SESSION_NAME;
}

export function loginCookie(env: AuthEnv): string {
  return env.publicUrl.protocol === "https:" ? `__Host-${LOGIN_NAME}` : LOGIN_NAME;
}

const LOCAL_HOSTS = ["localhost", "127.0.0.1", "[::1]"];
/** Matches the realm's SSO session maximum (10 h); the refresh token decides earlier. */
const SESSION_MAX_AGE = 36_000;
const LOGIN_MAX_AGE = 600;
/** Refresh this long before the access token expires (the API allows 60 s clock skew, ADR 0004 §2). */
export const REFRESH_MARGIN_SECONDS = 60;

export type AuthEnv = { issuer: URL; clientId: string; clientSecret: string; secret: string; publicUrl: URL };

/** All of AUTH_URL, AUTH_SECRET, AUTH_KEYCLOAK_ID, AUTH_KEYCLOAK_SECRET and AUTH_KEYCLOAK_ISSUER, or null when sign-in is not configured. */
export function authEnv(): AuthEnv | null {
  const { AUTH_URL, AUTH_SECRET, AUTH_KEYCLOAK_ID, AUTH_KEYCLOAK_SECRET, AUTH_KEYCLOAK_ISSUER } = process.env;
  if (!AUTH_URL || !AUTH_SECRET || !AUTH_KEYCLOAK_ID || !AUTH_KEYCLOAK_SECRET || !AUTH_KEYCLOAK_ISSUER) return null;
  const publicUrl = new URL(AUTH_URL);
  // Session cookies without Secure only on this machine: a public http AUTH_URL is a configuration error, not a fallback.
  if (publicUrl.protocol !== "https:" && !LOCAL_HOSTS.includes(publicUrl.hostname)) {
    throw new Error("AUTH_URL must be https unless it is localhost (ADR 0004).");
  }
  return {
    issuer: new URL(AUTH_KEYCLOAK_ISSUER),
    clientId: AUTH_KEYCLOAK_ID,
    clientSecret: AUTH_KEYCLOAK_SECRET,
    secret: AUTH_SECRET,
    publicUrl,
  };
}

export function requireAuthEnv(): AuthEnv {
  const env = authEnv();
  if (!env) throw new Error("Sign-in is not configured: set AUTH_URL, AUTH_SECRET and AUTH_KEYCLOAK_* (see .env.example).");
  return env;
}

/**
 * AUTH_KEYCLOAK_INTERNAL_URL (slice 4.2, Docker Compose): the issuer's origin as the browser sees it (http://localhost:8081) is not this
 * server's — inside the web container Keycloak is http://keycloak:8080. Server-side calls to the issuer's origin go to the internal origin
 * instead; the issuer, the tokens and the browser's redirects stay as they are. Only an exact origin match is rewritten.
 */
export function toInternalUrl(url: string, issuer: URL, internal: URL | null): string {
  if (!internal) return url;
  const target = new URL(url);
  if (target.origin !== issuer.origin) return url;
  target.protocol = internal.protocol;
  target.host = internal.host;
  return target.toString();
}

/** The internal origin from the environment, or null; anything but a plain http(s) origin fails loudly. */
export function internalIssuerOrigin(raw: string | undefined = process.env.AUTH_KEYCLOAK_INTERNAL_URL): URL | null {
  if (!raw) return null;
  const url = new URL(raw);
  if ((url.protocol !== "http:" && url.protocol !== "https:") || url.pathname !== "/" || url.search || url.hash || url.username) {
    throw new Error("AUTH_KEYCLOAK_INTERNAL_URL must be an origin such as http://keycloak:8080 (ADR 0004).");
  }
  return url;
}

let configuration: Promise<oidc.Configuration> | null = null;

/** Discovery once per process; a failed discovery is retried on the next call. */
export function oidcConfiguration(): Promise<oidc.Configuration> {
  if (!configuration) {
    const env = requireAuthEnv();
    // Plain http only for a local issuer (Keycloak in Docker Compose); anywhere else the issuer must be https.
    const local = env.issuer.protocol === "http:" && LOCAL_HOSTS.includes(env.issuer.hostname);
    configuration = oidc
      .discovery(env.issuer, env.clientId, undefined, oidc.ClientSecretBasic(env.clientSecret), {
        execute: local ? [oidc.allowInsecureRequests] : [],
        timeout: 10,
        ...internalFetch(env.issuer),
      })
      .catch((error: unknown) => {
        configuration = null;
        throw error;
      });
  }
  return configuration;
}

function internalFetch(issuer: URL): { [oidc.customFetch]?: oidc.CustomFetch } {
  const internal = internalIssuerOrigin();
  if (!internal) return {};
  return { [oidc.customFetch]: (url, options) => fetch(toInternalUrl(url, issuer, internal), options as RequestInit) };
}

export function callbackUrl(env: AuthEnv): URL {
  return new URL("/api/auth/callback/keycloak", env.publicUrl);
}

export function cookieOptions(env: AuthEnv, maxAge: number) {
  return { httpOnly: true, sameSite: "lax" as const, secure: env.publicUrl.protocol === "https:", path: "/", maxAge };
}

/** Turns a token response into a session; the roles come from the access token (UI only — the API validates the token itself). */
export function sessionFrom(tokens: oidc.TokenEndpointResponse & oidc.TokenEndpointResponseHelpers, previous?: Session): Session {
  const access = decodeJwt(tokens.access_token);
  const id = tokens.claims();
  const sub = (id?.sub ?? access.sub ?? previous?.sub) as string | undefined;
  if (!sub) throw new Error("Token response without a subject.");
  const name = (id?.preferred_username ?? access.preferred_username ?? previous?.name ?? null) as string | null;
  return {
    sub,
    name,
    roles: rolesOf(access as Record<string, unknown>),
    accessToken: tokens.access_token,
    accessExpiresAt: access.exp ?? Math.floor(Date.now() / 1000) + (tokens.expires_in ?? 60),
    refreshToken: tokens.refresh_token ?? previous?.refreshToken ?? null,
    idToken: tokens.id_token ?? previous?.idToken ?? null,
  };
}

type CookieWriter = { set(name: string, value: string, options: ReturnType<typeof cookieOptions>): unknown };
type CookieReader = { get(name: string): { value: string } | undefined };

export async function writeSession(jar: CookieWriter, env: AuthEnv, session: Session | null): Promise<void> {
  const name = sessionCookie(env);
  const parts = session ? toChunks(name, await seal(session, await deriveKey(env.secret, "session-v1"), SESSION_MAX_AGE)) : [];
  const written = new Set(parts.map(([n]) => n));
  for (const [chunk, value] of parts) jar.set(chunk, value, cookieOptions(env, SESSION_MAX_AGE));
  for (const chunk of chunkNames(name)) if (!written.has(chunk)) jar.set(chunk, "", cookieOptions(env, 0));
}

export async function readSession(jar: CookieReader, env: AuthEnv): Promise<Session | null> {
  const sealed = fromChunks(sessionCookie(env), (n) => jar.get(n)?.value);
  return unseal<Session>(sealed, await deriveKey(env.secret, "session-v1"));
}

/** For server components and server actions: the session, or null when signed out or sign-in is not configured. */
export async function getSession(): Promise<Session | null> {
  const env = authEnv();
  return env ? readSession(await cookies(), env) : null;
}

export function isAdmin(session: Session | null): boolean {
  return session?.roles.includes(ADMIN_ROLE) ?? false;
}

/** The access token while it is still valid (the proxy refreshes it before it expires); null otherwise. */
export function accessToken(session: Session | null, now = Date.now()): string | null {
  return session && session.accessExpiresAt * 1000 > now ? session.accessToken : null;
}

export function needsRefresh(session: Session, now = Date.now()): boolean {
  return session.accessExpiresAt - REFRESH_MARGIN_SECONDS <= Math.floor(now / 1000);
}

/**
 * What a refresh grant came to. `refused`: the provider says the refresh token is no longer good (used before, revoked, session ended) —
 * final. `unavailable`: the provider could not be asked or answered something else; the refresh token may still be good.
 */
export type RefreshResult = { kind: "ok"; session: Session } | { kind: "refused" } | { kind: "unavailable" };

type RefreshGrant = (refreshToken: string) => Promise<oidc.TokenEndpointResponse & oidc.TokenEndpointResponseHelpers>;

const providerGrant: RefreshGrant = async (refreshToken) => oidc.refreshTokenGrant(await oidcConfiguration(), refreshToken);

/** The refresh grant with its reason for failing kept apart (D-58: the proxy clears the cookie only on a refusal). */
export async function refreshResult(session: Session, grant: RefreshGrant = providerGrant): Promise<RefreshResult> {
  if (!session.refreshToken) return { kind: "refused" };
  try {
    return { kind: "ok", session: sessionFrom(await grant(session.refreshToken), session) };
  } catch (error) {
    console.warn(authFailure("refresh", error));
    const e = error as { error?: unknown; cause?: { error?: unknown } } | null;
    return (e?.error ?? e?.cause?.error) === "invalid_grant" ? { kind: "refused" } : { kind: "unavailable" };
  }
}

/** Refresh grant; null when the refresh token is gone or refused (the session then ends). */
export async function refreshed(session: Session): Promise<Session | null> {
  const result = await refreshResult(session);
  return result.kind === "ok" ? result.session : null;
}

/**
 * The refreshed session; when the refresh is refused, the current one as long as its access token is still valid. Two tabs or a page
 * load next to a server action may refresh with the same (rotated) refresh token: the loser must not sign the visitor out while the winner's
 * cookie is still on its way. Once the access token has expired a refused refresh ends the session.
 */
export async function refreshOrKeep(session: Session, now = Date.now(), refresh = refreshed): Promise<Session | null> {
  return (await refresh(session)) ?? (accessToken(session, now) ? session : null);
}

export async function writeLogin(jar: CookieWriter, env: AuthEnv, tx: LoginTransaction): Promise<void> {
  jar.set(loginCookie(env), await seal(tx, await deriveKey(env.secret, "login-v1"), LOGIN_MAX_AGE), cookieOptions(env, LOGIN_MAX_AGE));
}

export async function readLogin(jar: CookieReader, env: AuthEnv): Promise<LoginTransaction | null> {
  return unseal<LoginTransaction>(jar.get(loginCookie(env))?.value, await deriveKey(env.secret, "login-v1"));
}

/**
 * What went wrong in a sign-in step, for the server log only: the error class, openid-client's code and the OAuth error code.
 * Never the message body of a token response, never a token.
 */
export function authFailure(step: string, error: unknown): string {
  const e = error as { name?: string; code?: string; error?: string; cause?: { error?: string } } | null;
  const parts = [e?.name, e?.code, e?.error ?? e?.cause?.error].filter(
    (x): x is string => typeof x === "string" && /^[\w.-]{1,80}$/.test(x),
  );
  return `sign-in ${step} failed: ${parts.join(" ") || "unknown error"}`;
}
