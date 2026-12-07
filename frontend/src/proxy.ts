import createMiddleware from "next-intl/middleware";
import { NextResponse, type NextRequest } from "next/server";
import { routing } from "./i18n/routing";
import { authEnv, needsRefresh, readSession, refreshOrKeep, writeSession } from "./lib/auth/session";
import { installationPhase } from "./lib/setup-server";

// Locale negotiation and prefixing (ADR 0012).
const intl = createMiddleware(routing);

/** Pages that call the API with the visitor's access token (ADR 0004): the admin screen (FR-110), my maps and a map (FR-091). */
const SIGNED_IN_PAGES = /^\/(?:en|nl)\/(?:admin|me|map)(?:\/|$)/;

/** Pages that stay reachable before setup is completed (D-49): the setup screen itself and the administration guide it links to. */
const SETUP_EXEMPT = /^\/(?:(?:en|nl)\/)?(?:setup|help\/administration)(?:\/|$)/;

/**
 * D-49 / ADR 0018 "Slice 4.2": until the first-run setup is completed every page leads to it (the locale is negotiated on /setup). The API's
 * public status decides; once it says completed this process never asks again. When the API cannot be asked the page loads as usual.
 */
async function setupRedirect(request: NextRequest): Promise<NextResponse | null> {
  if ((request.method !== "GET" && request.method !== "HEAD") || SETUP_EXEMPT.test(request.nextUrl.pathname)) return null;
  const phase = await installationPhase();
  if (phase !== "not_started" && phase !== "in_progress") return null;
  const env = authEnv();
  const target = env ? new URL("/setup", env.publicUrl) : new URL("/setup", request.nextUrl);
  const response = NextResponse.redirect(target, 307);
  response.headers.set("Cache-Control", "no-store");
  return response;
}

/**
 * ADR 0004 §8 / D-29: server components cannot write cookies, so a page load whose access token is about to expire is refreshed here and
 * answered with a redirect to the same URL; the browser repeats the request with the new session cookie. A refused refresh ends the session
 * once the access token has expired (see refreshOrKeep).
 * Server actions (POST) refresh themselves.
 */
export default async function proxy(request: NextRequest) {
  const setup = await setupRedirect(request);
  if (setup) return setup;

  const env = authEnv();
  if (env && request.method === "GET" && SIGNED_IN_PAGES.test(request.nextUrl.pathname)) {
    const session = await readSession(request.cookies, env);
    if (session && needsRefresh(session)) {
      // The same page on the public URL (behind a proxy or in the standalone server, nextUrl carries the internal host).
      const target = new URL(request.nextUrl.pathname + request.nextUrl.search, env.publicUrl);
      const response = NextResponse.redirect(target, 303);
      response.headers.set("Cache-Control", "no-store");
      await writeSession(response.cookies, env, await refreshOrKeep(session));
      return response;
    }
  }

  return intl(request);
}

export const config = {
  matcher: "/((?!api|_next|_vercel|.*\\..*).*)",
};
