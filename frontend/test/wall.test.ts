// D-58 / ADR 0004 amendment "Sign-in wall": rule sign-in-wall-v1. One pure classifier decides for every path whether it is served
// without a session; whatever it does not name is closed. Security-sensitive code of our own: every class of path, and every way an
// attacker might dress a closed path up as an open one.
import { readFileSync, readdirSync, statSync } from "node:fs";
import { fileURLToPath } from "node:url";
import { describe, expect, it } from "vitest";
import { classify, entryReturnTo, headerReturnTo, inLocale, signInPath, wallOutcome, type WallRoute } from "@/lib/wall";

const MBID = "c8f5272e-8a94-4807-9099-70181e92fc46";
const TOKEN = "abcdefghijklmnopqrstuA";
const get = (path: string): WallRoute => classify("GET", path);

describe("classify (sign-in-wall-v1)", () => {
  it.each([
    // Help: every page, the search index and the screenshots.
    ["/en/help", "page"],
    ["/nl/help", "page"],
    ["/en/help/getting-started", "page"],
    ["/nl/help/administration", "page"],
    ["/en/help/glossary", "page"],
    ["/en/help/releases", "page"],
    ["/en/help/search-index", "page"],
    ["/help", "page"],
    ["/help/administration", "page"],
    ["/help/en/artist.png", "asset"],
    ["/help/nl/admin-source-data.png", "asset"],
    // Shared maps (D-41).
    [`/en/shared/${TOKEN}`, "page"],
    [`/nl/shared/${TOKEN}`, "page"],
    [`/shared/${TOKEN}`, "page"],
    // Setup (its own loopback rules decide in the page and the route), goodbye, the sign-in screen.
    ["/setup", "page"],
    ["/en/setup", "page"],
    ["/nl/setup", "page"],
    ["/en/goodbye", "page"],
    ["/nl/goodbye", "page"],
    ["/en/sign-in", "page"],
    ["/nl/sign-in", "page"],
    // Static files.
    ["/favicon.ico", "asset"],
    ["/icon.svg", "asset"],
    ["/robots.txt", "asset"],
    ["/_next/static/chunks/app.js", "asset"],
    ["/_next/static/media/font.woff2", "asset"],
    // Route handlers that must answer anyone.
    ["/api/health", "api"],
    ["/api/account", "api"],
    ["/api/auth/login", "api"],
    ["/api/auth/callback/keycloak", "api"],
    ["/api/setup/progress", "api"],
    ["/api/setup/jobs/start", "api"],
  ])("serves %s without a session", (path, kind) => {
    expect(get(path)).toMatchObject({ access: "open", kind });
  });

  it.each(["/", "/en", "/nl"])("%s is the entry: the sign-in screen without a session, the landing with one", (path) => {
    expect(get(path)).toMatchObject({ access: path === "/" ? "open" : "entry", kind: "page" });
  });

  it.each([
    "/en/artist/" + MBID,
    "/nl/artist/" + MBID,
    "/en/path",
    "/en/ask",
    "/en/surprise",
    "/en/admin",
    "/en/me/maps",
    "/en/me/account",
    "/en/me/ai",
    "/en/map/" + MBID,
    "/en/bench/sky",
    "/en/something-new",
    "/artist/" + MBID,
    "/admin",
    "/de",
    "/de/help",
    "/en/shared",
    "/en/shared/short",
    `/en/shared/${TOKEN}/more`,
    "/en/setup/more",
    "/en/goodbye/more",
    "/en/help/a/b",
  ])("closes the page %s", (path) => {
    expect(get(path)).toMatchObject({ access: "session", kind: "page" });
  });

  it.each([
    "/api/search",
    "/api/additions",
    "/api/query",
    "/api/narration/path",
    `/api/artists/${MBID}/neighborhood`,
    "/api/me/maps",
    "/api/me/trail",
    "/api/me/export",
    "/api/me/delete",
    "/api/me/consents",
    "/api/me/vault/import",
    "/api/something-new",
    "/api",
    "/api/auth",
    "/api/auth/other",
    "/api/auth/callback",
    "/api/auth/callback/other",
    "/api/health/deep",
    "/api/account/more",
    "/api/setup",
  ])("closes the BFF route %s", (path) => {
    expect(get(path)).toMatchObject({ access: "session", kind: "api" });
  });

  it("keeps a page's locale, and none for a path without one", () => {
    expect(get("/nl/artist/" + MBID).locale).toBe("nl");
    expect(get("/en").locale).toBe("en");
    expect(get("/artist/" + MBID).locale).toBeNull();
    expect(get("/api/search").locale).toBeNull();
  });

  describe("methods", () => {
    it.each(["/en/help", `/en/shared/${TOKEN}`, "/en/goodbye", "/en/sign-in", "/en/setup", "/help/en/artist.png", "/favicon.ico"])(
      "an open page or file %s is open for GET and HEAD only (a server action can be posted to any page)",
      (path) => {
        expect(classify("HEAD", path).access).toBe("open");
        for (const method of ["POST", "PUT", "PATCH", "DELETE", "OPTIONS", "TRACE", "get", ""]) {
          expect(classify(method, path), method).toMatchObject({ access: "session", kind: "api" });
        }
      },
    );

    it("the entry is closed for anything but GET and HEAD", () => {
      expect(classify("HEAD", "/en").access).toBe("entry");
      expect(classify("POST", "/en")).toMatchObject({ access: "session", kind: "api" });
      expect(classify("POST", "/")).toMatchObject({ access: "session", kind: "api" });
    });

    it.each([
      ["GET", "/api/health", true],
      ["HEAD", "/api/health", true],
      ["POST", "/api/health", false],
      ["GET", "/api/account", true],
      ["POST", "/api/account", false],
      ["GET", "/api/auth/login", true],
      ["POST", "/api/auth/login", false],
      ["GET", "/api/auth/callback/keycloak", true],
      ["POST", "/api/auth/callback/keycloak", false],
      ["POST", "/api/auth/logout", true],
      ["GET", "/api/auth/logout", false],
      ["GET", "/api/setup/progress", true],
      ["POST", "/api/setup/finish", true],
      ["DELETE", "/api/setup/jobs/x", true],
    ])("%s %s open: %s", (method, path, open) => {
      expect(classify(method, path).access).toBe(open ? "open" : "session");
    });

    it("a closed page answers a change like a BFF route: 401, never a redirect to HTML", () => {
      expect(classify("POST", "/en/admin")).toMatchObject({ access: "session", kind: "api" });
      expect(classify("POST", "/en/map/" + MBID)).toMatchObject({ access: "session", kind: "api" });
      expect(classify("HEAD", "/en/admin")).toMatchObject({ access: "session", kind: "page" });
    });
  });

  describe("dressed-up paths stay closed", () => {
    it.each([
      // Case: the router is case-sensitive, so is the list.
      "/EN/help",
      "/en/Help",
      "/en/HELP/administration",
      "/API/health",
      "/Api/Auth/Login",
      "/en/Shared/" + TOKEN,
      // Trailing and doubled slashes.
      "/en/help/",
      "/en//help",
      "//en/help",
      "/en/help//administration",
      `/en/shared/${TOKEN}/`,
      "/api/health/",
      "/api//health",
      "/api/setup//x",
      "/api/setup/",
      // Dot segments, encoded or not.
      "/en/help/../admin",
      "/en/help/..%2fadmin",
      "/en/help/%2e%2e/admin",
      "/en/help/./admin",
      "/en/help/..",
      "/en/help/.",
      "/api/setup/../search",
      "/api/setup/..%2Fsearch",
      "/api/setup/%2e%2e/search",
      "/api/auth/callback/keycloak/../../../search",
      "/help/../en/admin",
      "/help/en/../../en/admin",
      "/help/en/..%2f..%2fapi%2fsearch.png",
      "/_next/static/../../en/admin",
      "/_next/static/..%2f..%2fen/admin",
      // Encoded letters: decoded by the router, never by the list.
      "/en/%68elp",
      "/%65n/help",
      "/api/%68ealth",
      "/api/health%00",
      "/api/health%2f",
      "/en/help%2fadministration",
      "/en/help%3fx",
      "/en/help%23x",
      // Backslashes, control characters, spaces, semicolons (path parameters), non-ASCII look-alikes.
      "/en\\help",
      "/en/help\\..\\admin",
      "/en/help\u0000",
      "/en/help\n",
      "/en/help /x",
      "/en/help;x",
      "/api/health;x=1",
      "/api/setup/a;b",
      "/en/hеlp",
      // A file extension opens nothing: only the files the list names.
      "/en/admin.png",
      "/en/artist/x.css",
      "/api/search.json",
      "/favicon.ico/x",
      "/robots.txt.bak",
      "/en/robots.txt",
      "/help/en/artist.png/x",
      "/help/en/artist.html",
      "/help/en/artist.svg",
      "/help/en/.png",
      "/help/x.png",
      "/help/en/a/b.png",
      // Next internals other than the build's static files; the image optimiser is not used and could be asked to fetch a path.
      "/_next",
      "/_next/image",
      "/_next/",
      "/_next/data/build/en/admin.json",
      "/_next/image/x",
      "/_next/imagex",
      "/_next/staticx/a.js",
      "/_next/static",
      "/_vercel/insights",
      "/__nextjs_original-stack-frames",
      // Shared tokens: exactly the API's 22 base64url characters.
      "/en/shared/" + TOKEN.slice(1),
      "/en/shared/" + TOKEN + "A",
      "/en/shared/" + TOKEN.slice(0, 21) + ".",
      "/en/shared/" + TOKEN.slice(0, 21) + "%",
      // Not a path at all.
      "",
      "en/help",
      "http://evil.example/en/help",
    ])("%j", (path) => {
      expect(get(path).access).toBe("session");
    });
  });

  it("opens the development server's own endpoints only when asked to", () => {
    expect(get("/__nextjs_original-stack-frames").access).toBe("session");
    expect(get("/_next/webpack-hmr").access).toBe("session");
    expect(classify("GET", "/__nextjs_original-stack-frames", { dev: true }).access).toBe("open");
    expect(classify("POST", "/__nextjs_original-stack-frames", { dev: true }).access).toBe("open");
    expect(classify("GET", "/_next/webpack-hmr", { dev: true }).access).toBe("open");
    expect(classify("GET", "/__nextjs_font/geist.woff2", { dev: true }).access).toBe("open");
    // Development opens nothing of the app itself.
    expect(classify("GET", "/api/search", { dev: true }).access).toBe("session");
    expect(classify("GET", "/en/admin", { dev: true }).access).toBe("session");
    expect(classify("GET", "/_next/data/x/en/admin.json", { dev: true }).access).toBe("session");
    expect(classify("GET", "/__nextjs/../en/admin", { dev: true }).access).toBe("session");
  });

  it("every screenshot the help ships is open, and nothing else lives in public/", () => {
    const root = fileURLToPath(new URL("../public", import.meta.url));
    const files: string[] = [];
    const walk = (dir: string, prefix: string) => {
      for (const name of readdirSync(dir)) {
        if (statSync(`${dir}/${name}`).isDirectory()) walk(`${dir}/${name}`, `${prefix}/${name}`);
        else files.push(`${prefix}/${name}`);
      }
    };
    walk(root, "");
    expect(files.length).toBeGreaterThan(0);
    for (const file of files) expect(get(file), file).toMatchObject({ access: "open", kind: "asset" });
  });

  it("names every page and route handler of the app: a new one is closed until it is listed here", () => {
    // The routes as the file system has them, with a sample value per parameter; the expected access is written out, so adding a
    // route without deciding fails this test (it is closed by default either way).
    const expected: Record<string, "open" | "entry" | "session"> = {
      "/[locale]": "entry",
      "/[locale]/admin": "session",
      "/[locale]/admin/users": "session",
      "/[locale]/artist/[mbid]": "session",
      "/[locale]/ask": "session",
      "/[locale]/bench/sky": "session",
      "/[locale]/goodbye": "open",
      "/[locale]/help": "open",
      "/[locale]/help/[guide]": "open",
      "/[locale]/help/glossary": "open",
      "/[locale]/help/releases": "open",
      "/[locale]/help/search-index": "open",
      "/[locale]/map/[id]": "session",
      "/[locale]/me/account": "session",
      "/[locale]/me/ai": "session",
      "/[locale]/me/maps": "session",
      // D-60: for a session the user list gives nothing — never for a visitor without one (rule access-gate-v1 serves it).
      "/[locale]/no-access": "session",
      "/[locale]/path": "session",
      "/[locale]/setup": "open",
      "/[locale]/shared/[token]": "open",
      "/[locale]/sign-in": "open",
      "/[locale]/surprise": "session",
      "/api/account": "open",
      "/api/additions": "session",
      "/api/artists/[mbid]/neighborhood": "session",
      "/api/auth/callback/keycloak": "open",
      "/api/catalog/stats": "session",
      "/api/auth/login": "open",
      "/api/auth/logout": "open",
      "/api/health": "open",
      "/api/me/ai": "session",
      "/api/me/artists/[mbid]/marks": "session",
      "/api/me/consents": "session",
      "/api/me/delete": "session",
      "/api/me/export": "session",
      "/api/me/links": "session",
      "/api/me/links/[id]": "session",
      "/api/me/maps": "session",
      "/api/me/maps/[id]/export/obsidian": "session",
      "/api/me/notes/[kind]/[target]": "session",
      "/api/me/tags": "session",
      "/api/me/trail": "session",
      "/api/me/vault/import": "session",
      "/api/narration/path": "session",
      "/api/query": "session",
      "/api/search": "session",
      "/api/setup/[...op]": "open",
      "/robots.txt": "open",
    };
    const app = fileURLToPath(new URL("../src/app", import.meta.url));
    const routes: string[] = [];
    const walk = (dir: string, route: string) => {
      for (const name of readdirSync(dir)) {
        if (statSync(`${dir}/${name}`).isDirectory()) walk(`${dir}/${name}`, `${route}/${name}`);
        else if (/^(page|route)\.tsx?$/.test(name)) routes.push(route);
        else if (name === "robots.ts") routes.push("/robots.txt");
      }
    };
    walk(app, "");
    expect(routes.sort()).toEqual(Object.keys(expected).sort());

    const sample = (route: string) =>
      route
        .replace("[locale]", "en")
        .replace("[token]", TOKEN)
        .replace("[...op]", "progress")
        .replace("[guide]", "administration")
        .replace(/\[(mbid|id|target)\]/g, MBID)
        .replace("[kind]", "artist");
    for (const [route, access] of Object.entries(expected)) {
      const method = route === "/api/auth/logout" ? "POST" : "GET";
      expect(classify(method, sample(route)).access, route).toBe(access);
    }
  });

  it("the proxy runs on everything but the build's static files, so nothing reaches a page or a route handler around the wall", () => {
    // Next.js needs the matcher as a literal in proxy.ts (static analysis), so the test reads it from the source as written.
    const source = readFileSync(fileURLToPath(new URL("../src/proxy.ts", import.meta.url)), "utf8");
    const literal = /matcher:\s*("(?:[^"\\]|\\.)*")/.exec(source)?.[1];
    const matcher = JSON.parse(literal!) as string;
    const matches = (path: string) => new RegExp(`^${matcher}$`).test(path);
    for (const path of [
      "/",
      "/en",
      "/en/admin",
      "/en/artist/" + MBID,
      "/en/admin.png",
      "/en/artist/x.y",
      "/api/search",
      "/api/auth/login",
      "/favicon.ico",
      "/robots.txt",
      "/help/en/artist.png",
      "/_next/image",
      "/_next/data/x/en/admin.json",
      "/_next/staticx",
      "/_next",
      "/_vercel/x",
    ]) {
      expect(matches(path), path).toBe(true);
    }
    expect(matches("/_next/static/chunks/app.js")).toBe(false);
    // What the matcher lets past the proxy is open by the list as well.
    expect(get("/_next/static/chunks/app.js").access).toBe("open");
  });
});

describe("wallOutcome", () => {
  const open = classify("GET", "/en/help");
  const entry = classify("GET", "/en");
  const page = classify("GET", "/en/admin");
  const api = classify("GET", "/api/search");

  it("serves an open path to anyone", () => {
    expect(wallOutcome(open, false)).toBe("pass");
    expect(wallOutcome(open, true)).toBe("pass");
  });

  it("shows the sign-in screen at the entry without a session and the landing with one", () => {
    expect(wallOutcome(entry, false)).toBe("sign-in-screen");
    expect(wallOutcome(entry, true)).toBe("pass");
  });

  it("sends a page request without a session to the sign-in screen and answers a BFF request 401", () => {
    expect(wallOutcome(page, false)).toBe("to-sign-in");
    expect(wallOutcome(api, false)).toBe("unauthorized");
    expect(wallOutcome(page, true)).toBe("pass");
    expect(wallOutcome(api, true)).toBe("pass");
  });
});

describe("signInPath", () => {
  it("leads to the sign-in screen of the page's language and comes back to the page, query string intact (FR-070)", () => {
    const target = signInPath("nl", `/nl/artist/${MBID}`, "?lens=sound&at=1984&genre=rock,metal");
    expect(target.startsWith("/nl?returnTo=")).toBe(true);
    expect(new URL(target, "http://x").searchParams.get("returnTo")).toBe(`/nl/artist/${MBID}?lens=sound&at=1984&genre=rock,metal`);
  });

  it("drops the router's own parameter from what it comes back to", () => {
    const back = (search: string) => new URL(signInPath("en", "/en/path", search), "http://x").searchParams.get("returnTo");
    expect(back("?_rsc=abc12")).toBe("/en/path");
    expect(back("?from=a&_rsc=abc12&to=b")).toBe("/en/path?from=a&to=b");
    expect(back("")).toBe("/en/path");
  });

  it("uses the default language for a path without one, and comes back to that path", () => {
    expect(signInPath(null, "/admin", "")).toBe("/en?returnTo=%2Fadmin");
  });

  it("never carries a path that is not a plain path on this site", () => {
    expect(signInPath("en", "//evil.example/x", "")).toBe("/en");
    expect(signInPath("en", "/.//evil.example", "")).toBe("/en");
    expect(signInPath("en", "/en/\\evil.example", "")).toBe("/en");
    expect(signInPath("en", "/en/" + "a".repeat(600), "")).toBe("/en");
  });

  it("carries nothing when the page is the entry itself", () => {
    expect(signInPath("en", "/en", "")).toBe("/en");
    expect(signInPath("nl", "/nl", "?_rsc=1")).toBe("/nl");
  });
});

describe("headerReturnTo (the header's own Sign in link)", () => {
  it("comes back to the page it is on, query string included", () => {
    expect(headerReturnTo("/en/help/administration", "")).toBe("/en/help/administration");
    expect(headerReturnTo(`/nl/shared/${TOKEN}`, "")).toBe(`/nl/shared/${TOKEN}`);
    expect(headerReturnTo("/en/help", "?q=maps")).toBe("/en/help?q=maps");
  });

  it("on the sign-in screen continues to the page sign-in is for, in the screen's language — never back to the screen", () => {
    expect(headerReturnTo("/en", "?returnTo=%2Fen%2Fadmin")).toBe("/en/admin");
    expect(headerReturnTo("/nl", "?returnTo=%2Fen%2Fartist%2Fx%3Flens%3Dsound")).toBe("/nl/artist/x?lens=sound");
    expect(headerReturnTo("/nl/sign-in", "?returnTo=%2Fnl%2Fme%2Fmaps")).toBe("/nl/me/maps");
    expect(headerReturnTo("/en", "")).toBe("/en");
    expect(headerReturnTo("/nl/sign-in", "")).toBe("/nl");
    expect(headerReturnTo("/en", "?returnTo=https%3A%2F%2Fevil.example")).toBe("/en");
    expect(headerReturnTo("/en", "?returnTo=%2F%2Fevil.example")).toBe("/en");
  });
});

describe("inLocale", () => {
  it("puts a page into the screen's language, so the language switch on the sign-in screen is kept after sign-in", () => {
    expect(inLocale(`/en/artist/${MBID}?lens=sound`, "nl")).toBe(`/nl/artist/${MBID}?lens=sound`);
    expect(inLocale("/nl/me/maps", "en")).toBe("/en/me/maps");
    expect(inLocale("/en", "nl")).toBe("/nl");
    expect(inLocale("/en?x=1", "nl")).toBe("/nl?x=1");
    expect(inLocale("/nl/path", "nl")).toBe("/nl/path");
  });

  it("leaves a path without a language, and one that only looks like it, alone", () => {
    expect(inLocale("/admin", "nl")).toBe("/admin");
    expect(inLocale("/english/x", "nl")).toBe("/english/x");
    expect(inLocale("/x/en/y", "nl")).toBe("/x/en/y");
  });
});

describe("entryReturnTo", () => {
  const of = (query: string) => entryReturnTo(new URLSearchParams(query));

  it("is the page sign-in started from", () => {
    expect(of("returnTo=" + encodeURIComponent(`/en/artist/${MBID}?lens=sound`))).toBe(`/en/artist/${MBID}?lens=sound`);
    expect(of("returnTo=%2Fnl%2Fme%2Fmaps")).toBe("/nl/me/maps");
    expect(of("returnTo=%2Fadmin")).toBe("/admin");
  });

  it("is null without one, for the entry itself and for the sign-in screen (no loop)", () => {
    expect(of("")).toBeNull();
    expect(of("returnTo=")).toBeNull();
    expect(of("returnTo=%2Fen")).toBeNull();
    expect(of("returnTo=%2Fnl")).toBeNull();
    expect(of("returnTo=%2Fen%3FreturnTo%3D%252Fen%252Fadmin")).toBeNull();
    expect(of("returnTo=%2Fen%2Fsign-in")).toBeNull();
    expect(of("returnTo=%2Fen%2Fsign-in%3FreturnTo%3D%252Fen%252Fadmin")).toBeNull();
    expect(of("returnTo=%2F")).toBeNull();
  });

  it.each([
    "https://evil.example/",
    "//evil.example/",
    "/\\evil.example/",
    "/.//evil.example",
    "/%2e//evil.example",
    "javascript:alert(1)",
    "/en/admin\r\nSet-Cookie: x=1",
    "/api/auth/logout",
    "/api/me/delete",
    "/api/auth/login?returnTo=/en",
    "/_next/image?url=x",
  ])("refuses %j (security review of note 20: also after URL normalisation; and never an API route)", (raw) => {
    expect(of("returnTo=" + encodeURIComponent(raw))).toBeNull();
  });
});
