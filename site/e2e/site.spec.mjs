// The built site in a browser, at 1440 × 900 and 390 × 844: accessibility (axe, WCAG 2.1 A and AA), no request to another website,
// nothing the content security policy blocks, no sideways scrolling, and the few things that need JavaScript.
import AxeBuilder from "@axe-core/playwright";
import { expect, test } from "@playwright/test";
import { PROJECT_SITE, ROOT_SITE } from "../playwright.config.mjs";

const PAGES = [
  ["home", ""],
  ["home (nl)", "nl/"],
  ["use", "use/"],
  ["guide", "use/guides/paths/"],
  ["guide (nl)", "nl/use/guides/paths/"],
  ["build", "build/"],
  ["install", "build/install/"],
  ["api", "build/api/"],
  ["decisions", "build/adr/"],
  ["licences", "build/licences/"],
  ["not found", "no-such-page/"],
];

/** Opens a page and collects what must stay empty: requests that leave the site, console errors (a blocked resource is one). */
async function open(page, path) {
  const origin = new URL(PROJECT_SITE).origin;
  const outside = [];
  const errors = [];
  page.on("request", (request) => {
    const url = request.url();
    if (!url.startsWith(origin) && !url.startsWith("data:")) outside.push(url);
  });
  page.on("console", (message) => {
    if (message.type() === "error" && !/404 \(Not Found\)/.test(message.text())) errors.push(message.text());
  });
  page.on("pageerror", (error) => errors.push(String(error)));
  const response = await page.goto(path);
  await expect(page.locator("form.search")).toBeVisible(); // the script ran
  return { response, outside, errors };
}

for (const [name, path] of PAGES) {
  test(`${name}: accessible, self-contained, fits the screen`, async ({ page }) => {
    const { response, outside, errors } = await open(page, path);
    expect(response.status()).toBe(name === "not found" ? 404 : 200);
    await expect(page.locator("h1")).toHaveCount(1);
    await expect(page.locator("h1")).toBeVisible();

    const results = await new AxeBuilder({ page }).withTags(["wcag2a", "wcag2aa", "wcag21a", "wcag21aa"]).analyze();
    expect(results.violations.map((v) => `${v.id}: ${v.nodes.map((n) => n.target.join(" ")).join(", ")}`)).toEqual([]);

    const width = await page.evaluate(() => [document.documentElement.scrollWidth, document.documentElement.clientWidth]);
    expect(width[0], "no sideways scrolling").toBeLessThanOrEqual(width[1]);

    // Scroll to the end so that lazily loaded screenshots are requested too.
    await page.evaluate(() => window.scrollTo(0, document.body.scrollHeight));
    await page.waitForLoadState("networkidle");
    const broken = await page.evaluate(() => [...document.images].filter((i) => i.complete && i.naturalWidth === 0).map((i) => i.src));
    expect(broken).toEqual([]);
    expect(outside, "requests to another website").toEqual([]);
    expect(errors, "console errors").toEqual([]);
  });
}

test("the section navigation is open on a wide screen and folded on a phone", async ({ page }, testInfo) => {
  await open(page, "use/guides/paths/");
  const current = page.locator(".sidenav a[aria-current=page]");
  if (testInfo.project.name === "desktop") {
    await expect(current).toBeVisible();
    await expect(page.locator(".sidenav > summary")).toBeHidden();
    await expect(page.locator(".toc")).toBeVisible();
  } else {
    await expect(current).toBeHidden();
    await page.locator(".sidenav > summary").click();
    await expect(current).toBeVisible();
    const h1 = await page.locator("h1").boundingBox();
    expect(h1.width, "the title has the width of the screen").toBeGreaterThan(300);
  }
});

test("search finds a guide section and goes there by keyboard", async ({ page }) => {
  await open(page, "");
  const input = page.locator("#site-search");
  await input.fill("writer credits");
  const results = page.locator("#search-results");
  await expect(results).toBeVisible();
  await expect(results.locator(".status")).not.toBeEmpty();
  const first = results.locator("ol a").first();
  await expect(first).toBeVisible();
  await input.press("Enter");
  await expect(first).toBeFocused();
  await page.keyboard.press("Enter");
  await expect(page).toHaveURL(/\/sonstellation\/use\/guides\/[a-z]+\/#/);
  await expect(page.locator("h1")).toBeVisible();
});

test("search answers in the language of the page, and Escape closes it", async ({ page }) => {
  await open(page, "nl/");
  const input = page.locator("#site-search");
  await input.fill("bezetting");
  const results = page.locator("#search-results");
  await expect(results.locator("ol a").first()).toHaveAttribute("href", /\/sonstellation\/nl\//);
  await page.keyboard.press("Escape");
  await expect(results).toBeHidden();
  await input.fill("qqqzzzxxy");
  await expect(results.locator(".status")).toHaveText("Niets gevonden.");
});

test("language links lead to the same page in the other language", async ({ page }) => {
  await open(page, "use/guides/paths/");
  await page.locator("nav.lang a[hreflang=nl]").click();
  await expect(page).toHaveURL(/\/sonstellation\/nl\/use\/guides\/paths\/$/);
  await expect(page.locator("html")).toHaveAttribute("lang", "nl-NL");
  await page.locator("nav.lang a[hreflang=en]").click();
  await expect(page).toHaveURL(/\/sonstellation\/use\/guides\/paths\/$/);
});

test("the skip link moves focus to the content", async ({ page }, testInfo) => {
  test.skip(testInfo.project.name === "phone", "keyboard journey");
  await open(page, "build/install/");
  await page.keyboard.press("Tab");
  await expect(page.locator("a.skip")).toBeFocused();
  await page.keyboard.press("Enter");
  await expect(page.locator("#main")).toBeFocused();
});

test("a page prints without the navigation, dark background or search", async ({ page }) => {
  await open(page, "build/install/");
  await page.emulateMedia({ media: "print" });
  await expect(page.locator(".site-header .main-nav")).toBeHidden();
  await expect(page.locator(".sidenav")).toBeHidden();
  await expect(page.locator("h1")).toBeVisible();
  const background = await page.evaluate(() => getComputedStyle(document.body).backgroundColor);
  expect(["rgb(255, 255, 255)", "rgba(0, 0, 0, 0)"]).toContain(background);
});

test("built for a custom domain, the same site works under /", async ({ page }) => {
  const errors = [];
  page.on("console", (message) => message.type() === "error" && errors.push(message.text()));
  await page.goto(ROOT_SITE);
  await expect(page.locator("form.search")).toBeVisible();
  await page.locator(".main-nav a").first().click();
  await expect(page).toHaveURL(`${ROOT_SITE}use/`);
  await page.locator("#site-search").fill("obsidian");
  await expect(page.locator("#search-results ol a").first()).toHaveAttribute("href", /^\/use\//);
  await page.goto(`${ROOT_SITE}use/guides/howto/`);
  await expect(page.locator("figure.shot img").first()).toHaveJSProperty("complete", true);
  expect(
    await page
      .locator("figure.shot img")
      .first()
      .evaluate((i) => i.naturalWidth),
  ).toBeGreaterThan(0);
  expect(errors).toEqual([]);
});
