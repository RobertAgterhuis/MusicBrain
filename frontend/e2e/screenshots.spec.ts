// Implementation screenshots for the design record (docs/design/screenshots/impl-*.png). Run with SCREENSHOTS=1.
import path from "node:path";
import { expect, test } from "@playwright/test";
import { artistUrl, KINGS_X } from "./fixtures";

const dir = path.resolve(__dirname, "../../docs/design/screenshots");
test.skip(!process.env.SCREENSHOTS, "set SCREENSHOTS=1 to refresh the implementation screenshots");

test("screenshots at 1440×900", async ({ page }) => {
  await page.setViewportSize({ width: 1440, height: 900 });
  await page.goto("/en");
  await page.screenshot({ path: path.join(dir, "impl-01-landing.png") });
  await page.getByRole("combobox").fill("King's X");
  await expect(page.getByRole("option").first()).toBeVisible({ timeout: 15_000 });
  await page.screenshot({ path: path.join(dir, "impl-01-landing-typeahead.png") });
  await page.goto(artistUrl(KINGS_X, "?trail=28503ab7-8bf2-4666-a7bd-2644bfc7cb1d"));
  await expect(page.getByTestId("sky")).toHaveAttribute("data-sky-phase", /ready|unavailable/, { timeout: 20_000 });
  await page.waitForTimeout(2500);
  await page.screenshot({ path: path.join(dir, "impl-02-artist-kings-x.png") });
  await page.screenshot({ path: path.join(dir, "impl-02-artist-kings-x-full.png"), fullPage: true });
});

test("screenshots at 390×844 (focus mode, listen panel)", async ({ page }) => {
  await page.setViewportSize({ width: 390, height: 844 });
  await page.goto(artistUrl(KINGS_X, "?trail=28503ab7-8bf2-4666-a7bd-2644bfc7cb1d"));
  await expect(page.getByRole("region", { name: /one at a time/ })).toBeVisible();
  await page.screenshot({ path: path.join(dir, "impl-03-focus-mode-mobile.png") });
  await page.getByRole("region", { name: "Listen" }).scrollIntoViewIfNeeded();
  await page.screenshot({ path: path.join(dir, "impl-04-listen-panel-mobile.png") });
});
