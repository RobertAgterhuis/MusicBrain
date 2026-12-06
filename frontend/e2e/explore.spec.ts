// Phase 1 slice 1.6 journeys: FR-001, FR-003, FR-010, FR-015, FR-070, FR-100, FR-102, NFR-02.
import { expect, test } from "@playwright/test";
import { artistUrl, expectNoSeriousA11yViolations, KINGS_X, layoutHash, openPanelTab } from "./fixtures";

test("landing search finds King's X and the artist page shows its members (FR-001, FR-003)", async ({ page }) => {
  await page.goto("/en");
  const box = page.getByRole("combobox", { name: "Search an artist or band" });
  await box.fill("King's X");
  const option = page.getByRole("option").filter({ hasText: "King’s X" }).first();
  await expect(option).toBeVisible({ timeout: 15_000 });
  await expect(page.getByRole("option").first()).toHaveAttribute("aria-selected", "true");
  await option.click();
  await expect(page).toHaveURL(new RegExp(`/en/artist/${KINGS_X}$`), { timeout: 15_000 });
  await expect(page.getByRole("heading", { level: 1, name: "King’s X" })).toBeVisible();
  const members = page.locator(`tbody[data-group="member_of_in"]`);
  await expect(members.locator("th")).toContainText("Members");
  for (const name of ["Doug Pinnick", "Ty Tabor", "Jerry Gaskill"]) {
    await expect(members.getByRole("link", { name, exact: true })).toBeVisible();
  }
});

test("typeahead is keyboard operable (arrows, Enter, Escape)", async ({ page }) => {
  await page.goto("/en");
  const box = page.getByRole("combobox");
  await box.fill("King's X");
  await expect(box).toHaveAttribute("aria-expanded", "true", { timeout: 15_000 });
  await box.press("ArrowDown");
  await box.press("ArrowUp");
  await expect(box).toHaveAttribute("aria-activedescendant", /opt-0$/);
  await box.press("Escape");
  await expect(box).toHaveAttribute("aria-expanded", "false");
  await box.press("Escape");
  await expect(box).toHaveValue("");
  await box.fill("King's X");
  await expect(box).toHaveAttribute("aria-expanded", "true", { timeout: 15_000 });
  await box.press("Enter");
  await expect(page).toHaveURL(new RegExp(`/en/artist/${KINGS_X}$`), { timeout: 15_000 });
});

test("the list view is keyboard navigable and Enter travels (FR-100, FR-010, FR-015)", async ({ page }) => {
  await page.goto(artistUrl(KINGS_X));
  const links = page.locator("#connections a[data-row-link]");
  const count = await links.count();
  expect(count).toBeGreaterThan(2);
  await links.first().focus();
  await page.keyboard.press("ArrowDown");
  await expect(links.nth(1)).toBeFocused();
  await page.keyboard.press("End");
  await expect(links.nth(count - 1)).toBeFocused();
  await page.keyboard.press("Home");
  await expect(links.first()).toBeFocused();
  const target = (await links.first().textContent())?.trim() ?? "";
  await page.keyboard.press("Enter");
  await expect(page).toHaveURL(new RegExp(`trail=${KINGS_X}`));
  await expect(page.getByRole("heading", { level: 1, name: target })).toBeVisible();
  const crumbs = page.getByRole("navigation", { name: "Your trail" });
  await expect(crumbs.getByRole("link", { name: "King’s X" })).toBeVisible();
  await crumbs.getByRole("link", { name: "King’s X" }).click();
  await expect(page).toHaveURL(new RegExp(`/en/artist/${KINGS_X}$`));
});

test("the sky is keyboard navigable and announces the focused star", async ({ page }) => {
  await page.goto(artistUrl(KINGS_X));
  await layoutHash(page);
  const sky = page.getByTestId("sky");
  await sky.focus();
  await expect(sky).toHaveAttribute("data-focused", KINGS_X);
  await page.keyboard.press("ArrowRight");
  await expect(sky).not.toHaveAttribute("data-focused", KINGS_X);
  await expect(page.locator("#sky-live")).not.toBeEmpty();
});

test("no serious or critical axe violations on landing and artist page (WCAG 2.1 AA)", async ({ page }) => {
  await page.goto("/en");
  await expectNoSeriousA11yViolations(page);
  await page.goto(artistUrl(KINGS_X));
  await layoutHash(page);
  await expectNoSeriousA11yViolations(page);
  // Folded discography groups opened (FR-040): their content is scanned too.
  await openPanelTab(page, "discography");
  for (const summary of await page.getByTestId("discography").locator("summary").all()) await summary.click();
  await expectNoSeriousA11yViolations(page);
  await page.goto(artistUrl(KINGS_X, "", "nl"));
  await expectNoSeriousA11yViolations(page);
  await page.goto(artistUrl("00000000-0000-4000-8000-000000000000"));
  await expectNoSeriousA11yViolations(page);
});

test("the same URL gives the same layout, twice and in a fresh browser context (NFR-02, FR-070)", async ({ page, browser }) => {
  const url = artistUrl(KINGS_X, `?trail=8caafd6a-3a82-4e17-afb0-611fe49779b6`);
  await page.goto(url);
  const first = await layoutHash(page);
  await page.reload();
  expect(await layoutHash(page)).toBe(first);
  const other = await browser.newContext({ viewport: { width: 1024, height: 700 } });
  const page2 = await other.newPage();
  await page2.goto(url);
  expect(await layoutHash(page2)).toBe(first);
  await other.close();
  await page.goto(artistUrl(KINGS_X, "?lens=sound"));
  expect(await layoutHash(page)).not.toBe(first);
});

test("reduced motion gives the static tier (FR-102)", async ({ browser }) => {
  const ctx = await browser.newContext({ reducedMotion: "reduce" });
  const page = await ctx.newPage();
  await page.goto(artistUrl(KINGS_X));
  const sky = page.getByTestId("sky");
  await expect(sky).toHaveAttribute("data-sky-phase", /ready|unavailable/, { timeout: 20_000 });
  if ((await sky.getAttribute("data-sky-phase")) === "ready") await expect(sky).toHaveAttribute("data-sky-tier", "static");
  await ctx.close();
});

test("an unknown artist gives a 404 page", async ({ page }) => {
  const res = await page.goto(artistUrl("00000000-0000-4000-8000-000000000000"));
  expect(res?.status()).toBe(404);
  await expect(page.getByRole("heading", { level: 1 })).toHaveText("This star is not in our sky");
});

test("the render bench page does not exist unless SONSTELLATION_BENCH=1", async ({ page }) => {
  test.skip(!!process.env.BENCH, "the bench run enables the page on purpose");
  const res = await page.goto("/en/bench/sky");
  expect(res?.status()).toBe(404);
});

test("the discography lists albums in release order and folds the long tail (FR-040)", async ({ page }) => {
  await page.goto("/en/artist/c8f5272e-8a94-4807-9099-70181e92fc46");
  await openPanelTab(page, "discography");
  const disco = page.getByTestId("discography");
  await expect(disco.getByRole("heading", { name: "Discography" })).toBeVisible();
  await expect(disco.getByRole("heading", { name: /^Albums \(\d+\)$/ })).toBeVisible();
  // 4.0m: the link ends with a visually hidden "(opens in a new tab)".
  await expect(disco.getByRole("link").first()).toHaveText(/^Out of the Silent Planet( |$)/);
  await expect(disco.getByRole("link").first()).toHaveAttribute("href", /^https:\/\/musicbrainz\.org\/release-group\/[0-9a-f-]{36}$/);
  await expect(disco.locator("details").first()).not.toHaveAttribute("open", "");
  await expect(disco.getByText("Releases: MusicBrainz (CC0).", { exact: false })).toBeVisible();
});
