// Slice 2.6 journeys: FR-020 (lenses), FR-021 (filters), FR-070 (all of it in the URL), NFR-02, WCAG 2.1 AA.
import { expect, test } from "@playwright/test";
import { artistUrl, expectNoSeriousA11yViolations, layoutHash } from "./fixtures";

// The URL is written when the server render commits; under the full parallel suite, with the sky drawing, that can pass 5 s (4.0b).
const URL_SETTLE = { timeout: 15_000 };

const DEEP_PURPLE = "79491354-3d83-40e3-9d8e-7592d58d790a";
const rows = (page: import("@playwright/test").Page) => page.locator("#connections a[data-row-link]");

test("a genre filter narrows the neighbours and lives in the URL (FR-021, FR-070)", async ({ page }) => {
  await page.goto(artistUrl(DEEP_PURPLE));
  const before = await rows(page).count();
  const panel = page.getByTestId("filters");
  await panel.locator("summary").click();
  const genre = panel.getByRole("group", { name: "Genre" }).getByRole("checkbox").first();
  await genre.check();
  await expect(page).toHaveURL(/[?&]genre=[a-z]+/, URL_SETTLE);
  await expect(panel.locator("summary")).toHaveText("Filters (1 active)");
  await expect(genre).toBeChecked();
  expect(await rows(page).count()).toBeLessThanOrEqual(before);

  await panel.getByRole("button", { name: "Clear filters" }).click();
  await expect(page).not.toHaveURL(/genre=/, URL_SETTLE);
  await expect(rows(page)).toHaveCount(before);
});

test("a filter that matches nobody shows the empty state; the lens switch keeps filters, not types (FR-020)", async ({ page }) => {
  await page.goto(artistUrl(DEEP_PURPLE, "?country=AQ&types=member_of"));
  await expect(page.getByTestId("relations-empty")).toHaveText("No relations in this lens with these filters.");
  await page.getByRole("navigation", { name: "Lens" }).getByRole("link", { name: "Credits" }).click();
  await expect(page).toHaveURL(/lens=credits/, URL_SETTLE);
  await expect(page).toHaveURL(/country=AQ/, URL_SETTLE);
  await expect(page).not.toHaveURL(/types=/, URL_SETTLE);
});

test("relation types narrow to the chosen ones; the last one cannot be switched off", async ({ page }) => {
  await page.goto(artistUrl(DEEP_PURPLE, "?types=member_of"));
  const types = page.getByTestId("filters").getByRole("group", { name: "Relation type" });
  await expect(types.getByRole("checkbox", { name: "Member of" })).toBeDisabled();
  await expect(page.locator(`tbody[data-group^="side_project"]`)).toHaveCount(0);
  await types.getByRole("checkbox", { name: "Side project" }).check();
  await expect(page).toHaveURL(/types=member_of,side_project/, URL_SETTLE);
});

test("the same filtered URL gives the same layout (NFR-02) and the panel passes axe, in Dutch too", async ({ page, browser }) => {
  const url = artistUrl(DEEP_PURPLE, "?genre=rock&era=1960-1979");
  await page.goto(url);
  const first = await layoutHash(page);
  const other = await (await browser.newContext()).newPage();
  await other.goto(url);
  expect(await layoutHash(other)).toBe(first);

  await expect(page.getByTestId("filters")).toHaveAttribute("open", "");
  await expect(page.getByLabel("Era from")).toHaveValue("1960");
  await expectNoSeriousA11yViolations(page);

  await page.goto(artistUrl(DEEP_PURPLE, "?genre=rock", "nl"));
  await expect(page.getByTestId("filters").locator("summary")).toHaveText("Filters (1 actief)");
  await expectNoSeriousA11yViolations(page);
});
