import createMiddleware from "next-intl/middleware";
import { NextResponse, type NextRequest } from "next/server";
import { routing } from "./i18n/routing";
import { authEnv, needsRefresh, readSession, refreshOrKeep, writeSession } from "./lib/auth/session";

// Locale negotiation and prefixing (ADR 0012).
const intl = createMiddleware(routing);

/** Pages that call the API with the visitor's access token (ADR 0004): the admin screen (FR-110), my maps and a map (FR-091). */
const SIGNED_IN_PAGES = /^\/(?:en|nl)\/(?:admin|me|map)(?:\/|$)/;

/**
 * ADR 0004 §8 / D-29: server components cannot write cookies, so a page load whose access token is about to expire is refreshed here and
 * answered with a redirect to the same URL; the browser repeats the request with the new session cookie. A refused refresh ends the session
 * once the access token has expired (see refreshOrKeep).
 * Server actions (POST) refresh themselves.
 */
export default async function proxy(request: NextRequest) {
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
