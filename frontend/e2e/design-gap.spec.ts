// Phase 4.0 (D-47): the implementation of every design screen (docs/design/README.md, screens 01–08) photographed at the design's sizes,
// so it can be laid next to docs/design/screenshots/0n-*.png. Output in artifacts/design-gap/ (git-ignored). Run with DESIGN_GAP=1;
// the map screen (08) needs the local Keycloak and the E2E_* values from .env.
import path from "node:path";
import { expect, test, type Page } from "@playwright/test";
import { artistUrl, KINGS_X } from "./fixtures";

const dir = path.resolve(__dirname, "../../artifacts/design-gap");
const BO_DIDDLEY = "bf659d74-0b61-488c-8a7d-594f43bed9e0";
const QOTSA = "7dc8f5bd-9d0b-4087-9f73-dc164950bbd8";
const DEEP_PURPLE = "79491354-3d83-40e3-9d8e-7592d58d790a";
const USER = { username: process.env.E2E_USER_USERNAME ?? "e2e-user@example.invalid", password: process.env.E2E_USER_PASSWORD };

test.skip(!process.env.DESIGN_GAP, "set DESIGN_GAP=1 to photograph the implementation of every design screen");
test.describe.configure({ mode: "serial" });

async function skyReady(page: Page) {
  await expect(page.getByTestId("sky")).toHaveAttribute("data-sky-phase", /ready|unavailable/, { timeout: 30_000 });
  await page.waitForTimeout(2500);
}

const shot = (page: Page, name: string, fullPage = false) => page.screenshot({ path: path.join(dir, `${name}.png`), fullPage });

test("desktop screens 01–06 at 1440×900", async ({ page }) => {
  test.setTimeout(180_000);
  await page.setViewportSize({ width: 1440, height: 900 });
  await page.goto("/en");
  await page.waitForTimeout(2000);
  await shot(page, "01-landing-hero");
  await page.getByRole("combobox").first().fill("King's X");
  await expect(page.getByRole("option").first()).toBeVisible({ timeout: 15_000 });
  await shot(page, "01-landing-typeahead");

  await page.goto(artistUrl(KINGS_X, "?trail=28503ab7-8bf2-4666-a7bd-2644bfc7cb1d"));
  await skyReady(page);
  await shot(page, "02-explore-sky");
  await shot(page, "03-side-panel-full", true);

  await page.goto(`/en/path?from=${BO_DIDDLEY}&to=${QOTSA}`);
  await page.waitForTimeout(4000);
  await shot(page, "04-path");
  await shot(page, "04-path-full", true);

  await page.goto(artistUrl(DEEP_PURPLE, "?at=1984"));
  await skyReady(page);
  await shot(page, "05-time");
  await shot(page, "05-time-full", true);

  await page.goto(artistUrl(KINGS_X));
  await skyReady(page);
  await page.getByRole("heading", { name: "Connections" }).scrollIntoViewIfNeeded();
  await shot(page, "06-list-view");
});

test("mobile screen 07 at 390×844", async ({ page }) => {
  await page.setViewportSize({ width: 390, height: 844 });
  await page.goto(artistUrl(KINGS_X));
  await page.waitForTimeout(4000);
  await shot(page, "07-mobile-focus");
  await shot(page, "07-mobile-full", true);
});

test("map screen 08 at 1440×900", async ({ page }) => {
  test.skip(!USER.password, "needs E2E_USER_PASSWORD");
  test.setTimeout(90_000);
  await page.setViewportSize({ width: 1440, height: 900 });
  await page.goto("/en/me/maps");
  await page.getByTestId("account-sign-in").click();
  await page.waitForURL(/\/realms\/sonstellation\/protocol\/openid-connect\/auth/);
  await page.locator("#username").fill(USER.username);
  await page.locator("#password").fill(USER.password!);
  await page.locator("#kc-login").click();
  await page.waitForURL(/\/en\/me\/maps/);
  await shot(page, "08-my-maps");
  const first = page.locator('a[href*="/en/map/"]').first();
  if (await first.count()) {
    await first.click();
    await page.waitForURL(/\/en\/map\//);
    await page.waitForTimeout(4000);
    await shot(page, "08-map");
    await shot(page, "08-map-full", true);
  }
});
