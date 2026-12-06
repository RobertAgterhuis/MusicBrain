// Slice 2.8 journey: Discogs credits (D-27, ADR 0017) in the Credits lens, with source and licence on every row (FR-042, NFR-07), WCAG 2.1 AA.
import { expect, test } from "@playwright/test";
import { artistUrl, expectNoSeriousA11yViolations, KINGS_X } from "./fixtures";

const discogsRows = (page: import("@playwright/test").Page) =>
  page
    .locator("#connections tbody tr")
    .filter({ has: page.getByRole("link", { name: "CC0" }) })
    .filter({ hasText: "Discogs" });

test("the Credits lens shows Discogs credits with their role, source and licence (D-27)", async ({ page }) => {
  await page.goto(artistUrl(KINGS_X, "?lens=credits"));
  const rows = discogsRows(page);
  await expect(rows.first()).toBeVisible();
  const first = rows.first();
  await expect(first.locator("td").nth(1)).toHaveText(/^(performer|writer|producer|engineer)$/);
  await expect(first.getByRole("link", { name: "CC0" })).toHaveAttribute("href", "https://creativecommons.org/publicdomain/zero/1.0/");
  await expectNoSeriousA11yViolations(page);
});

test("the Discogs credits read the same in Dutch and pass axe", async ({ page }) => {
  await page.goto(artistUrl(KINGS_X, "?lens=credits", "nl"));
  await expect(discogsRows(page).first()).toBeVisible();
  await expectNoSeriousA11yViolations(page);
});
