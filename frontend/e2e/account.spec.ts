// Slice 3.1 journeys: FR-090 accounts (sign in / out from every page), D-36 invite only, D-06 login pages in the page's language, axe.
// Needs the local Keycloak with the users from infra/keycloak/provision-dev-users.sh and the AUTH_* / E2E_* values from .env; skipped
// without them (CI has no Keycloak, D-34).
import { expect, test, type Page } from "@playwright/test";
import { artistUrl, expectNoSeriousA11yViolations, KINGS_X } from "./fixtures";

const ADMIN = { username: process.env.E2E_ADMIN_USERNAME ?? "e2e-admin@example.invalid", password: process.env.E2E_ADMIN_PASSWORD };
const USER = { username: process.env.E2E_USER_USERNAME ?? "e2e-user@example.invalid", password: process.env.E2E_USER_PASSWORD };
const port = Number(process.env.E2E_PORT ?? 3100);

test.skip(
  !ADMIN.password || !USER.password || !process.env.AUTH_SECRET || !process.env.AUTH_KEYCLOAK_ISSUER || !process.env.AUTH_KEYCLOAK_ID,
  "needs the local Keycloak and the AUTH_* / E2E_* values from .env",
);
test.use({ baseURL: `http://localhost:${port}` });

async function signInFromHeader(page: Page, url: string, who: { username: string; password?: string }) {
  await page.goto(url);
  await page.getByTestId("account-sign-in").click();
  await page.waitForURL(/\/realms\/sonstellation\/protocol\/openid-connect\/auth/);
  await page.locator("#username").fill(who.username);
  await page.locator("#password").fill(who.password!);
  await page.locator("#kc-login").click();
}

test("signed out, every page offers sign-in in the header, back to the same page (FR-090)", async ({ page }) => {
  for (const url of ["/en", artistUrl(KINGS_X, "?lens=credits"), "/nl/path"]) {
    await page.goto(url);
    const link = page.getByTestId("account-sign-in");
    await expect(link).toBeVisible();
    const returnTo = new URL((await link.getAttribute("href")) ?? "", "http://x").searchParams.get("returnTo");
    expect(returnTo).toBe(url);
    await expectNoSeriousA11yViolations(page);
  }
});

test("the login page has no self-registration (D-36) and speaks the page's language (D-06)", async ({ page }) => {
  await page.goto(artistUrl(KINGS_X, "", "nl"));
  await page.getByTestId("account-sign-in").click();
  await page.waitForURL(/\/protocol\/openid-connect\/auth/);
  await expect(page.locator("#username")).toBeVisible();
  await expect(page.locator("html")).toHaveAttribute("lang", "nl");
  await expect(page.getByRole("link", { name: /register|registreren/i })).toHaveCount(0);
});

test("a user signs in from an artist page, returns there without admin access and signs out (FR-090, ADR 0004 §5)", async ({ page }) => {
  const url = artistUrl(KINGS_X, "", "nl");
  await signInFromHeader(page, url, USER);
  await page.waitForURL((u) => u.pathname === `/nl/artist/${KINGS_X}`);
  const account = page.getByTestId("account");
  await expect(account).toHaveAttribute("data-state", "signedIn", { timeout: 15_000 });
  await expect(page.getByTestId("account-admin")).toHaveCount(0);
  await expect(page.getByTestId("account-sign-out")).toHaveText("Uitloggen");
  await expectNoSeriousA11yViolations(page);

  await page.getByTestId("account-sign-out").click();
  await page.waitForURL((u) => u.pathname === "/nl");
  await expect(page.getByTestId("account")).toHaveAttribute("data-state", "signedOut");
});

test("an admin sees the way to the admin screen in the header (FR-110)", async ({ page }) => {
  await signInFromHeader(page, "/en", ADMIN);
  await page.waitForURL((u) => u.pathname === "/en");
  await expect(page.getByTestId("account-admin")).toBeVisible();
  await page.getByTestId("account-admin").click();
  await expect(page).toHaveURL(/\/en\/admin$/);
  await expect(page.getByTestId("settings-form")).toBeVisible();
});
