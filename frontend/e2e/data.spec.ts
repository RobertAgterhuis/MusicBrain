// Slice 3.6 journey: NFR-06 — download my data (every table, notes as Markdown), delete my account with confirmation, sign out, land on the
// goodbye page; signing in again starts an empty account; the admin sees the account to remove in Keycloak (D-42). axe en/nl. Uses its own
// Keycloak user (infra/keycloak/provision-dev-users.sh) because it deletes that user's Sonstellation account on every run (skipped without
// the local Keycloak, D-34).
import { expect, test, type Page } from "@playwright/test";
import { artistUrl, expectNoSeriousA11yViolations, KINGS_X } from "./fixtures";
import { bytes, unzip } from "./zip";

const LEAVER = { username: process.env.E2E_LEAVER_USERNAME ?? "e2e-leaver@example.invalid", password: process.env.E2E_USER_PASSWORD };
const ADMIN = { username: process.env.E2E_ADMIN_USERNAME ?? "e2e-admin@example.invalid", password: process.env.E2E_ADMIN_PASSWORD };
const port = Number(process.env.E2E_PORT ?? 3100);

test.skip(
  !LEAVER.password || !ADMIN.password || !process.env.AUTH_SECRET || !process.env.AUTH_KEYCLOAK_ISSUER || !process.env.AUTH_KEYCLOAK_ID,
  "needs the local Keycloak and the AUTH_* / E2E_* values from .env",
);
test.use({ baseURL: `http://localhost:${port}` });

async function signIn(page: Page, url: string, who: { username: string; password?: string }) {
  await page.goto(url);
  await page.getByTestId("account-sign-in").click();
  await page.waitForURL(/\/realms\/sonstellation\/protocol\/openid-connect\/auth/);
  await page.locator("#username").fill(who.username);
  await page.locator("#password").fill(who.password!);
  await page.locator("#kc-login").click();
  await page.waitForURL((u) => u.pathname === new URL(url, "http://x").pathname);
  await expect(page.getByTestId("account")).toHaveAttribute("data-state", "signedIn", { timeout: 15_000 });
}

test("my data downloads, my account deletes after confirmation and nothing comes back (NFR-06, D-42)", async ({ page, browser }) => {
  // A long journey; under the full parallel suite it can pass 30 s (slice 3.11), alone it takes about 10 s.
  test.setTimeout(60_000);
  await signIn(page, artistUrl(KINGS_X), LEAVER);
  const note = `Gretchen goes to Nebraska ${Date.now()}`;
  const editor = page.locator('[data-testid="note-editor"][data-kind="artist"]');
  await editor.locator("summary").click();
  await editor.getByRole("textbox").fill(note);
  await editor.getByRole("button", { name: "Save note" }).click();
  await expect(editor.getByTestId("note-status")).toHaveAttribute("data-status", "saved");

  await page.getByTestId("account-data").click();
  await page.waitForURL("**/en/me/account");
  await expect(page.getByRole("heading", { level: 1 })).toHaveText("Your data and account");
  await expectNoSeriousA11yViolations(page);
  const waiting = page.waitForEvent("download");
  await page.getByTestId("account-export").getByRole("button").click();
  const download = await waiting;
  expect(download.suggestedFilename()).toBe("sonstellation-my-data.zip");
  const files = unzip(await bytes(download));
  for (const table of ["user_account", "map", "note", "note_version", "trail", "trail_step", "favourite", "personal_link"]) {
    expect(files.has(`sonstellation-my-data/tables/${table}.json`), table).toBe(true);
  }
  expect(files.get(`sonstellation-my-data/notes/artist--${KINGS_X}.md`)).toBe(`${note}\n`);
  expect(files.get("sonstellation-my-data/README.md")).toContain("issuer and subject only");

  // Unconfirmed: the native required box stops the form; without it the server refuses too.
  const deletion = page.getByTestId("account-delete");
  await deletion.locator("summary").click();
  await expectNoSeriousA11yViolations(page);
  await deletion.getByRole("checkbox").check();
  await deletion.getByRole("button", { name: "Yes, delete my account" }).click();
  await page.waitForURL("**/en/goodbye");
  await expect(page.getByTestId("goodbye")).toHaveText("Your account is deleted");
  await expect(page.getByTestId("account")).toHaveAttribute("data-state", "signedOut");
  await expectNoSeriousA11yViolations(page);

  // Signing in again (the Keycloak user stays until an administrator removes it) starts empty: the note is gone.
  await signIn(page, artistUrl(KINGS_X), LEAVER);
  await page.locator('[data-testid="note-editor"][data-kind="artist"] summary').click();
  await expect(page.locator('[data-testid="note-editor"][data-kind="artist"]').getByRole("textbox")).toHaveValue("");

  const context = await browser.newContext();
  const admin = await context.newPage();
  await signIn(admin, "/en/admin", ADMIN);
  await expect(admin.getByTestId("account-deletion").first()).toBeVisible();
  await expectNoSeriousA11yViolations(admin);
  await context.close();
});

test("the account page speaks Dutch and asks a signed-out visitor to sign in (NFR-06, D-06)", async ({ page }) => {
  await page.goto("/nl/me/account");
  await expect(page.getByRole("heading", { level: 1 })).toHaveText("Je gegevens en account");
  await expect(page.getByTestId("account-signed-out")).toBeVisible();
  await expectNoSeriousA11yViolations(page);
});
