// Slices 4.3 and 4.4 journeys: the admin screen's "Source data" and "Database" cards behind a real Keycloak sign-in, axe on desktop and phone.
// The read-only journeys always run where admin.spec runs. The journeys that enqueue jobs (Check now, Run maintenance now) only run with
// OPS_E2E=1, against a throwaway stack with a worker (never the full local data): they start real jobs. OPS_SCREENSHOTS_OUT=<dir> also
// saves the two cards on desktop and phone.
import { expect, test, type Page } from "@playwright/test";
import { expectNoSeriousA11yViolations } from "./fixtures";

const ADMIN = { username: process.env.E2E_ADMIN_USERNAME ?? "e2e-admin@example.invalid", password: process.env.E2E_ADMIN_PASSWORD };
const port = Number(process.env.E2E_PORT ?? 3100);
const shots = process.env.OPS_SCREENSHOTS_OUT;

test.skip(
  !ADMIN.password || !process.env.AUTH_SECRET || !process.env.AUTH_KEYCLOAK_ISSUER || !process.env.AUTH_KEYCLOAK_ID,
  "needs the local Keycloak and the AUTH_* / E2E_* values from .env",
);
test.use({ baseURL: `http://localhost:${port}` });
// One job queue: the journeys run one after another.
test.describe.configure({ mode: "serial" });

async function signIn(page: Page, locale = "en") {
  await page.goto(`/${locale}/admin`);
  await page.getByTestId("sign-in").click();
  await page.waitForURL(/\/realms\/sonstellation\/protocol\/openid-connect\/auth/);
  await page.locator("#username").fill(ADMIN.username);
  await page.locator("#password").fill(ADMIN.password!);
  await page.locator("#kc-login").click();
  await page.waitForURL((url) => url.pathname === `/${locale}/admin`);
}

/** Waits until no chain is unfinished (the cards refresh every 5 s while one runs). */
async function idle(page: Page) {
  await expect(page.getByTestId("run-maintenance")).toBeEnabled({ timeout: 120_000 });
}

test("an admin sees every source, the worker's disks, the daily check and the database (D-53, D-54)", async ({ page }) => {
  await signIn(page);
  const card = page.getByTestId("source-data");
  await expect(card).toBeVisible();
  for (const source of ["musicbrainz", "wikimedia", "discogs"]) {
    await expect(page.getByTestId(`source-${source}`)).toBeVisible();
    await expect(page.getByTestId(`badge-${source}`)).not.toBeEmpty();
  }
  await expect(page.getByTestId("source-data-disk")).toBeVisible();
  await expect(page.getByTestId("update-check-times")).not.toBeEmpty();
  await expect(page.getByTestId("database-size")).toContainText(/Database size: [\d.,]+ (B|kB|MB|GB|TB)/);
  await expect(page.getByTestId("last-maintenance")).toBeVisible();
  await expect(page.getByRole("link", { name: "Help: source data updates" })).toHaveAttribute("href", /administration#data-updates/);
  await expect(page.getByRole("link", { name: "Help: database maintenance" })).toHaveAttribute("href", /administration#maintenance/);
  await expectNoSeriousA11yViolations(page);
});

test("choosing sources recalculates the estimate on the server, and the confirmation names download, time and that the app stays usable", async ({
  page,
}) => {
  await signIn(page);
  await idle(page);
  const discogs = page.getByTestId("choose-discogs");
  if (!(await discogs.isChecked())) await discogs.check();
  await expect(page).toHaveURL(/[?&]sources=[^&#]*discogs/, { timeout: 15_000 });
  await expect(discogs).toBeChecked();
  for (const other of ["musicbrainz", "wikimedia"]) {
    const box = page.getByTestId(`choose-${other}`);
    if (await box.isChecked()) {
      await box.uncheck();
      await expect(box).not.toBeChecked({ timeout: 15_000 });
    }
  }
  await expect(page).toHaveURL(/[?&]sources=discogs(&|#|$)/, { timeout: 15_000 });
  const estimate = page.getByTestId("update-estimate");
  await expect(estimate).not.toHaveText("Choose at least one source.");

  const update = page.getByTestId("update-now");
  if (await update.isDisabled()) {
    // No size known yet (never checked) or not enough room: the reason is on the card.
    await expect(estimate).toHaveText(/not known yet|Not enough room/);
  } else {
    await update.click();
    const dialog = page.getByTestId("update-confirm");
    await expect(dialog).toBeVisible();
    await expect(dialog.getByRole("heading")).toHaveText("Update Discogs?");
    await expect(dialog.getByTestId("confirm-download")).toHaveText(
      /^(Downloads [\d.,]+ (B|kB|MB|GB|TB)\.|The download size is not known yet\.)$/,
    );
    await expect(dialog.getByTestId("confirm-duration")).not.toBeEmpty();
    await expect(dialog).toContainText("Sonstellation stays usable");
    await expectNoSeriousA11yViolations(page);
    await dialog.getByRole("button", { name: "Cancel" }).click();
    await expect(dialog).toBeHidden();
  }

  // Nothing chosen: the button is off and the card says why.
  await page.getByTestId("choose-discogs").uncheck();
  await expect(estimate).toHaveText("Choose at least one source.", { timeout: 15_000 });
  await expect(update).toBeDisabled();
});

test("the cards in Dutch, and on a phone", async ({ page }) => {
  await signIn(page, "nl");
  await expect(page.getByRole("heading", { name: "Brondata" })).toBeVisible();
  await expect(page.getByTestId("database-size")).toContainText("Grootte van de database");
  await page.setViewportSize({ width: 390, height: 844 });
  await expect(page.getByTestId("source-data")).toBeVisible();
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(390);
  await expectNoSeriousA11yViolations(page);
});

test("screenshots of the two cards on desktop and phone", async ({ page }) => {
  test.skip(!shots, "set OPS_SCREENSHOTS_OUT to a folder");
  await signIn(page);
  for (const [name, viewport] of [
    ["desktop", { width: 1440, height: 900 }],
    ["phone", { width: 390, height: 844 }],
  ] as const) {
    await page.setViewportSize(viewport);
    await page.goto("/en/admin");
    await expect(page.getByTestId("source-data")).toBeVisible();
    await page.locator("#source-data").screenshot({ path: `${shots}/source-data-${name}.png` });
    await page.locator("#database").screenshot({ path: `${shots}/database-${name}.png` });
  }
});

test.describe("with a worker on a throwaway stack (OPS_E2E=1)", () => {
  test.skip(process.env.OPS_E2E !== "1", "starts real jobs: only on a throwaway stack with a worker");

  test("Run maintenance now runs one maintenance job, and the card shows its report (D-54)", async ({ page }) => {
    await signIn(page);
    await idle(page);
    await page.getByTestId("run-maintenance").click();
    await expect(page.getByTestId("maintenance-status")).toHaveText("Maintenance started.", { timeout: 15_000 });
    // The chain finishes (fixtures: well under a minute) and the card shows the new run.
    await idle(page);
    await expect(page.getByTestId("last-maintenance")).toHaveAttribute("data-state", "succeeded");
    await expect(page.getByTestId("maintenance-summary")).toContainText("vacuumed and analysed");
    // admin.spec may write audit rows at the same time: look for the row, not at the top.
    await expect(page.getByTestId("audit").getByRole("row").filter({ hasText: "Maintenance started" }).first()).toContainText(
      ADMIN.username,
    );
    await expectNoSeriousA11yViolations(page);
  });

  test("Check now asks the sources and the card shows when it last checked (D-53)", async ({ page }) => {
    await signIn(page);
    await idle(page);
    await page.getByTestId("check-now").click();
    await expect(page.getByTestId("check-status")).toHaveText("Check started.", { timeout: 15_000 });
    await expect(page.getByTestId("source-data-chain")).toBeVisible({ timeout: 15_000 });
    await idle(page);
    await expect(page.getByTestId("source-data-chain")).toHaveAttribute("data-state", "succeeded", { timeout: 15_000 });
    await expect(page.getByTestId("update-check-times")).toContainText("Last check");
    await expect(page.getByTestId("audit").getByRole("row").filter({ hasText: "Update check started" }).first()).toContainText(
      ADMIN.username,
    );
  });
});
