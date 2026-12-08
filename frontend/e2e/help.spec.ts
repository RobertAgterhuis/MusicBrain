// D-55 help system (kit rule 09 adapted): every help page loads in English and Dutch and is axe-clean, search finds a topic and opens it,
// the glossary filter narrows the terms, Help is in the header (desktop) and the phone menu, and the artist panel's (?) opens its guide section.
// The help is open without a session (D-58), so these journeys run without one; the ways into the help from inside the app run signed in.
import { artistUrl, expect, expectNoSeriousA11yViolations, KINGS_X, test } from "./fixtures";

test.use({ role: "anonymous" });

const PAGES = [
  "",
  "/howto",
  "/explore",
  "/lenses",
  "/time",
  "/paths",
  "/ask",
  "/maps",
  "/notes",
  "/obsidian",
  "/listen",
  "/privacy",
  "/ai",
  "/account",
  "/administration",
  "/architecture",
  "/glossary",
  "/releases",
];

for (const locale of ["en", "nl"] as const) {
  test(`every help page loads and is accessible (${locale})`, async ({ page }) => {
    test.setTimeout(180_000);
    for (const p of PAGES) {
      const response = await page.goto(`/${locale}/help${p}`);
      expect(response?.status(), p).toBe(200);
      await expect(page.locator("h1"), p).toHaveCount(1);
      await expect(page.locator("html")).toHaveAttribute("lang", locale === "nl" ? "nl-NL" : "en-GB");
      await expectNoSeriousA11yViolations(page);
    }
  });
}

test("headings are in order and every diagram has a text alternative", async ({ page }) => {
  await page.goto("/en/help/architecture");
  const levels = await page.locator("main h1, main h2, main h3").evaluateAll((hs) => hs.map((h) => Number(h.tagName.slice(1))));
  expect(levels[0]).toBe(1);
  for (let i = 1; i < levels.length; i++) expect(levels[i]! - levels[i - 1]!).toBeLessThanOrEqual(1);
  const diagrams = page.locator("figure.help-diagram svg[role=img]");
  await expect(diagrams).toHaveCount(3);
  for (const svg of await diagrams.all()) await expect(svg).toHaveAccessibleName(/overview|path/i);
  await expect(page.getByTestId("diagram-data-path").locator("desc")).toContainText("3,058,617");
  await page.goto("/nl/help/architecture");
  await expect(page.getByTestId("diagram-data-path").locator("desc")).toContainText("3.058.617");
});

test("search finds a topic, is keyboard operable and opens the guide at that section", async ({ page }) => {
  await page.goto("/en/help");
  const input = page.getByTestId("help-search-input");
  await input.fill("writer credits");
  const hits = page.getByTestId("help-search-hit");
  await expect(hits.first()).toBeVisible({ timeout: 15_000 });
  await expect(hits.first()).toContainText("Writer credits");
  await expect(input).toHaveAttribute("aria-expanded", "true");
  await input.press("Enter");
  await expect(page).toHaveURL(/\/en\/help\/paths#writer-credits$/);
  await expect(page.locator("#writer-credits")).toBeInViewport();

  await page.goto("/nl/help");
  await page.getByTestId("help-search-input").fill("tijdlijn");
  await expect(page.getByTestId("help-search-hit").first()).toBeVisible({ timeout: 15_000 });
  await page.getByTestId("help-search-input").press("Escape");
  await expect(page.getByTestId("help-search-input")).toHaveAttribute("aria-expanded", "false");
});

test("the glossary filter narrows the terms; a term links to where it is explained", async ({ page }) => {
  await page.goto("/en/help/glossary");
  const terms = page.getByTestId("glossary-term");
  const total = await terms.count();
  expect(total).toBeGreaterThan(40);
  await page.getByTestId("glossary-filter").fill("lens");
  await expect(terms).not.toHaveCount(total);
  await expect(terms.filter({ hasText: /^Lens/ }).first()).toBeVisible();
  await expect(page.getByTestId("glossary-count")).toContainText(/of \d+ terms/);
  await page.getByTestId("glossary-filter").fill("");
  await page.locator("#term-writercredits").getByTestId("glossary-explained-in").click();
  await expect(page).toHaveURL(/\/en\/help\/paths#writer-credits$/);

  await page.goto("/nl/help/glossary");
  await expect(page.locator("#term-at dt")).toHaveText("Tijdlijn");
});

test("without a session the help asks nothing behind the wall, shows its pictures, and its links into the app lead to sign-in (D-58)", async ({
  page,
  request,
}) => {
  const refused: string[] = [];
  const asked: string[] = [];
  page.on("response", (r) => {
    if (r.status() >= 400) refused.push(`${r.status()} ${new URL(r.url()).pathname}`);
  });
  page.on("request", (r) => asked.push(new URL(r.url()).pathname));

  await page.goto("/en/help/howto");
  await expect(page.getByTestId("account").first()).toHaveAttribute("data-state", "signedOut");
  const picture = page.locator("main img").first();
  await picture.scrollIntoViewIfNeeded();
  await expect.poll(() => picture.evaluate((img: HTMLImageElement) => img.complete && img.naturalWidth > 0)).toBe(true);
  await page.getByTestId("help-search-input").fill("sign in");
  await expect(page.getByTestId("help-search-hit").first()).toBeVisible({ timeout: 15_000 });
  await page.getByTestId("help-search-input").press("Escape");
  expect(refused).toEqual([]);
  expect(asked.filter((p) => p.startsWith("/api/") && p !== "/api/account")).toEqual([]);
  expect((await request.get("/help/en/landing.png", { maxRedirects: 0 })).status()).toBe(200);

  // The header's way into the app: the sign-in screen, and nothing of the app.
  await page.locator('header a[href="/en"]').first().click();
  await expect(page.getByTestId("sign-in-screen")).toBeVisible();
  await page.getByTestId("sign-in-help").click();
  await expect(page).toHaveURL(/\/en\/help$/);
});

test.describe("from inside the app", () => {
  test.use({ role: "user" });

  test("Help is in the desktop header and in the phone menu", async ({ page }) => {
    await page.goto("/en/ask");
    await page.getByTestId("header-help").click();
    await expect(page).toHaveURL(/\/en\/help$/);

    await page.setViewportSize({ width: 390, height: 844 });
    await page.goto("/nl/ask");
    await page.getByTestId("header-menu").locator("summary").click();
    await page.getByTestId("header-help-menu").click();
    await expect(page).toHaveURL(/\/nl\/help$/);
    await expect(page.locator("h1")).toHaveText("Help");
    await expect(page.getByTestId("help-contents-mobile")).toBeVisible();
  });

  test("the artist panel's (?) opens the guide section about it", async ({ page }) => {
    await page.goto(artistUrl(KINGS_X));
    const help = page.getByTestId("help-link-artist");
    await expect(help).toHaveAccessibleName("Help: the artist page");
    await help.click();
    await expect(page).toHaveURL(/\/en\/help\/explore#panel$/);
    await expect(page.locator("#panel")).toBeInViewport();
  });

  test("the route page links to its guide", async ({ page }) => {
    await page.goto("/en/path");
    await expect(page.getByTestId("help-link-path")).toHaveAttribute("href", "/en/help/paths#find-route");
  });
});
