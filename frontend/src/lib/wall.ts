// D-58 / ADR 0004 amendment "Sign-in wall": rule sign-in-wall-v1. The whole app needs a session; this module is the one place that says
// which paths do not. Pure functions (the proxy loads this module: no Node-only imports), exhaustively tested in test/wall.test.ts.
//
// Deny by default: a path is open only when the list below names it, in exactly the form the router serves it. Anything else is
// closed — a page added tomorrow, and equally a listed path in another dress (other case, a trailing or doubled slash, dot segments,
// percent-encoding, a backslash, a path parameter, a file extension). The router may still map such a path to a page; the wall then
// asked for a session first. So a mistake in this list can only close too much, never open too much.
import { safeReturnTo } from "@/lib/auth/return-to";

export type WallLocale = "en" | "nl";

export type WallRoute = {
  /** open: served to anyone. entry: the sign-in screen without a session, the landing with one. session: needs a session. */
  access: "open" | "entry" | "session";
  /** What a refusal looks like: a page is sent to the sign-in screen; a BFF-style request answers 401; a file is only ever open. */
  kind: "page" | "api" | "asset";
  /** The language prefix of a page path; null for a path without one (and for routes and files). */
  locale: WallLocale | null;
};

const READ = new Set(["GET", "HEAD"]);

/** Printable ASCII without `%`, `\`, `;` and space, no empty segment, no dot segment: a path that means what it says to every reader. */
function isPlain(pathname: string): boolean {
  if (!pathname.startsWith("/") || !/^[\x21-\x7e]*$/.test(pathname) || /[%\\;]/.test(pathname)) return false;
  return (
    pathname === "/" ||
    !pathname
      .split("/")
      .slice(1)
      .some((segment) => segment === "" || segment === "." || segment === "..")
  );
}

/** Pages served without a session, without their language prefix (the prefix is optional: next-intl redirects a path without one). */
const OPEN_PAGES: readonly RegExp[] = [
  // Help (D-55): the index, a guide, the glossary, the release notes and the search index (a route handler under the same folder).
  /^\/help(?:\/[a-z0-9-]+)?$/,
  // A map shared through its secret link (D-41): the API's token shape, 22 base64url characters.
  /^\/shared\/[A-Za-z0-9_-]{22}$/,
  // First-run setup: its own loopback rules decide (setup-access-v3), and it answers 404 once setup is completed.
  /^\/setup$/,
  // Where the browser lands after "delete my account", and the sign-in screen itself.
  /^\/goodbye$/,
  /^\/sign-in$/,
];

/** Route handlers that answer anyone, each with the methods it has. */
const OPEN_ROUTES: ReadonlyArray<readonly [RegExp, ReadonlySet<string> | null]> = [
  // Container liveness (ADR 0015 §5): no dependencies, no data.
  [/^\/api\/health$/, READ],
  // "Am I signed in?" for the header on the open pages: read from the caller's own cookie, never a token in the answer. Without a
  // session the API is not asked; with one, only what the user list gives that session (D-60).
  [/^\/api\/account$/, new Set(["GET"])],
  // Sign-in, its callback and sign-out (the sign-out answer is the page that continues to the provider).
  [/^\/api\/auth\/login$/, new Set(["GET"])],
  [/^\/api\/auth\/callback\/keycloak$/, new Set(["GET"])],
  [/^\/api\/auth\/logout$/, new Set(["POST"])],
  // The setup wizard's routes, every method: the route itself applies setup-access-v3 and setup-origin-v2 first.
  [/^\/api\/setup(?:\/[A-Za-z0-9_-]+)+$/, null],
];

/** Files served without a session (GET and HEAD). */
const OPEN_FILES: readonly RegExp[] = [
  /^\/favicon\.ico$/,
  /^\/icon\.svg$/,
  /^\/robots\.txt$/,
  // The help's screenshots (served as files; the image optimiser /_next/image is not used and stays closed).
  /^\/help\/(?:en|nl)\/[a-z0-9-]+\.png$/,
  // The build's own files. The proxy's matcher already skips them; listed so the two agree.
  /^\/_next\/static\/[A-Za-z0-9_.~()@!,=+[\]/-]+$/,
];

/** `next dev` only: the development server's own endpoints (hot reload, the error overlay, its fonts). Nothing of the app. */
const DEV_ONLY: readonly RegExp[] = [/^\/_next\/webpack-hmr$/, /^\/__nextjs[A-Za-z0-9_.~/-]*$/];

/** Rule sign-in-wall-v1: what the wall does with a request for `pathname` (as received, not decoded). */
export function classify(method: string, pathname: string, options: { dev?: boolean } = {}): WallRoute {
  const read = READ.has(method);
  const prefix = /^\/(en|nl)(?=\/|$)/.exec(pathname);
  const locale = (prefix?.[1] ?? null) as WallLocale | null;
  const isApi = /^\/api(?:\/|$)/i.test(pathname);
  // A change (and anything else that is not a page load) is refused like a BFF call: 401, never a redirect to HTML.
  const closed: WallRoute = { access: "session", kind: isApi || !read ? "api" : "page", locale: isApi ? null : locale };
  if (!isPlain(pathname)) return closed;

  if (options.dev && DEV_ONLY.some((pattern) => pattern.test(pathname))) return { access: "open", kind: "asset", locale: null };

  for (const [pattern, methods] of OPEN_ROUTES) {
    if (pattern.test(pathname)) return methods === null || methods.has(method) ? { access: "open", kind: "api", locale: null } : closed;
  }
  // A server action can be posted to any page: only reading an open page or file is open.
  if (!read) return closed;
  if (OPEN_FILES.some((pattern) => pattern.test(pathname))) return { access: "open", kind: "asset", locale: null };

  const rest = prefix ? pathname.slice(prefix[0].length) : pathname;
  // "/" only redirects to a language; "/en" and "/nl" are the entry.
  if (rest === "" || rest === "/") return { access: prefix ? "entry" : "open", kind: "page", locale };
  if (OPEN_PAGES.some((pattern) => pattern.test(rest))) return { access: "open", kind: "page", locale };
  return closed;
}

export type WallOutcome = "pass" | "sign-in-screen" | "to-sign-in" | "unauthorized";

/** What the proxy does, given the class of the path and whether the request carries a valid session. */
export function wallOutcome(route: WallRoute, hasSession: boolean): WallOutcome {
  if (route.access === "open" || hasSession) return "pass";
  if (route.access === "entry") return "sign-in-screen";
  return route.kind === "page" ? "to-sign-in" : "unauthorized";
}

const DEFAULT_LOCALE: WallLocale = "en";

/** The router's own cache-busting parameter: never part of the address a visitor comes back to. */
const ROUTER_PARAM = "_rsc";

/**
 * Where a page request without a session goes: the sign-in screen in the page's language, with the page (path and query string, FR-070)
 * as `returnTo` — only when it is a plain path on this site (the open-redirect guard of the session module, ADR 0004).
 */
export function signInPath(locale: WallLocale | null, pathname: string, search: string): string {
  const entry = `/${locale ?? DEFAULT_LOCALE}`;
  // The query string as it was sent, minus the router's parameter: nothing is re-encoded, so the page reads the same state again.
  const kept = search
    .replace(/^\?/, "")
    .split("&")
    .filter((part) => part !== "" && part !== ROUTER_PARAM && !part.startsWith(`${ROUTER_PARAM}=`));
  const back = safeReturnTo(pathname + (kept.length > 0 ? `?${kept.join("&")}` : ""), entry);
  return back === entry ? entry : `${entry}?returnTo=${encodeURIComponent(back)}`;
}

/**
 * Where the header's own "Sign in" link comes back to: the page it is on — except on the sign-in screen, where it continues to the page
 * sign-in is for (in the screen's language), like the screen's own button.
 */
export function headerReturnTo(pathname: string, search: string): string {
  const screen = /^\/(en|nl)(?:\/sign-in)?$/.exec(pathname);
  if (!screen) return pathname + search;
  const locale = screen[1] as WallLocale;
  const back = entryReturnTo(new URLSearchParams(search));
  return back === null ? `/${locale}` : inLocale(back, locale);
}

/** A page path in another language: the prefix swapped, everything else as it is. A path without a prefix stays as it is. */
export function inLocale(path: string, locale: WallLocale): string {
  return path.replace(/^\/(?:en|nl)(?=[/?]|$)/, `/${locale}`);
}

/**
 * The page the sign-in screen continues to after sign-in, from its own `returnTo` parameter: a plain path on this site that is a page
 * behind the wall. Null for anything else — the entry itself, the sign-in screen (no loop), a route handler, another site.
 */
export function entryReturnTo(query: URLSearchParams): string | null {
  const back = safeReturnTo(query.get("returnTo"), "");
  if (!back) return null;
  const pathname = back.split("?")[0] ?? "";
  if (!isPlain(pathname) || /^\/(?:api|_next)(?:\/|$)/i.test(pathname)) return null;
  if (/^(?:\/(?:en|nl))?(?:\/sign-in)?\/?$/.test(pathname)) return null;
  return back;
}
