// Slice 3.1 journeys: FR-090 accounts (sign in / out), D-36 invite only, D-06 login pages in the page's language, axe. Since the sign-in
// wall (D-58) a page without a session is the sign-in screen (wall.spec.ts has its journeys); these sign in through the header's link,
// which the sign-in screen keeps. Needs the local Keycloak with the users from infra/keycloak/provision-dev-users.sh and the AUTH_* /
// E2E_* values from .env; skipped without them (CI has no Keycloak, D-34).
import type { Page } from "@playwright/test";
import { accountOf, artistUrl, expect, expectNoSeriousA11yViolations, KINGS_X, signInUnavailable, test } from "./fixtures";

async function signInFromHeader(page: Page, url: string, who: { username: string; password: string }) {
  await page.goto(url);
  await page.getByTestId("account-sign-in").first().click();
  await page.waitForURL(/\/realms\/sonstellation\/protocol\/openid-connect\/auth/);
  await page.locator("#username").fill(who.username);
  await page.locator("#password").fill(who.password);
  await page.locator("#kc-login").click();
}

test.describe("without a session", () => {
  test.use({ role: "anonymous" });
  test.skip(signInUnavailable() !== null, signInUnavailable() ?? "");

  test("every page offers sign-in in the header, back to the same page (FR-090)", async ({ page }) => {
    for (const url of ["/en", artistUrl(KINGS_X, "?lens=credits"), "/nl/path", "/en/help/explore"]) {
      await page.goto(url);
      const link = page.getByTestId("account-sign-in").first();
      await expect(link).toBeVisible();
      const returnTo = new URL((await link.getAttribute("href")) ?? "", "http://x").searchParams.get("returnTo");
      expect(returnTo).toBe(url);
      await expectNoSeriousA11yViolations(page);
    }
  });

  test("the login page has no self-registration (D-36) and speaks the page's language (D-06)", async ({ page }) => {
    await page.goto(artistUrl(KINGS_X, "", "nl"));
    await page.getByTestId("account-sign-in").first().click();
    await page.waitForURL(/\/protocol\/openid-connect\/auth/);
    await expect(page.locator("#username")).toBeVisible();
    await expect(page.locator("html")).toHaveAttribute("lang", "nl");
    await expect(page.getByRole("link", { name: /register|registreren/i })).toHaveCount(0);
  });

  test("a user signs in for an artist page, returns there without admin access and signs out (FR-090, ADR 0004 §5)", async ({ page }) => {
    const url = artistUrl(KINGS_X, "", "nl");
    await signInFromHeader(page, url, accountOf("user"));
    await page.waitForURL((u) => u.pathname === `/nl/artist/${KINGS_X}`);
    const account = page.getByTestId("account").first();
    await expect(account).toHaveAttribute("data-state", "signedIn", { timeout: 15_000 });
    await expect(page.getByTestId("account-admin")).toHaveCount(0);
    await expect(page.getByTestId("account-sign-out").first()).toHaveText("Uitloggen");
    await expectNoSeriousA11yViolations(page);

    await page.getByTestId("account-sign-out").first().click();
    await page.waitForURL((u) => u.pathname === "/nl");
    await expect(page.getByTestId("sign-in-screen")).toBeVisible();
    await expect(page.getByTestId("account").first()).toHaveAttribute("data-state", "signedOut");
  });
});

test.describe("as an administrator", () => {
  test.use({ role: "admin" });

  test("an admin sees the way to the admin screen in the header (FR-110)", async ({ page }) => {
    await page.goto("/en");
    await expect(page.getByTestId("account-admin").first()).toBeVisible({ timeout: 15_000 });
    await page.getByTestId("account-admin").first().click();
    await expect(page).toHaveURL(/\/en\/admin$/);
    await expect(page.getByTestId("settings-form")).toBeVisible();
  });
});
