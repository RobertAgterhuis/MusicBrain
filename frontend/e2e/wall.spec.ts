// Slice 4.8 journeys (D-58, ADR 0004 amendment "Sign-in wall", rule sign-in-wall-v1): without a session the entry is the sign-in screen,
// every page leads to it and comes back after sign-in with its query string, every class of BFF route answers 401, and what is open
// (help, a shared map, health, the account question) stays open. The journeys that sign in need the local Keycloak (skipped without, D-34).
import {
  accountOf,
  artistUrl,
  E2E_ORIGIN,
  expect,
  expectNoSeriousA11yViolations,
  KINGS_X,
  signInThroughKeycloak,
  signInUnavailable,
  test,
} from "./fixtures";

const MAP_ID = "3f1b2c4d-5e6f-4a7b-8c9d-0e1f2a3b4c5d";

test.describe("without a session", () => {
  test.use({ role: "anonymous" });

  for (const [locale, action, invite, help] of [
    ["en", "Sign in", "Accounts are by invitation", "How Sonstellation works"],
    ["nl", "Inloggen", "Accounts zijn op uitnodiging", "Hoe Sonstellation werkt"],
  ] as const) {
    test(`the entry is the sign-in screen: sky, title, one action, nothing of the catalogue (${locale})`, async ({ page }) => {
      const refused: string[] = [];
      const asked: string[] = [];
      const errors: string[] = [];
      page.on("response", (r) => {
        if (r.status() >= 400) refused.push(`${r.status()} ${new URL(r.url()).pathname}`);
      });
      page.on("request", (r) => asked.push(new URL(r.url()).pathname));
      page.on("console", (m) => {
        if (m.type() === "error") errors.push(m.text());
      });

      const response = await page.goto(`/${locale}`);
      expect(response?.status()).toBe(200);
      // Two faces on one address: never from a shared cache.
      expect(response?.headers()["cache-control"]).toBe("private, no-store");
      await expect(page).toHaveURL(new RegExp(`/${locale}$`));
      await expect(page.getByTestId("sign-in-screen")).toBeVisible();
      // AGPL-3.0 section 13: the source is offered to everyone who reaches the app, also without an account.
      const sourceLink = page.getByTestId("source-link");
      await expect(sourceLink).toHaveAttribute("href", /^https:\/\//);
      await expect(sourceLink).toContainText(locale === "nl" ? "Broncode" : "Source code");
      await expect(page.getByRole("heading", { level: 1, name: "Sonstellation" })).toBeVisible();
      await expect(page.locator("html")).toHaveAttribute("lang", locale === "nl" ? "nl-NL" : "en-GB");
      await expect(page.getByTestId("landing-sky")).toHaveAttribute("data-ready", "true", { timeout: 10_000 });

      const signIn = page.getByTestId("sign-in");
      await expect(signIn).toHaveText(action);
      await expect(signIn).toHaveAttribute("href", `/api/auth/login?returnTo=%2F${locale}`);
      await expect(page.getByTestId("sign-in-invite")).toContainText(invite);
      await expect(page.getByTestId("sign-in-help")).toHaveText(help);
      await expect(page.getByTestId("sign-in-help")).toHaveAttribute("href", `/${locale}/help`);
      await expect(page.getByTestId("sign-in-continue")).toHaveCount(0);
      await expect(page.getByRole("contentinfo")).toContainText("MusicBrainz");

      // Nothing that would lead into the wall or tell what is behind it.
      await expect(page.getByRole("combobox")).toHaveCount(0);
      await expect(page.getByTestId("landing-try")).toHaveCount(0);
      await expect(page.getByTestId("landing-surprise")).toHaveCount(0);
      await expect(page.getByTestId("landing-counts")).toHaveCount(0);
      await expect(page.locator('a[href*="/artist/"], a[href*="/path"], a[href*="/ask"], a[href*="/surprise"]')).toHaveCount(0);

      // An address of its own for a search index; the header asks who is signed in, and nothing else is asked.
      await expect(page.locator('meta[name="robots"]')).toHaveCount(0);
      await expect(page.getByTestId("account").first()).toHaveAttribute("data-state", "signedOut");
      await expectNoSeriousA11yViolations(page);
      expect(refused).toEqual([]);
      expect(errors).toEqual([]);
      expect(asked.filter((p) => p.startsWith("/api/") && p !== "/api/account")).toEqual([]);
    });
  }

  test("the title is the largest paint of the sign-in screen (the sky starts when the page is idle)", async ({ page }) => {
    await page.goto("/en");
    await expect(page.getByTestId("landing-sky")).toHaveAttribute("data-ready", "true", { timeout: 10_000 });
    const largest = await page.evaluate(
      () =>
        new Promise<string>((resolve) => {
          new PerformanceObserver((list) => {
            const entries = list.getEntries() as Array<PerformanceEntry & { element?: Element | null }>;
            resolve(entries[entries.length - 1]?.element?.tagName ?? "none");
          }).observe({ type: "largest-contentful-paint", buffered: true });
        }),
    );
    expect(largest).toBe("H1");
  });

  test("on a phone: one header row, the action in view, no sideways scrolling; reduced motion draws one still sky", async ({ page }) => {
    await page.emulateMedia({ reducedMotion: "reduce" });
    await page.setViewportSize({ width: 390, height: 844 });
    await page.goto("/nl");
    await expect(page.getByTestId("landing-sky")).toHaveAttribute("data-ready", "true", { timeout: 10_000 });
    await expect(page.getByTestId("sign-in")).toBeInViewport();
    expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(390);
    const header = await page.locator("header").boundingBox();
    expect(header?.height).toBeLessThanOrEqual(72);

    await expect(page.getByTestId("account").first()).toHaveAttribute("data-state", /signedOut|loading/);
    await page.getByTestId("header-menu").locator("summary").click();
    const menu = page.getByTestId("header-menu");
    await expect(menu.getByTestId("account-sign-in")).toHaveAttribute("href", "/api/auth/login?returnTo=%2Fnl");
    await expect(menu.getByTestId("header-help-menu")).toBeVisible();
    await expect(menu.getByRole("link", { name: "EN", exact: true })).toBeVisible();
    await expectNoSeriousA11yViolations(page);
  });

  test("a page behind the wall leads to the sign-in screen, which keeps the page through the language switch", async ({ page }) => {
    const deep = artistUrl(KINGS_X, "?lens=credits&at=1990");
    await page.goto(deep);
    await expect(page).toHaveURL(`${E2E_ORIGIN}/en?returnTo=${encodeURIComponent(deep)}`);
    await expect(page.getByTestId("sign-in-screen")).toBeVisible();
    await expect(page.getByTestId("sign-in-continue")).toHaveText("Sign in to open the page you asked for.");
    await expect(page.getByTestId("sign-in")).toHaveAttribute("href", `/api/auth/login?returnTo=${encodeURIComponent(deep)}`);
    // One visitor's detour is not a page for a search index.
    await expect(page.locator('meta[name="robots"]')).toHaveAttribute("content", /noindex/);
    // Nothing of the artist is in the page.
    await expect(page.locator("body")).not.toContainText("King");
    await expectNoSeriousA11yViolations(page);

    await expect(page.getByTestId("account").first()).toHaveAttribute("data-state", "signedOut");
    await expect(page.getByTestId("account-sign-in").first()).toHaveAttribute(
      "href",
      `/api/auth/login?returnTo=${encodeURIComponent(deep)}`,
    );
    await page.locator('header a[hreflang="nl-NL"] >> visible=true').click();
    const dutch = artistUrl(KINGS_X, "?lens=credits&at=1990", "nl");
    await expect(page).toHaveURL(/\/nl\?returnTo=/);
    await expect(page.getByTestId("sign-in")).toHaveAttribute("href", `/api/auth/login?returnTo=${encodeURIComponent(dutch)}`);
    await expect(page.getByTestId("sign-in-continue")).toHaveText("Log in om de gevraagde pagina te openen.");
  });

  test("every page behind the wall redirects before anything is rendered: no data, not cached, not indexed", async ({ request }) => {
    const pages = [
      // (No comma here: Playwright's request client escapes it before sending; the browser journeys carry the canonical URLs.)
      artistUrl(KINGS_X, "?lens=sound&at=1984&genre=rock"),
      artistUrl(KINGS_X, "", "nl"),
      `/nl/path?from=${KINGS_X}&to=${KINGS_X}`,
      "/en/ask?query=%7B%7D",
      `/en/surprise?from=${KINGS_X}`,
      "/en/admin",
      "/en/me/maps",
      "/nl/me/account",
      "/en/me/ai",
      `/en/map/${MAP_ID}`,
      "/en/bench/sky",
      "/en/a-page-that-does-not-exist",
      "/en/admin.png",
      "/_next/image?url=%2Fen%2Fadmin&w=640&q=75",
    ];
    for (const path of pages) {
      const response = await request.get(path, { maxRedirects: 0 });
      expect(response.status(), path).toBe(307);
      const locale = path.startsWith("/nl") ? "nl" : "en";
      expect(response.headers()["location"], path).toBe(`/${locale}?returnTo=${encodeURIComponent(path)}`);
      expect(response.headers()["cache-control"], path).toBe("private, no-store");
      expect(response.headers()["x-robots-tag"], path).toContain("noindex");
      expect(await response.text(), path).not.toContain("King");
    }

    // The router's own requests (soft navigation, prefetch) meet the same wall, and its parameter is not part of the way back.
    const rsc = await request.get(`/en/me/maps?_rsc=abc12`, { maxRedirects: 0, headers: { RSC: "1", "Next-Router-Prefetch": "1" } });
    expect(rsc.status()).toBe(307);
    expect(rsc.headers()["location"]).toBe("/en?returnTo=%2Fen%2Fme%2Fmaps");
    // A path without a language: the browser's language, and back to the same path.
    const bare = await request.get("/admin", { maxRedirects: 0, headers: { "Accept-Language": "nl-NL,nl;q=0.9" } });
    expect(bare.headers()["location"]).toBe("/nl?returnTo=%2Fadmin");
  });

  test("every class of BFF route answers 401 problem+json, never a redirect and never data", async ({ request }) => {
    const calls: Array<[method: string, path: string, headers?: Record<string, string>]> = [
      ["GET", "/api/search?q=king"],
      ["GET", "/api/additions"],
      ["GET", `/api/artists/${KINGS_X}/neighborhood?lens=people`],
      ["GET", `/api/narration/path?from=${KINGS_X}&to=${KINGS_X}`],
      ["POST", "/api/query"],
      ["GET", "/api/me/maps"],
      ["POST", "/api/me/maps"],
      ["POST", "/api/me/trail"],
      ["GET", "/api/me/links"],
      ["DELETE", `/api/me/links/${MAP_ID}`],
      ["GET", "/api/me/tags"],
      ["PUT", `/api/me/artists/${KINGS_X}/marks`],
      ["GET", `/api/me/notes/artist/${KINGS_X}`],
      ["PUT", `/api/me/notes/artist/${KINGS_X}`],
      ["GET", "/api/me/consents"],
      ["POST", "/api/me/consents"],
      ["POST", "/api/me/export"],
      ["POST", "/api/me/delete"],
      ["POST", "/api/me/vault/import"],
      ["POST", `/api/me/maps/${MAP_ID}/export/obsidian`],
      ["GET", "/api/a-route-that-does-not-exist"],
      ["GET", "/api/auth/logout"],
      ["POST", "/api/account"],
      // A change sent to a page — a server action can be posted to any page, an open one included.
      ["POST", "/en/admin", { "Next-Action": "0000000000000000000000000000000000000000" }],
      ["POST", `/en/map/${MAP_ID}`, { "Next-Action": "0000000000000000000000000000000000000000" }],
      ["POST", "/en/help", { "Next-Action": "0000000000000000000000000000000000000000" }],
      ["POST", "/en"],
      ["DELETE", "/en/help/administration"],
    ];
    for (const [method, path, headers] of calls) {
      const response = await request.fetch(path, { method, maxRedirects: 0, headers: { Origin: E2E_ORIGIN, ...headers } });
      const what = `${method} ${path}`;
      expect(response.status(), what).toBe(401);
      expect(response.headers()["content-type"], what).toBe("application/problem+json");
      expect(response.headers()["cache-control"], what).toBe("no-store");
      expect(response.headers()["location"], what).toBeUndefined();
      // The same words for every path: the answer says nothing about what exists.
      expect(await response.json(), what).toEqual({ type: "about:blank", title: "Sign in first.", status: 401 });
    }
    const head = await request.head("/api/search?q=king");
    expect(head.status()).toBe(401);
    expect(await head.text()).toBe("");
  });

  test("a path in another dress stays closed, and headers that Next.js uses internally open nothing", async ({ request }) => {
    for (const path of [
      "/EN/admin",
      "/en/Admin",
      "/en/help/..%2Fadmin",
      "/en/help/%2e%2e/admin",
      "/en/%68elp/../admin",
      "/en/help;x/../admin",
      "/api/setup/..%2Fsearch?q=king",
      "/api/setup/%2e%2e/search?q=king",
      "/api/health/..%2Fsearch?q=king",
      "/API/search?q=king",
      "/api/search%3Fq=king",
      "/en//admin",
      "/help/en/..%2F..%2Fen%2Fadmin.png",
    ]) {
      const response = await request.get(path, { maxRedirects: 0 });
      // Refused by the wall (redirect or 401) or unknown to the router — never a page or data.
      expect([307, 308, 401, 404], path).toContain(response.status());
      const location = response.headers()["location"] ?? "";
      if (response.status() === 308) expect(location, path).not.toMatch(/^https?:|^\/\//);
      expect(await response.text(), path).not.toMatch(/King|settings-form/);
    }

    const internal: Record<string, string>[] = [
      { "x-middleware-subrequest": "middleware:middleware:middleware:middleware:middleware" },
      { "x-middleware-subrequest": "src/middleware:src/middleware:src/middleware:src/middleware:src/middleware" },
      { "x-middleware-subrequest": "proxy:proxy:proxy:proxy:proxy" },
      { "x-middleware-subrequest": "src/proxy:src/proxy:src/proxy:src/proxy:src/proxy" },
      { "x-middleware-next": "1" },
      { "x-middleware-rewrite": "/en/admin" },
      { "x-middleware-override-headers": "cookie", "x-middleware-request-cookie": "sst_session.0=x" },
      { "x-nextjs-data": "1" },
      { "x-middleware-prefetch": "1" },
      { "x-matched-path": "/en/help" },
      { "x-invoke-path": "/en/help", "x-invoke-status": "200" },
      { "x-now-route-matches": "1" },
    ];
    for (const headers of internal) {
      const what = JSON.stringify(headers);
      const page = await request.get("/en/admin", { maxRedirects: 0, headers });
      expect(page.status(), what).toBe(307);
      const api = await request.get("/api/search?q=king", { maxRedirects: 0, headers });
      expect(api.status(), what).toBe(401);
    }
  });

  test("a cookie that is not a session is no session, and is told so without an error", async ({ context, page, request }) => {
    await context.addCookies([
      { name: "sst_session.0", value: "not-a-sealed-session", url: E2E_ORIGIN },
      { name: "sst_session.1", value: "x".repeat(64), url: E2E_ORIGIN },
    ]);
    await page.goto("/en/me/maps");
    await expect(page).toHaveURL(/\/en\?returnTo=%2Fen%2Fme%2Fmaps$/);
    await expect(page.getByTestId("sign-in-screen")).toBeVisible();
    await expect(page.getByTestId("account").first()).toHaveAttribute("data-state", "signedOut");

    const forged = { Cookie: "sst_session.0=eyJhbGciOiJkaXIiLCJlbmMiOiJBMjU2R0NNIn0..AAAAAAAAAAAAAAAA.AAAA.AAAAAAAAAAAAAAAAAAAAAA" };
    expect((await request.get("/api/search?q=king", { headers: forged })).status()).toBe(401);
    expect((await request.get("/en/admin", { headers: forged, maxRedirects: 0 })).status()).toBe(307);
    expect(await (await request.get("/api/account", { headers: forged })).json()).toEqual({ signedIn: false });
  });

  test("what is open answers anyone: health, the account question, the icon, robots.txt, goodbye", async ({ page, request }) => {
    expect((await request.get("/api/health")).status()).toBe(200);
    const account = await request.get("/api/account");
    expect(account.status()).toBe(200);
    expect(await account.json()).toEqual({ signedIn: false });
    expect(account.headers()["cache-control"]).toBe("private, no-store");
    expect((await request.get("/favicon.ico", { maxRedirects: 0 })).status()).toBe(200);
    expect((await request.get("/icon.svg", { maxRedirects: 0 })).status()).toBe(200);

    const robots = await request.get("/robots.txt", { maxRedirects: 0 });
    expect(robots.status()).toBe(200);
    const rules = await robots.text();
    expect(rules).toContain("Disallow: /");
    for (const allowed of ["Allow: /en$", "Allow: /nl$", "Allow: /en/help", "Allow: /nl/help"]) expect(rules).toContain(allowed);

    // Sign-in is refused with words, not a crash, when the callback is opened without a sign-in in progress.
    expect((await request.get("/api/auth/callback/keycloak?code=x&state=y", { maxRedirects: 0 })).status()).toBe(400);
    // Sign-out from another site is refused; without a session it has nothing to end.
    expect((await request.post("/api/auth/logout", { headers: { Origin: "https://evil.example" }, maxRedirects: 0 })).status()).toBe(403);

    const goodbye = await page.goto("/nl/goodbye");
    expect(goodbye?.status()).toBe(200);
    await page.getByRole("link", { name: "Terug naar het begin" }).click();
    await expect(page.getByTestId("sign-in-screen")).toBeVisible();
    await expect(page).toHaveURL(/\/nl$/);
  });

  test("setup is closed once it is completed: the wall opens it to nobody", async ({ request }) => {
    expect((await request.get("/en/setup", { maxRedirects: 0 })).status()).toBe(404);
    expect((await request.get("/api/setup/progress", { maxRedirects: 0 })).status()).toBe(404);
    expect((await request.post("/api/setup/finish", { maxRedirects: 0, headers: { Origin: E2E_ORIGIN } })).status()).toBe(404);
  });

  test("a deep link comes back after sign-in with its query string intact, in the page's language (FR-070, D-06)", async ({ page }) => {
    const unavailable = signInUnavailable();
    test.skip(unavailable !== null, unavailable ?? "");
    test.setTimeout(60_000);
    const deep = artistUrl(KINGS_X, "?lens=credits&at=1990", "nl");
    await page.goto(deep);
    await expect(page.getByTestId("sign-in-screen")).toBeVisible();
    await page.getByTestId("sign-in").click();
    await page.waitForURL(/\/realms\/sonstellation\/protocol\/openid-connect\/auth/);
    // D-06: the login page speaks the language of the page sign-in is for; D-36: no self-registration.
    await expect(page.locator("html")).toHaveAttribute("lang", "nl");
    await expect(page.getByRole("link", { name: /register|registreren/i })).toHaveCount(0);
    const who = accountOf("user");
    await page.locator("#username").fill(who.username);
    await page.locator("#password").fill(who.password);
    await page.locator("#kc-login").click();
    await page.waitForURL(`${E2E_ORIGIN}${deep}`, { timeout: 30_000 });
    await expect(page.getByTestId("account").first()).toHaveAttribute("data-state", "signedIn", { timeout: 15_000 });
    await expect(page.getByRole("heading", { level: 1 })).toContainText("King");

    // Signed in, the sign-in screen's own addresses lead on: there is nothing to sign in to.
    await page.goto(`/en?returnTo=${encodeURIComponent("/en/me/maps")}`);
    await expect(page).toHaveURL(/\/en\/me\/maps$/);
    await page.goto("/nl/sign-in");
    await expect(page).toHaveURL(/\/nl$/);
    await expect(page.getByTestId("sign-in-screen")).toHaveCount(0);
    // An address that is not a page of this site is not followed.
    await page.goto(`/en?returnTo=${encodeURIComponent("https://evil.example/")}`);
    await expect(page).toHaveURL(/\/en\?returnTo=/);
    await page.goto(`/en?returnTo=${encodeURIComponent("//evil.example/")}`);
    expect(new URL(page.url()).origin).toBe(E2E_ORIGIN);
  });

  test("signing out ends at the sign-in screen, and the pages behind the wall are closed again", async ({ page }) => {
    const unavailable = signInUnavailable();
    test.skip(unavailable !== null, unavailable ?? "");
    test.setTimeout(60_000);
    await signInThroughKeycloak(page, "/en/me/maps", accountOf("user"));
    await page.waitForURL((u) => u.pathname === "/en/me/maps");
    await expect(page.getByTestId("account").first()).toHaveAttribute("data-state", "signedIn", { timeout: 15_000 });
    const maps = await page.request.get("/api/me/maps");
    expect(maps.status()).toBe(200);

    await page.getByTestId("account-sign-out").click();
    await page.waitForURL((u) => u.origin === E2E_ORIGIN && u.pathname === "/en", { timeout: 30_000 });
    await expect(page.getByTestId("sign-in-screen")).toBeVisible();
    await expect(page.getByTestId("account").first()).toHaveAttribute("data-state", "signedOut");
    expect((await page.request.get("/api/me/maps")).status()).toBe(401);
    expect((await page.request.get("/api/search?q=king")).status()).toBe(401);
    await page.goto("/en/me/maps");
    await expect(page.getByTestId("sign-in-screen")).toBeVisible();
  });
});

test.describe("with a session", () => {
  test("the entry is the landing as before, never the sign-in screen, and is not shared with anyone", async ({ page, request }) => {
    const response = await page.goto("/en");
    expect(response?.headers()["cache-control"]).toBe("private, no-store");
    await expect(page.getByTestId("sign-in-screen")).toHaveCount(0);
    await expect(page.getByRole("combobox")).toBeVisible();
    await expect(page.getByTestId("landing-try")).toBeVisible();
    await expect(page.getByTestId("account").first()).toHaveAttribute("data-state", "signedIn", { timeout: 15_000 });

    // Behind the wall: served, never from a shared cache, never for a search index.
    const artist = await request.get(artistUrl(KINGS_X));
    expect(artist.status()).toBe(200);
    expect(artist.headers()["cache-control"]).toBe("private, no-store");
    expect(artist.headers()["x-robots-tag"]).toContain("noindex");
    const search = await request.get("/api/search?q=king");
    expect(search.status()).toBe(200);
    expect(search.headers()["x-robots-tag"]).toContain("noindex");
    expect(await (await request.get("/api/account")).json()).toEqual({
      signedIn: true,
      name: accountOf("user").username,
      // D-60: what the user list gives e2e-user — the role User, which only uses the app.
      hasAccess: true,
      role: "user",
      rights: ["use-app"],
    });
  });
});

// The refresh path: run by hand on a throwaway stack whose realm gives 70-second access tokens (README, "End-to-end tests"), with
// WALL_SHORT_TOKENS=1. A session whose refresh token no longer works is no session once its access token has expired.
test.describe("an expired session whose refresh is refused", () => {
  test.use({ role: "anonymous" });
  test.skip(process.env.WALL_SHORT_TOKENS !== "1", "needs a realm with 70-second access tokens; set WALL_SHORT_TOKENS=1");

  test("is no session: pages lead to the sign-in screen, BFF routes answer 401 and the cookie is cleared", async ({ page, browser }) => {
    test.setTimeout(180_000);
    await signInThroughKeycloak(page, "/en/me/maps", accountOf("user"));
    await page.waitForURL((u) => u.pathname === "/en/me/maps");

    // The same session in a second browser, which signs out: the provider's session ends, this browser keeps its cookie.
    const other = await browser.newContext({ storageState: await page.context().storageState(), baseURL: E2E_ORIGIN });
    const second = await other.newPage();
    await second.goto("/en/me/maps");
    await second.getByTestId("account-sign-out").click();
    await second.waitForURL((u) => u.origin === E2E_ORIGIN && u.pathname === "/en", { timeout: 30_000 });
    await other.close();

    // While the access token lives, a refused refresh keeps the session (it cannot be told from losing a refresh race)…
    await page.waitForTimeout(15_000);
    expect((await page.request.get("/api/account")).status()).toBe(200);
    // …and once it has expired there is no session.
    await page.waitForTimeout(65_000);
    expect((await page.request.get("/api/search?q=king", { maxRedirects: 0 })).status()).toBe(401);
    await page.goto("/en/me/maps");
    await expect(page.getByTestId("sign-in-screen")).toBeVisible();
    await expect(page.getByTestId("account").first()).toHaveAttribute("data-state", "signedOut");
    const cookies = await page.context().cookies(E2E_ORIGIN);
    expect(cookies.filter((c) => c.name.startsWith("sst_session"))).toEqual([]);
  });
});
