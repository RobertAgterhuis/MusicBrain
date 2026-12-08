import createMiddleware from "next-intl/middleware";
import { hasLocale } from "next-intl";
import { NextResponse, type NextRequest } from "next/server";
import en from "../messages/en.json";
import nl from "../messages/nl.json";
import { routing } from "./i18n/routing";
import { accessGate, noAccessLocale } from "./lib/access";
import { accessFor } from "./lib/access-server";
import { accessToken, authEnv, cookieOptions, readSession, writeSession, type AuthEnv, type Session } from "./lib/auth/session";
import { upkeep } from "./lib/auth/upkeep";
import { problem } from "./lib/bff";
import { clientIpHeader } from "./lib/client-ip";
import { setupGate, STARTING_RETRY_SECONDS, startingPage } from "./lib/setup-gate";
import { installationPhase } from "./lib/setup-server";
import { classify, entryReturnTo, signInPath, wallOutcome, type WallRoute } from "./lib/wall";

// Locale negotiation and prefixing (ADR 0012).
const intl = createMiddleware(routing);

/**
 * The paths next-intl and the setup gate handle: pages. Not route handlers, Next's own paths or anything with a dot (files) — the
 * proxy's matcher before D-58, kept as it was so both behave exactly as before; the wall below runs on every path.
 */
const PAGE_PATH = /^\/(?!api|_next|_vercel|.*\..*).*$/;

const DEV = process.env.NODE_ENV !== "production";

/** The `code` of a 403 that means "the user list gives you nothing" — the API's own word for it. */
const NO_ACCESS_CODE = "no_access";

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

type CookieWrite = [name: string, value: string, options: ReturnType<typeof cookieOptions>];

/** The session cookie as writeSession would write it (sealed once), to put on the request going on and on the response. */
async function sessionCookies(env: AuthEnv, session: Session | null): Promise<CookieWrite[]> {
  const writes: CookieWrite[] = [];
  await writeSession({ set: (name, value, options) => writes.push([name, value, options]) }, env, session);
  return writes;
}

type Kept = { session: Session | null; forward: CookieWrite[]; answer: CookieWrite[] };
const NO_SESSION: Kept = { session: null, forward: [], answer: [] };

/**
 * The request's session, kept fresh (ADR 0004 §8, D-58): server components cannot write cookies, so a token that is about to expire
 * is refreshed here — once per refresh token in this process (lib/auth/upkeep.ts). `forward` goes onto the request as the page or
 * route handler will see it, `answer` to the browser. An expired session whose refresh fails is no session.
 */
async function keptSession(request: NextRequest, env: AuthEnv): Promise<Kept> {
  const current = await readSession(request.cookies, env);
  if (!current) return NO_SESSION;
  const { session, write } = await upkeep(current);
  if (write === "new") {
    const cookies = await sessionCookies(env, session);
    return { session, forward: cookies, answer: cookies };
  }
  if (session) return { session, forward: [], answer: [] };
  // No session any more: nothing downstream may read the stale cookie; the browser's copy goes only when the provider refused it.
  const cleared = await sessionCookies(env, null);
  return { session: null, forward: cleared, answer: write === "clear" ? cleared : [] };
}

function forwardCookies(request: NextRequest, writes: CookieWrite[]): void {
  for (const [name, value, options] of writes) {
    if (options.maxAge === 0) request.cookies.delete(name);
    else request.cookies.set(name, value);
  }
}

function answerCookies<T extends NextResponse>(response: T, writes: CookieWrite[]): T {
  for (const [name, value, options] of writes) response.cookies.set(name, value, options);
  return response;
}

/**
 * Never in a search index, and a page never from a shared cache: what is behind the wall, and every answer of the wall itself. A BFF
 * route keeps the Cache-Control it sets itself (each already answers private or no-store; the narration stream adds no-transform).
 */
function closedHeaders<T extends Response>(response: T, kind: WallRoute["kind"] = "page"): T {
  if (kind === "page") response.headers.set("Cache-Control", "private, no-store");
  response.headers.set("X-Robots-Tag", "noindex, nofollow");
  return response;
}

/** A redirect on the name the visitor used (Next.js answers a same-host redirect with a relative Location). */
function redirectTo(request: NextRequest, path: string): NextResponse {
  return closedHeaders(NextResponse.redirect(new URL(path, request.nextUrl), 307));
}

/** The request as it is now (cookies included) goes on to the page or route handler. */
function goOn(request: NextRequest, route: WallRoute): NextResponse {
  return route.kind === "page" && PAGE_PATH.test(request.nextUrl.pathname)
    ? intl(request)
    : NextResponse.next({ request: { headers: request.headers } });
}

/**
 * The sign-in screen at the entry (D-58): the address stays /en or /nl, the page is /[locale]/sign-in. The entry has two faces, so
 * neither is cached by anyone but the browser that asked; with a returnTo it is not for a search index either.
 */
function signInScreen(request: NextRequest, locale: string): NextResponse {
  const target = new URL(`/${locale}/sign-in${request.nextUrl.search}`, request.url);
  const response = NextResponse.rewrite(target, { request: { headers: request.headers } });
  // next-intl remembers the language in a cookie; keep that for the screen it did not get to serve.
  for (const cookie of intl(request).cookies.getAll()) response.cookies.set(cookie);
  response.headers.set("Cache-Control", "private, no-store");
  response.headers.set("Vary", "Cookie");
  if (request.nextUrl.searchParams.size > 0) response.headers.set("X-Robots-Tag", "noindex, nofollow");
  return response;
}

const SIGN_IN_PAGE = /^\/(en|nl)\/sign-in$/;

/** The page that reloads itself while the API cannot answer (as before setup's status is known): never the app on a guess. */
function waitingPage(request: NextRequest): NextResponse {
  const locale = requestLocale(request);
  return new NextResponse(request.method === "HEAD" ? null : startingPage(locale, STARTING[locale]), {
    status: 503,
    headers: {
      "Content-Type": "text/html; charset=utf-8",
      "Cache-Control": "no-store",
      "Retry-After": String(STARTING_RETRY_SECONDS),
      "X-Robots-Tag": "noindex",
    },
  });
}

/** A refusal of a BFF-style request as problem+json; `code` is what the browser's own code may branch on. */
function refusal(request: NextRequest, status: number, title: string, code?: string): NextResponse {
  const body = JSON.stringify({ type: "about:blank", title, status, ...(code ? { code } : {}) });
  return closedHeaders(
    new NextResponse(request.method === "HEAD" ? null : body, {
      status,
      headers: { "Content-Type": "application/problem+json", "Cache-Control": "no-store" },
    }),
    "api",
  );
}

/**
 * Rule access-gate-v1 (D-60, D-64, ADR 0021), after the wall let a session through: what the user list gives it. Null = go on. Without
 * access a page request is answered with the no-access page in its place — a rewrite with status 403, the address stays, so there is
 * nothing to loop on — and anything else with 403 problem+json (`code: no_access`). The same answer whether the person is not on the
 * list or disabled: the API does not say which. While the API cannot say, 503: nobody is shown the app, or "no access", on a guess.
 * The no-access page itself asks afresh, so somebody who was given access a moment ago is not kept on it by a remembered answer.
 */
async function accessResponse(request: NextRequest, route: WallRoute, session: Session | null): Promise<NextResponse | null> {
  // What the wall calls open is never asked about: help, shared maps, setup, the auth routes, goodbye, health.
  if (route.access === "open") return null;
  const { pathname } = request.nextUrl;
  const token = accessToken(session);
  const onNoAccessPage = route.kind === "page" && noAccessLocale(pathname) !== null;
  const answer = token ? await accessFor(token, clientIpHeader(request.headers), { fresh: onNoAccessPage }) : null;
  switch (accessGate(route, pathname, answer)) {
    case "pass":
      return null;
    case "to-entry":
      return redirectTo(request, `/${noAccessLocale(pathname) ?? requestLocale(request)}`);
    case "forbidden":
      return refusal(request, 403, "No access.", NO_ACCESS_CODE);
    case "unavailable":
      return refusal(request, 503, "Unavailable.");
    case "unavailable-page":
      return waitingPage(request);
    case "no-access-page": {
      const locale = route.locale ?? requestLocale(request);
      const response = NextResponse.rewrite(new URL(`/${locale}/no-access`, request.url), {
        status: 403,
        request: { headers: request.headers },
      });
      // next-intl remembers the language in a cookie; keep that for the page it did not get to serve.
      if (PAGE_PATH.test(pathname)) for (const cookie of intl(request).cookies.getAll()) response.cookies.set(cookie);
      response.headers.set("Vary", "Cookie");
      return closedHeaders(response);
    }
  }
}

/**
 * Rule sign-in-wall-v1 (D-58, ADR 0004 amendment "Sign-in wall"), after the setup gate: every page and every BFF route needs a valid
 * session unless lib/wall.ts names it. Without one a page request goes to the sign-in screen with the page as returnTo, anything else
 * answers 401 problem+json. Nothing is rendered and no API call is made for a visitor the wall refuses.
 */
export default async function proxy(request: NextRequest) {
  const { pathname } = request.nextUrl;
  if (PAGE_PATH.test(pathname)) {
    const setup = await setupResponse(request);
    if (setup) return setup;
  }

  const route = classify(request.method, pathname, { dev: DEV });
  if (route.kind === "asset") return NextResponse.next();
  const signIn = route.access === "open" ? SIGN_IN_PAGE.exec(pathname) : null;
  // Open pages and routes never look at the session — except the two that say who is signed in.
  if (route.access === "open" && !signIn && pathname !== "/api/account") return goOn(request, route);

  const env = authEnv();
  const kept = env ? await keptSession(request, env) : NO_SESSION;
  forwardCookies(request, kept.forward);
  const respond = <T extends NextResponse>(response: T) => answerCookies(response, kept.answer);

  if (signIn) {
    // The screen under its own address: with a session there is nothing to sign in to.
    const locale = signIn[1] as string;
    if (kept.session) return respond(redirectTo(request, entryReturnTo(request.nextUrl.searchParams) ?? `/${locale}`));
    return respond(goOn(request, route));
  }
  if (route.access === "open") return respond(goOn(request, route));

  switch (wallOutcome(route, kept.session !== null)) {
    case "unauthorized": {
      // The same words for every closed path: the answer says nothing about what exists behind the wall.
      const refused = problem(401, "Sign in first.");
      const body = request.method === "HEAD" ? null : refused.body;
      return respond(closedHeaders(new NextResponse(body, { status: 401, headers: refused.headers }), "api"));
    }
    case "to-sign-in":
      return respond(redirectTo(request, signInPath(route.locale ?? requestLocale(request), pathname, request.nextUrl.search)));
    case "sign-in-screen":
      return respond(signInScreen(request, route.locale as string));
    case "pass": {
      // Rule access-gate-v1 (D-60, D-64): a session is not access — the user list decides, and the API is asked what it says.
      const refused = await accessResponse(request, route, kept.session);
      if (refused) return respond(refused);
      if (route.access === "entry") {
        // Signed in on the sign-in screen's address (another tab, the back button): on to the page sign-in was for.
        const back = entryReturnTo(request.nextUrl.searchParams);
        if (back) return respond(redirectTo(request, back));
        const landing = goOn(request, route);
        landing.headers.set("Cache-Control", "private, no-store");
        landing.headers.set("Vary", "Cookie");
        return respond(landing);
      }
      return respond(closedHeaders(goOn(request, route), route.kind));
    }
  }
}

export const config = {
  // Everything but the build's static files: a path the proxy does not see is a path around the wall.
  matcher: "/((?!_next/static/).*)",
};
