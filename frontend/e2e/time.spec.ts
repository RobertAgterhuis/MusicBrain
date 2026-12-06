// Slice 2.5 journeys: FR-030 (time slider), FR-031 (line-up), FR-070 (year in the URL), FR-100 (table alternative), WCAG 2.1 AA.
import { expect, test } from "@playwright/test";
import { artistUrl, expectNoSeriousA11yViolations, openPanelTab } from "./fixtures";

const DEEP_PURPLE = "79491354-3d83-40e3-9d8e-7592d58d790a";

const members = (page: import("@playwright/test").Page) => page.locator(`tbody[data-group="member_of_in"]`);

test("scrubbing Deep Purple 1968 → 1984 → 2022 changes the line-up, the year stays in the URL (FR-030, FR-070)", async ({ page }) => {
  await page.goto(artistUrl(DEEP_PURPLE, "?at=1968"));
  // Hydrated first: a slider moved before hydration is lost (the same race as the demos, CLAUDE.md note 34).
  await expect(page.getByTestId("account")).not.toHaveAttribute("data-state", "loading");
  const slider = page.getByTestId("time-slider");
  await expect(slider).toHaveAttribute("data-at", "1968");
  await expect(members(page).getByRole("link", { name: "Rod Evans", exact: true }).first()).toBeVisible();
  await expect(members(page).getByRole("link", { name: "Ian Gillan", exact: true })).toHaveCount(0);

  await page.getByRole("slider", { name: "Year" }).fill("1984");
  await expect(page).toHaveURL(/[?&]at=1984/, { timeout: 15_000 });
  await expect(slider).toHaveAttribute("data-at", "1984");
  await expect(members(page).getByRole("link", { name: "Ian Gillan", exact: true }).first()).toBeVisible();
  await expect(members(page).getByRole("link", { name: "Rod Evans", exact: true })).toHaveCount(0);
  await expect(slider.getByTestId("time-caption")).toHaveText(/ join$/);

  await page.getByRole("slider", { name: "Year" }).fill("2022");
  await expect(page).toHaveURL(/[?&]at=2022/, { timeout: 15_000 });
  await expect(members(page).getByRole("link", { name: "Ian Paice", exact: true }).first()).toBeVisible();
  await expect(members(page).getByRole("link", { name: "Ritchie Blackmore", exact: true })).toHaveCount(0);
  // A vertical SVG line has a zero-width box, so "visible" does not apply: it must exist (the year is inside the chart span).
  await expect(page.getByTestId("lineup-marker")).toBeAttached();

  await page.getByRole("button", { name: "All years" }).click();
  await expect(page).not.toHaveURL(/[?&]at=/, { timeout: 15_000 });
  await expect(members(page).getByRole("link", { name: "Rod Evans", exact: true }).first()).toBeVisible();
  await expect(members(page).getByRole("link", { name: "Ian Gillan", exact: true }).first()).toBeVisible();
});

test("the slider is keyboard operable and the lens switch keeps the year", async ({ page }) => {
  await page.goto(artistUrl(DEEP_PURPLE, "?at=1984"));
  // Hydrated first: a slider moved before hydration is lost (the same race as the demos, CLAUDE.md note 34).
  await expect(page.getByTestId("account")).not.toHaveAttribute("data-state", "loading");
  const input = page.getByRole("slider", { name: "Year" });
  await input.focus();
  await page.keyboard.press("ArrowRight");
  await expect(page).toHaveURL(/[?&]at=1985/, { timeout: 15_000 });
  await expect(input).toBeFocused();
  await page.getByRole("navigation", { name: "Lens" }).getByRole("link", { name: "Sound" }).click();
  await expect(page).toHaveURL(/lens=sound/, { timeout: 15_000 });
  await expect(page).toHaveURL(/[?&]at=1985/, { timeout: 15_000 });
});

test("relations without a provable date stay, marked as date unknown (time-filter-v1)", async ({ page }) => {
  await page.goto(artistUrl(DEEP_PURPLE, "?at=1968"));
  await expect(page.locator("#connections [data-date-unknown]").first()).toBeVisible();
  await expect(page.getByTestId("time-slider")).toBeVisible();
});

test("the line-up chart has a table alternative and passes axe, in Dutch too (FR-031, FR-100)", async ({ page }) => {
  await page.goto(artistUrl(DEEP_PURPLE, "?at=1984"));
  await openPanelTab(page, "lineup");
  const lineup = page.getByTestId("lineup");
  await expect(lineup.getByRole("img")).toBeVisible();
  await lineup.getByText("Show as a table").click();
  const table = page.getByTestId("lineup-table");
  await expect(table.getByRole("link", { name: "Jon Lord", exact: true }).first()).toBeVisible();
  await expect(table).toContainText("1968");
  await expectNoSeriousA11yViolations(page);

  // The tab is in the URL (D-47): a Dutch link with ?tab=lineup opens on the line-up.
  await page.goto(artistUrl(DEEP_PURPLE, "?at=1984&tab=lineup", "nl"));
  await expect(page.getByRole("heading", { name: "Bezetting door de jaren" })).toBeVisible();
  await expect(page.getByRole("slider", { name: "Jaar" })).toBeVisible();
  await expectNoSeriousA11yViolations(page);
});

test("the time panel plays one year at a time, marks line-up changes on the axis and opens the line-up strip (design 05, D-47)", async ({
  page,
}) => {
  test.setTimeout(60_000);
  await page.goto(artistUrl(DEEP_PURPLE, "?at=1984"));
  await expect(page.getByTestId("account")).not.toHaveAttribute("data-state", "loading");
  const panel = page.getByTestId("time-slider");
  await expect(panel.getByTestId("time-caption")).toContainText("Ian Gillan");
  await expect(panel.getByTestId("time-caption")).toContainText(/ join$/);
  await expect(panel.locator('[data-testid="time-events"] [data-year="1984"]')).toHaveCount(1);
  await expect(panel.getByTestId("lineup-strip")).toBeVisible();

  await panel.getByTestId("time-play").click();
  await expect(panel.getByTestId("time-play")).toHaveAttribute("aria-pressed", "true");
  await expect(page).toHaveURL(/[?&]at=1985/, { timeout: 15_000 });
  await panel.getByTestId("time-play").click();
  await expect(panel).toHaveAttribute("data-playing", "false");
  await expectNoSeriousA11yViolations(page);

  await panel.getByRole("button", { name: "All years" }).click();
  await expect(page).not.toHaveURL(/[?&]at=/, { timeout: 15_000 });
  await expect(panel.getByTestId("lineup-strip")).toHaveCount(0);
});
