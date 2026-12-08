import AxeBuilder from "@axe-core/playwright";
import { expect, test, type Page } from "@playwright/test";
import { mkdirSync } from "node:fs";
import path from "node:path";
import { startFakeApp, startFakeSignIn, startStaticSite, type Running } from "./servers";

// WAKE_SCREENSHOTS=<folder> keeps pictures of the waking and timed-out states (1440×900 and 390×844, en and nl).
const SHOTS = process.env.WAKE_SCREENSHOTS ?? "";

interface Stack {
  site: Running;
  app: Running;
  signIn: Running;
}

async function startStack(options: {
  appReadyAfterMs: number;
  signInReadyAfterMs?: number;
  settings?: Record<string, unknown>;
}): Promise<Stack> {
  let siteOrigin = "";
  const app = await startFakeApp({ readyAfterMs: options.appReadyAfterMs, allowOrigin: () => siteOrigin });
  const signIn = await startFakeSignIn({ readyAfterMs: options.signInReadyAfterMs ?? 0 });
  const site = await startStaticSite({ appOrigin: app.origin, signInOrigin: signIn.origin, settings: options.settings });
  siteOrigin = site.origin;
  return { site, app, signIn };
}

const stacks: Stack[] = [];
async function stack(options: Parameters<typeof startStack>[0]): Promise<Stack> {
  const started = await startStack(options);
  stacks.push(started);
  return started;
}

test.afterEach(async () => {
  for (const s of stacks.splice(0)) await Promise.all([s.site.close(), s.app.close(), s.signIn.close()]);
});

async function expectAccessible(page: Page) {
  const results = await new AxeBuilder({ page }).withTags(["wcag2a", "wcag2aa", "wcag21a", "wcag21aa"]).analyze();
  expect(results.violations.map((v) => `${v.id}: ${v.nodes.map((n) => n.target.join(" ")).join(", ")}`)).toEqual([]);
}

async function shoot(page: Page, name: string) {
  if (SHOTS === "") return;
  mkdirSync(SHOTS, { recursive: true });
  for (const [label, size] of [
    ["1440x900", { width: 1440, height: 900 }],
    ["390x844", { width: 390, height: 844 }],
  ] as const) {
    await page.setViewportSize(size);
    await page.screenshot({ path: path.join(SHOTS, `wake-${name}-${label}.png`) });
  }
  await page.setViewportSize({ width: 1440, height: 900 });
}

test("an app that sleeps: the visitor sees it waking, then lands on the page they asked for", async ({ page }) => {
  const { site, app, signIn } = await stack({ appReadyAfterMs: 5_000, signInReadyAfterMs: 2_000 });
  const outside = new Set<string>();
  page.on("request", (request) => {
    const origin = new URL(request.url()).origin;
    if (![site.origin, app.origin, signIn.origin].includes(origin)) outside.add(origin);
  });
  const errors: string[] = [];
  page.on("console", (message) => {
    // The stand-ins answer 503 or drop the connection while "asleep": the browser reports that itself. Anything else is a fault.
    if (message.type() === "error" && !/Failed to load resource/.test(message.text())) errors.push(message.text());
  });

  await page.goto(`${site.origin}/nl/artist/abc?lens=sound&at=1984#connections`);
  await expect(page.getByRole("heading", { level: 1 })).toHaveText("Sonstellation is waking up");
  await expect(page.locator("#elapsed")).toHaveText(/^[1-9]\d* seconds?$/);
  await expect(page.locator("html")).toHaveAttribute("data-state", "waking");
  await expectAccessible(page);
  await shoot(page, "waking-en");

  await page.waitForURL(`${app.origin}/nl/artist/abc?lens=sound&at=1984#connections`, { timeout: 20_000 });
  await expect(page.locator("#url")).toHaveText("/nl/artist/abc?lens=sound&at=1984");
  expect(signIn.requests.length).toBeGreaterThan(0);
  expect([...outside]).toEqual([]);
  expect(errors).toEqual([]);

  // The front page left no entry behind: going back does not return to a page that forwards again.
  await page.goBack();
  expect(page.url()).toBe("about:blank");
});

test("an app that is awake: forwarded at once, the message never appears", async ({ page }) => {
  const { site, app } = await stack({ appReadyAfterMs: 0 });
  await page.exposeFunction("wakeShown", () => {
    throw new Error("the waking message was shown for an app that was awake");
  });
  await page.addInitScript(() => {
    document.addEventListener("DOMContentLoaded", () => {
      const card = document.getElementById("wake");
      if (card === null) return;
      new MutationObserver(() => {
        if (!card.hidden) void (window as unknown as { wakeShown(): Promise<void> }).wakeShown();
      }).observe(card, { attributes: true, attributeFilter: ["hidden"] });
    });
  });
  const pageErrors: Error[] = [];
  page.on("pageerror", (error) => pageErrors.push(error));
  await page.goto(`${site.origin}/en/help/administration`);
  await page.waitForURL(`${app.origin}/en/help/administration`);
  expect(pageErrors).toEqual([]);
});

test("a help page does not wait for sign-in; a page behind sign-in does", async ({ page }) => {
  const { site, app, signIn } = await stack({ appReadyAfterMs: 0, signInReadyAfterMs: 4_000 });
  await page.goto(`${site.origin}/en/help`);
  await page.waitForURL(`${app.origin}/en/help`, { timeout: 3_000 });
  expect(signIn.requests).toEqual([]);

  await page.goto(`${site.origin}/en/me/maps`);
  await expect(page.getByRole("heading", { level: 1 })).toHaveText("Sonstellation is waking up");
  await page.waitForURL(`${app.origin}/en/me/maps`, { timeout: 20_000 });
});

test("no open redirect: a path that names another host ends on the app's own start page", async ({ page }) => {
  const { site, app } = await stack({ appReadyAfterMs: 0 });
  await page.goto(`${site.origin}//evil.example.invalid/x?to=https://evil.example.invalid`);
  await page.waitForURL(`${app.origin}/`);
  await page.goto(`${site.origin}/?to=https://evil.example.invalid&next=//evil.example.invalid`);
  await page.waitForURL(`${app.origin}/?to=https://evil.example.invalid&next=//evil.example.invalid`);
});

test("an app that never answers: a clear message, a retry button and a plain link", async ({ page }) => {
  const { site, app } = await stack({ appReadyAfterMs: Number.POSITIVE_INFINITY, settings: { timeoutSeconds: 10, pollSeconds: 1 } });
  await page.goto(`${site.origin}/en/artist/abc`);
  const heading = page.getByRole("heading", { level: 1 });
  await expect(heading).toHaveText("Sonstellation has not answered yet", { timeout: 20_000 });
  await expect(heading).toBeFocused();
  await expect(page.locator("#lead")).toContainText("within 10 seconds");
  await expect(page.locator("#progress")).toBeHidden();
  await expect(page.getByRole("link", { name: "Open Sonstellation" })).toHaveAttribute("href", `${app.origin}/en/artist/abc`);
  await expectAccessible(page);
  await shoot(page, "timed-out-en");

  await page.getByRole("button", { name: "Nederlands" }).click();
  await expect(heading).toHaveText("Sonstellation heeft nog niet geantwoord");
  await expect(page.locator("html")).toHaveAttribute("lang", "nl");
  await expectAccessible(page);
  await shoot(page, "timed-out-nl");

  await page.getByRole("button", { name: "Opnieuw proberen" }).click();
  await expect(heading).toHaveText("Sonstellation wordt wakker");
  await expect(page.locator("#elapsed")).toHaveText(/second/);
});

test("Dutch for a Dutch browser, with a switch that is remembered", async ({ browser }) => {
  const { site } = await stack({ appReadyAfterMs: Number.POSITIVE_INFINITY });
  const context = await browser.newContext({ locale: "nl-NL", colorScheme: "dark", viewport: { width: 1440, height: 900 } });
  const page = await context.newPage();
  await page.goto(`${site.origin}/`);
  const heading = page.getByRole("heading", { level: 1 });
  await expect(heading).toHaveText("Sonstellation wordt wakker");
  await expect(page.locator("#elapsed")).toHaveText(/seconden?$/);
  await expect(page.getByRole("button", { name: "Nederlands" })).toHaveAttribute("aria-pressed", "true");
  await expectAccessible(page);
  await shoot(page, "waking-nl");

  await page.getByRole("button", { name: "English" }).click();
  await expect(heading).toHaveText("Sonstellation is waking up");
  await page.reload();
  await expect(heading).toHaveText("Sonstellation is waking up");
  await context.close();
});

test("reduced motion: nothing moves", async ({ page }) => {
  const { site } = await stack({ appReadyAfterMs: Number.POSITIVE_INFINITY });
  await page.emulateMedia({ reducedMotion: "reduce" });
  await page.goto(`${site.origin}/`);
  await expect(page.getByRole("heading", { level: 1 })).toBeVisible();
  const animations = await page.evaluate(() => [
    getComputedStyle(document.querySelector(".star")!).animationName,
    getComputedStyle(document.querySelector(".band")!, "::after").animationName,
  ]);
  expect(animations).toEqual(["none", "none"]);
});

test("without JavaScript: a plain link to the app", async ({ browser }) => {
  const { site, app } = await stack({ appReadyAfterMs: 0 });
  const context = await browser.newContext({ javaScriptEnabled: false });
  const page = await context.newPage();
  await page.goto(`${site.origin}/en/artist/abc`);
  await expect(page.getByRole("link", { name: "Open Sonstellation" })).toHaveAttribute("href", `${app.origin}/`);
  await page.getByRole("link", { name: "Open Sonstellation" }).click();
  await page.waitForURL(`${app.origin}/`);
  await context.close();
});

test("the answers carry the strict policy and keep search engines out", async ({ request }) => {
  const { site, app, signIn } = await stack({ appReadyAfterMs: 0 });
  const response = await request.get(`${site.origin}/any/deep/link`);
  const headers = response.headers();
  expect(headers["content-security-policy"]).toBe(
    `default-src 'none'; script-src 'self'; style-src 'self'; img-src 'self' ${app.origin}; connect-src ${app.origin} ${signIn.origin}; base-uri 'none'; form-action 'none'; frame-ancestors 'none'`,
  );
  expect(headers["x-robots-tag"]).toContain("noindex");
  expect(await response.text()).toContain('<meta name="robots" content="noindex, nofollow" />');
});
