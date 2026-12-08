// Slice 3.6 journey: NFR-06 — download my data (every table, notes as Markdown), delete my account with confirmation, sign out, land on the
// goodbye page; signing in again starts an empty account; the admin sees the account to remove in Keycloak (D-42). axe en/nl. Uses its own
// Keycloak user (infra/keycloak/provision-dev-users.sh) because it deletes that user's Sonstellation account on every run (skipped without
// the local Keycloak, D-34). The journey signs in itself, through the sign-in screen (D-58): it ends the session it uses.
import type { Page } from "@playwright/test";
import {
  accountOf,
  artistUrl,
  expect,
  expectNoSeriousA11yViolations,
  KINGS_X,
  signedInHeader,
  signInThroughKeycloak,
  signInUnavailable,
  test,
} from "./fixtures";
import { listUser, userListUnavailable } from "./user-list";
import { bytes, unzip } from "./zip";

const LEAVER = "leaver";
const ADMIN = "admin";

async function signIn(page: Page, url: string, role: "leaver" | "admin") {
  await signInThroughKeycloak(page, url, accountOf(role));
  await page.waitForURL((u) => u.pathname === new URL(url, "http://x").pathname);
  await signedInHeader(page);
}

test.describe("the leaver", () => {
  test.use({ role: "anonymous" });
  test.skip(signInUnavailable() !== null, signInUnavailable() ?? "");
  // What this journey writes on the stack it runs on, by design, to its own account only (e2e-leaver): a note, then "delete my account"
  // — which removes that account's data and its entry of the user list and leaves one row for the administrator ("Deleted accounts to
  // remove in Keycloak", D-42; nothing in the job queue, no worker needed). The entry is put back with the developer command before the
  // journey (an aborted run), in the middle, and in afterAll — so also when an assertion fails the leaver is on the list again.
  test.skip(userListUnavailable() !== null, userListUnavailable() ?? "");
  test.beforeAll(() => listUser(accountOf(LEAVER).username, "user"));
  test.afterAll(() => listUser(accountOf(LEAVER).username, "user"));

  test("my data downloads, my account deletes after confirmation and nothing comes back (NFR-06, D-42)", async ({ page, browser }) => {
    // A long journey; under the full parallel suite it can pass 30 s (slice 3.11), alone it takes about 10 s.
    test.setTimeout(120_000);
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

    // Signing in again (the Keycloak user stays until an administrator removes it) gives nothing: leaving also took the person off
    // the user list (slice 4.9), so the account that still exists in Keycloak has no access.
    await signInThroughKeycloak(page, artistUrl(KINGS_X), accountOf(LEAVER));
    await expect(page.getByTestId("no-access")).toBeVisible({ timeout: 15_000 });

    // Listed again, as an administrator would: the account starts empty — the note is gone. (The web tier remembers "no access" for
    // a few seconds, so the page is asked again until it is the artist page.)
    listUser(accountOf(LEAVER).username, "user");
    await expect(async () => {
      await page.goto(artistUrl(KINGS_X));
      await expect(page.locator('[data-testid="note-editor"][data-kind="artist"] summary')).toBeVisible({ timeout: 5_000 });
    }).toPass({ timeout: 40_000 });
    await signedInHeader(page);
    await page.locator('[data-testid="note-editor"][data-kind="artist"] summary').click();
    await expect(page.locator('[data-testid="note-editor"][data-kind="artist"]').getByRole("textbox")).toHaveValue("");

    const context = await browser.newContext();
    const admin = await context.newPage();
    await signIn(admin, "/en/admin", ADMIN);
    await expect(admin.getByTestId("account-deletion").first()).toBeVisible();
    await expectNoSeriousA11yViolations(admin);
    await context.close();
  });
});

test("the account page speaks Dutch (NFR-06, D-06)", async ({ page }) => {
  await page.goto("/nl/me/account");
  await expect(page.getByRole("heading", { level: 1 })).toHaveText("Je gegevens en account");
  await expect(page.getByTestId("account-export")).toBeVisible();
  await expectNoSeriousA11yViolations(page);
});
