// Slice 2.2b journeys: FR-110 admin screen behind a real Keycloak sign-in (ADR 0004, D-29), write-only keys (ADR 0009), audit, axe.
// Needs the local Keycloak with the users from infra/keycloak/provision-dev-users.sh, the API with Authentication__Authority set, and
// E2E_ADMIN_PASSWORD / E2E_USER_PASSWORD from .env. Skipped when those are absent (CI has no Keycloak).
import { expect, test, type Page } from "@playwright/test";
import { expectNoSeriousA11yViolations } from "./fixtures";

const ADMIN = { username: process.env.E2E_ADMIN_USERNAME ?? "e2e-admin@example.invalid", password: process.env.E2E_ADMIN_PASSWORD };
const USER = { username: process.env.E2E_USER_USERNAME ?? "e2e-user@example.invalid", password: process.env.E2E_USER_PASSWORD };
const port = Number(process.env.E2E_PORT ?? 3100);

test.skip(
  !ADMIN.password || !USER.password || !process.env.AUTH_SECRET || !process.env.AUTH_KEYCLOAK_ISSUER || !process.env.AUTH_KEYCLOAK_ID,
  "needs the local Keycloak and the AUTH_* / E2E_* values from .env",
);
// The callback URL in the realm is on localhost, so the whole journey runs there (cookies are per host).
test.use({ baseURL: `http://localhost:${port}` });
// One shared settings row: the journeys that change it run one after another.
test.describe.configure({ mode: "serial" });

async function signIn(page: Page, who: { username: string; password?: string }, locale = "en") {
  await page.goto(`/${locale}/admin`);
  await page.getByTestId("sign-in").click();
  await page.waitForURL(/\/realms\/sonstellation\/protocol\/openid-connect\/auth/);
  await page.locator("#username").fill(who.username);
  await page.locator("#password").fill(who.password!);
  await page.locator("#kc-login").click();
  await page.waitForURL((url) => url.pathname === `/${locale}/admin`);
}

test("signed out, the admin screen offers sign-in and nothing else (FR-110)", async ({ page }) => {
  await page.goto("/en/admin");
  await expect(page.getByTestId("sign-in")).toBeVisible();
  await expect(page.getByTestId("settings-form")).toHaveCount(0);
  await expectNoSeriousA11yViolations(page);
});

test("somebody whose role has no administrative right is refused (D-60: the user list decides, not a role in the token)", async ({
  page,
}) => {
  await signIn(page, USER);
  await expect(page.getByTestId("forbidden")).toBeVisible();
  await expect(page.getByTestId("settings-form")).toHaveCount(0);
  await expect(page.getByTestId("source-data")).toHaveCount(0);
  await expect(page.getByTestId("audit")).toHaveCount(0);
  await expect(page.getByTestId("users-link")).toHaveCount(0);
});

test("an administrator sees every section and the way to Users and rights (D-60)", async ({ page }) => {
  await signIn(page, ADMIN);
  await expect(page.getByTestId("settings-form")).toBeVisible();
  await expect(page.getByTestId("source-data")).toBeVisible();
  await expect(page.getByTestId("audit").or(page.getByText("No changes yet."))).toBeVisible();
  await page.getByTestId("users-link").click();
  await expect(page).toHaveURL(/\/en\/admin\/users$/, { timeout: 15_000 });
  await expect(page.getByTestId("rights-matrix")).toBeVisible();
});

test("an admin signs in, changes a setting and sees it in the change log (FR-110)", async ({ page }) => {
  await signIn(page, ADMIN);
  await expect(page.getByTestId("signed-in-as")).toContainText(ADMIN.username);
  const quota = page.getByLabel("Questions per user per day");
  const next = String(((Number(await quota.inputValue()) + 1) % 50) + 1);
  await quota.fill(next);
  await page.getByRole("button", { name: "Save settings" }).click();
  await expect(page.getByTestId("settings-status")).toHaveText("Settings saved.", { timeout: 15_000 });
  await expect(page.getByTestId("audit").getByRole("row").nth(1)).toContainText("queriesPerUserPerDay");
  await expect(page.getByTestId("audit").getByRole("row").nth(1)).toContainText(`→ ${next}`);
  await expect(page.getByTestId("settings-last-change")).toContainText(ADMIN.username);
  await expectNoSeriousA11yViolations(page);
});

test("an invalid value is marked on its field and nothing is saved", async ({ page }) => {
  await signIn(page, ADMIN);
  await page.getByLabel("Model for narration").fill("not a model!");
  await page.getByRole("button", { name: "Save settings" }).click();
  await expect(page.getByTestId("settings-status")).toHaveText("Check the marked fields.");
  await expect(page.getByLabel("Model for narration")).toHaveAttribute("aria-invalid", "true");
  await expect(page.getByLabel("Model for narration")).toHaveValue("not a model!");
  await expectNoSeriousA11yViolations(page);
});

test("the price table lists a price per model; a broken row is marked, a new model is added and removed again (NFR-08)", async ({
  page,
}) => {
  await signIn(page, ADMIN);
  const table = page.getByTestId("price-table");
  await expect(table.getByRole("textbox", { name: "Model, row 1" })).toHaveValue(/claude-/);
  const rows = await table.getByRole("textbox", { name: /^Model, row/ }).count();
  const spare = rows - 1;
  await table.getByRole("textbox", { name: `Model, row ${spare}` }).fill("e2e-model");
  await table.getByRole("textbox", { name: `Input price, row ${spare}` }).fill("abc");
  await table.getByRole("textbox", { name: `Output price, row ${spare}` }).fill("1");
  await page.getByRole("button", { name: "Save settings" }).click();
  await expect(page.getByTestId("settings-status")).toHaveText("Check the marked fields.");
  await expect(table.getByRole("textbox", { name: `Input price, row ${spare}` })).toHaveAttribute("aria-invalid", "true");
  await expect(table.getByRole("textbox", { name: `Model, row ${spare}` })).toHaveValue("e2e-model");
  await expectNoSeriousA11yViolations(page);

  await table.getByRole("textbox", { name: `Input price, row ${spare}` }).fill("0,25");
  await page.getByRole("button", { name: "Save settings" }).click();
  await expect(page.getByTestId("settings-status")).toHaveText("Settings saved.", { timeout: 15_000 });
  await expect(page.getByTestId("audit").getByRole("row").nth(1)).toContainText("prices");
  await expect(page.getByTestId("audit").getByRole("row").nth(1)).toContainText("e2e-model");

  await page.reload();
  const row = page
    .getByTestId("price-table")
    .getByRole("row")
    .filter({ has: page.locator('input[value="e2e-model"]') });
  for (const box of await row.getByRole("textbox").all()) await box.fill("");
  await page.getByRole("button", { name: "Save settings" }).click();
  await expect(page.getByTestId("settings-status")).toHaveText("Settings saved.", { timeout: 15_000 });
  await expect(page.locator('input[value="e2e-model"]')).toHaveCount(0);
});

test("a stale form gets a conflict instead of overwriting someone else's change (409)", async ({ page, context }) => {
  await signIn(page, ADMIN);
  const other = await context.newPage();
  await other.goto("/en/admin");
  const bump = async (p: Page) => {
    const field = p.getByLabel("Narrations per user per day");
    await field.fill(String(((Number(await field.inputValue()) + 1) % 50) + 1));
    await p.getByRole("button", { name: "Save settings" }).click();
  };
  await bump(other);
  await expect(other.getByTestId("settings-status")).toHaveText("Settings saved.", { timeout: 15_000 });
  await bump(page);
  // The refused save is a server action like the saves above, which get 15 s under the full parallel suite (4.1 integration).
  await expect(page.getByTestId("settings-status")).toContainText("Someone else saved the settings", { timeout: 15_000 });
});

test("a key is write-only: set, shown only as set with its last characters, then removed (ADR 0009)", async ({ page }) => {
  await signIn(page, ADMIN);
  const row = page.getByTestId("credential-discogs");
  const value = `e2e-secret-${Date.now()}-WXYZ`;
  await row.getByLabel("New key for Discogs").fill(value);
  await row.getByRole("button", { name: "Save key" }).click();
  await expect(page.getByTestId("credential-discogs-status")).toContainText("Set");
  await expect(page.getByTestId("credential-discogs-status")).toContainText("ends in WXYZ");
  await expect(page.locator("body")).not.toContainText(value);
  expect(await page.content()).not.toContain(value);
  await expect(page.getByTestId("audit").getByRole("row").nth(1)).toContainText("value not shown");

  await page.getByTestId("credential-discogs").getByRole("button", { name: "Remove key" }).click();
  await expect(page.getByTestId("credential-discogs-status")).toContainText("Not set");
});

test("the Dutch admin screen is translated and accessible", async ({ page }) => {
  await signIn(page, ADMIN, "nl");
  await expect(page.getByRole("heading", { level: 1 })).toHaveText("Instellingen");
  await expect(page.getByRole("button", { name: "Instellingen opslaan" })).toBeVisible();
  await expectNoSeriousA11yViolations(page);
});

test("sign-out ends the session here and at Keycloak (ADR 0004 §8)", async ({ page }) => {
  await signIn(page, ADMIN);
  // The header's account menu has its own "Sign out" once it has loaded; use the admin page's own button.
  await page.locator("#main").getByRole("button", { name: "Sign out" }).click();
  await page.waitForURL((url) => url.pathname === "/en");
  await page.goto("/en/admin");
  await expect(page.getByTestId("sign-in")).toBeVisible();
  // The Keycloak session is gone too: signing in asks for the password again.
  await page.getByTestId("sign-in").click();
  await expect(page.locator("#password")).toBeVisible();
});

test("a returnTo outside the site is ignored (open redirect)", async ({ page }) => {
  const response = await page.request.get("/api/auth/login?returnTo=//evil.example/", { maxRedirects: 0 });
  expect(response.status()).toBe(302);
  // The sign-in provider of this stack (another port on a second installation), never the address asked for.
  const issuer = process.env.AUTH_KEYCLOAK_ISSUER ?? "http://localhost:8081/realms/sonstellation";
  expect(response.headers()["location"]?.startsWith(`${issuer}/`), response.headers()["location"]).toBe(true);
  expect(decodeURIComponent(response.headers()["location"] ?? "")).not.toContain("evil.example");
});

test("sign-out from another site is refused (CSRF)", async ({ page }) => {
  const response = await page.request.post("/api/auth/logout", { headers: { Origin: "https://evil.example" }, maxRedirects: 0 });
  expect(response.status()).toBe(403);
});
