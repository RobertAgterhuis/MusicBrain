import createMiddleware from "next-intl/middleware";
import { hasLocale } from "next-intl";
import { NextResponse, type NextRequest } from "next/server";
import en from "../messages/en.json";
import nl from "../messages/nl.json";
import { routing } from "./i18n/routing";
import { authEnv, needsRefresh, readSession, refreshOrKeep, writeSession } from "./lib/auth/session";
import { setupGate, STARTING_RETRY_SECONDS, startingPage } from "./lib/setup-gate";
import { installationPhase } from "./lib/setup-server";

// Locale negotiation and prefixing (ADR 0012).
const intl = createMiddleware(routing);

/** Pages that call the API with the visitor's access token (ADR 0004): the admin screen (FR-110), my maps and a map (FR-091). */
const SIGNED_IN_PAGES = /^\/(?:en|nl)\/(?:admin|me|map)(?:\/|$)/;

const STARTING = { en: en.setup.starting, nl: nl.setup.starting };

/** The locale of the path, else the first supported one the browser asks for, else the default. */
function requestLocale(request: NextRequest): keyof typeof STARTING {
  const fromPath = request.nextUrl.pathname.split("/")[1] ?? "";
  if (hasLocale(routing.locales, fromPath)) return fromPath;
  for (const part of (request.headers.get("accept-language") ?? "").split(",")) {
    const tag = part.split(";")[0]?.trim().slice(0, 2).toLowerCase() ?? "";
    if (hasLocale(routing.locales, tag)) return tag;
  }
  return routing.defaultLocale;
}

/**
 * D-49 / ADR 0018 "Slice 4.2" and "Review of 4.2": until the first-run setup is completed every page leads to it (the locale is negotiated
 * on /setup; the visitor stays on the name they used, not the public URL — setup answers only under localhost). The API's public
 * status decides; once it says completed this process never asks again. While the API cannot say, a page waits (503, reloads itself):
 * the app is never served on a guess (C-L3, C-M3).
 */
async function setupResponse(request: NextRequest): Promise<Response | null> {
  const outcome = setupGate(await installationPhase(), request.method, request.nextUrl.pathname);
  if (outcome === "pass") return null;
  if (outcome === "redirect") {
    // Against the request's own URL: Next.js answers a same-host redirect with a relative Location.
    const response = NextResponse.redirect(new URL("/setup", request.nextUrl), 307);
    response.headers.set("Cache-Control", "no-store");
    return response;
  }
  const locale = requestLocale(request);
  return new Response(request.method === "HEAD" ? null : startingPage(locale, STARTING[locale]), {
    status: 503,
    headers: {
      "Content-Type": "text/html; charset=utf-8",
      "Cache-Control": "no-store",
      "Retry-After": String(STARTING_RETRY_SECONDS),
      "X-Robots-Tag": "noindex",
    },
  });
}

/**
 * ADR 0004 §8 / D-29: server components cannot write cookies, so a page load whose access token is about to expire is refreshed here and
 * answered with a redirect to the same URL; the browser repeats the request with the new session cookie. A refused refresh ends the session
 * once the access token has expired (see refreshOrKeep).
 * Server actions (POST) refresh themselves.
 */
export default async function proxy(request: NextRequest) {
  const setup = await setupResponse(request);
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
