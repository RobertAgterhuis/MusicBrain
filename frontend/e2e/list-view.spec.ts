// Slice 4.0h (design 06, FR-100, FR-070): the list view over the sky — header button and L key, ?view=list in the URL, a modal dialog
// that returns focus, SHOW chips, keyboard travel. Slice 4.0i (design 07): the one-row phone header with lens and menu popovers.
import type { Page } from "@playwright/test";
import { artistUrl, expect, expectNoSeriousA11yViolations, KINGS_X, test } from "./fixtures";

const URL_SETTLE = { timeout: 15_000 };
/** An arbitrary artist id, only the other end of a mocked personal link (never fetched). */
const KINGS_X_FRIEND = "2c6c4ae3-ef24-4c63-9b4b-3d3eb75d4e8e";

async function hydrated(page: Page) {
  await expect(page.getByTestId("account").first()).not.toHaveAttribute("data-state", "loading", { timeout: 15_000 });
}

test.describe("list view (design 06)", () => {
  test("opens from the header as a modal dialog in the URL, moves with the keys and returns focus on Escape (FR-100)", async ({ page }) => {
    await page.goto(artistUrl(KINGS_X));
    await hydrated(page);
    const dialog = page.getByRole("dialog", { name: /List view of the connections of King.s X/ });
    await expect(dialog).toBeHidden();

    const trigger = page.getByTestId("list-view-open");
    await expect(trigger).toHaveAccessibleName("List view");
    await trigger.click();
    await expect(dialog).toBeVisible();
    await expect(page).toHaveURL(/[?&]view=list$/, URL_SETTLE);
    expect(await dialog.evaluate((d) => d.matches(":modal"))).toBe(true);
    await expect(dialog).toHaveAttribute("aria-modal", "true");

    const rows = dialog.locator("a[data-row-link]");
    await expect(rows.first()).toBeFocused();
    await page.keyboard.press("ArrowDown");
    await expect(rows.nth(1)).toBeFocused();
    await page.keyboard.press("End");
    await expect(rows.last()).toBeFocused();
    await expect(dialog.getByTestId("list-view-count")).toContainText(/^\d+ of \d+ connections · grouped by type · all years$/);
    await expectNoSeriousA11yViolations(page);

    await page.keyboard.press("Escape");
    await expect(dialog).toBeHidden();
    await expect(page).not.toHaveURL(/view=list/, URL_SETTLE);
    await expect(trigger).toBeFocused();
  });

  test("the L key opens and closes it, but not while typing in the search box", async ({ page }) => {
    await page.goto(artistUrl(KINGS_X, "?lens=people"));
    await hydrated(page);
    const dialog = page.getByTestId("list-view");
    await page.getByRole("combobox").first().fill("l");
    await expect(dialog).toHaveAttribute("data-open", "false");
    await page.getByRole("combobox").first().fill("");

    await page.locator("body").click({ position: { x: 5, y: 600 } });
    await page.keyboard.press("l");
    await expect(dialog).toHaveAttribute("data-open", "true");
    await expect(page).toHaveURL(/\?lens=people&view=list$|\?view=list$/, URL_SETTLE);
    await page.keyboard.press("L");
    await expect(dialog).toHaveAttribute("data-open", "false");
    await expect(page).not.toHaveURL(/view=list/, URL_SETTLE);
  });

  test("a shared ?view=list URL opens it at once; the chips narrow the groups; Back to the sky closes; Enter travels", async ({ page }) => {
    await page.goto(artistUrl(KINGS_X, "?view=list"));
    const dialog = page.getByRole("dialog");
    await expect(dialog).toBeVisible();
    await expect(dialog.getByRole("heading", { name: "Connections" })).toBeVisible();
    await hydrated(page);
    await expect.poll(() => dialog.evaluate((d) => d.matches(":modal"))).toBe(true);

    const groups = dialog.locator("tbody[data-group]");
    const before = await groups.count();
    expect(before).toBeGreaterThan(1);
    const chips = dialog.getByTestId("list-view-chips").getByRole("button");
    await expect(chips).toHaveCount(before);
    const second = chips.nth(1);
    await expect(second).toHaveAttribute("aria-pressed", "true");
    await second.click();
    await expect(second).toHaveAttribute("aria-pressed", "false");
    await expect(groups).toHaveCount(before - 1);
    await second.click();
    await expect(groups).toHaveCount(before);

    await dialog.getByRole("link", { name: "Back to the sky" }).click();
    await expect(dialog).toBeHidden();
    await expect(page).not.toHaveURL(/view=list/, URL_SETTLE);
    await expect(page.getByTestId("list-view-open")).toBeFocused();

    await page.keyboard.press("l");
    const first = page.getByRole("dialog").locator("a[data-row-link]").first();
    await expect(first).toBeFocused();
    const target = ((await first.textContent()) ?? "").trim();
    await page.keyboard.press("Enter");
    await expect(page.getByRole("heading", { level: 1, name: target })).toBeVisible({ timeout: 15_000 });
    await expect(page).toHaveURL(new RegExp(`trail=${KINGS_X}`));
    await expect(page).not.toHaveURL(/view=list/);
    await expect(page.getByRole("dialog")).toBeHidden();
  });

  test('signed in, the visitor\'s own links form a dotted "Your links" group with its own chip (FR-093)', async ({ page }) => {
    // The account and the links are answered in the browser, so nothing is written for this check.
    await page.route("**/api/account", (r) =>
      r.fulfill({ json: { signedIn: true, name: null, hasAccess: true, role: "user", rights: ["use-app"] } }),
    );
    await page.route("**/api/me/links?*", (r) =>
      r.fulfill({
        json: [
          { id: "00000000-0000-4000-8000-000000000001", other: { mbid: KINGS_X_FRIEND, name: "Living Colour" }, label: "reminds me of" },
        ],
      }),
    );
    await page.goto(artistUrl(KINGS_X, "?view=list"));
    const dialog = page.getByRole("dialog");
    const personal = dialog.getByTestId("list-view-personal");
    await expect(personal).toBeVisible({ timeout: 15_000 });
    await expect(personal).toContainText("Your links");
    await expect(personal).toContainText("only visible to you");
    await expect(personal.getByRole("link", { name: "Living Colour" })).toHaveAttribute("href", new RegExp(`/en/artist/${KINGS_X_FRIEND}`));
    await expect(personal).toContainText("reminds me of");
    const chip = dialog.getByTestId("list-view-chips").getByRole("button", { name: /Your links/ });
    await chip.click();
    await expect(personal).toBeHidden();
    await expectNoSeriousA11yViolations(page);
  });

  test.describe("without JavaScript", () => {
    test.use({ javaScriptEnabled: false });
    test("the table stays in the page flow and ?view=list renders the list with a way back", async ({ page }) => {
      await page.goto(artistUrl(KINGS_X, "?view=list"));
      await expect(page.locator("#connections a[data-row-link]").first()).toBeAttached();
      const dialog = page.getByTestId("list-view");
      await expect(dialog).toBeVisible();
      await expect(dialog.getByRole("link", { name: "Back to the sky" })).toHaveAttribute("href", `/en/artist/${KINGS_X}`);
    });
  });
});

test.describe("phone header (design 07)", () => {
  test.use({ viewport: { width: 390, height: 844 }, hasTouch: true });

  test("one row: logo mark, search, lens and menu buttons of at least 44 px; every entry stays reachable", async ({ page }) => {
    await page.goto(artistUrl(KINGS_X));
    await hydrated(page);
    const header = page.locator("header").first();
    const home = header.getByRole("link", { name: "Sonstellation home" });
    const search = header.getByRole("combobox");
    const lens = header.getByTestId("header-lens").locator("summary");
    const menu = header.getByTestId("header-menu").locator("summary");
    const boxes = await Promise.all([home, search, lens, menu].map(async (l) => (await l.boundingBox())!));
    const centres = boxes.map((b) => b.y + b.height / 2);
    for (const c of centres) expect(Math.abs(c - centres[0]!)).toBeLessThan(6);
    for (const b of [boxes[2]!, boxes[3]!]) {
      expect(b.width).toBeGreaterThanOrEqual(44);
      expect(b.height).toBeGreaterThanOrEqual(44);
    }
    await expect(header.getByText("Sonstellation", { exact: true })).toBeHidden();
    await expect(page.getByRole("navigation", { name: "Lens" })).toBeHidden();

    // Lens popover: People / Sound / Credits, the current one marked.
    await expect(lens).toHaveAccessibleName("Lens: People");
    await lens.click();
    const lensNav = page.getByRole("navigation", { name: "Lens" });
    await expect(lensNav.getByRole("link")).toHaveCount(3);
    await expect(lensNav.getByRole("link", { name: "People" })).toHaveAttribute("aria-current", "page");
    await expectNoSeriousA11yViolations(page);
    await page.keyboard.press("Escape");
    await expect(lensNav).toBeHidden();
    await expect(lens).toBeFocused();

    // Menu: list view, language, account.
    await menu.click();
    const body = header.getByTestId("header-menu");
    await expect(body.getByRole("link", { name: "NL" })).toBeVisible();
    await expect(body.getByTestId("account-sign-out")).toBeVisible();
    await expectNoSeriousA11yViolations(page);
    await body.getByTestId("list-view-open-menu").click();
    const dialog = page.getByRole("dialog");
    await expect(dialog).toBeVisible();
    await expect(page).toHaveURL(/view=list/, URL_SETTLE);
    await page.keyboard.press("Escape");
    await expect(dialog).toBeHidden();
    await expect(menu).toBeFocused();

    await menu.click();
    await body.getByRole("link", { name: "NL" }).click();
    await expect(page).toHaveURL(new RegExp(`/nl/artist/${KINGS_X}`), URL_SETTLE);

    const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
    expect(overflow).toBeLessThanOrEqual(0);
  });

  test("the lens popover travels to another lens", async ({ page }) => {
    await page.goto(artistUrl(KINGS_X));
    await hydrated(page);
    await page.getByTestId("header-lens").locator("summary").click();
    await page.getByRole("navigation", { name: "Lens" }).getByRole("link", { name: "Sound" }).click();
    await expect(page).toHaveURL(/lens=sound/, URL_SETTLE);
    await expect(page.getByTestId("header-lens").locator("summary")).toHaveAccessibleName("Lens: Sound");
  });
});
