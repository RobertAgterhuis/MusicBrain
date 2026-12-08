// Slice 3.8 journey: FR-111 — "AI and your notes" on the "AI and your key" page (D-57): off by default per scope, allowed with a timestamp,
// turned off again at once; the provider is named, and without a usable own key the page says nothing is sent (personal-data-consent-v2);
// reachable from the account page and the narration panel. axe en/nl. Needs the local Keycloak (skipped otherwise, D-34). The model is
// never called here (D-28). The journey with an own key is own-key.spec.ts.
import { expect, test, type Page } from "@playwright/test";
import { expectNoSeriousA11yViolations } from "./fixtures";

const USER = { username: process.env.E2E_USER_USERNAME ?? "e2e-user@example.invalid", password: process.env.E2E_USER_PASSWORD };
const port = Number(process.env.E2E_PORT ?? 3100);

test.skip(
  !USER.password || !process.env.AUTH_SECRET || !process.env.AUTH_KEYCLOAK_ISSUER || !process.env.AUTH_KEYCLOAK_ID,
  "needs the local Keycloak and the AUTH_* / E2E_* values from .env",
);
test.use({ baseURL: `http://localhost:${port}` });

async function signIn(page: Page, url: string) {
  await page.goto(url);
  await page.getByTestId("account-sign-in").click();
  await page.waitForURL(/\/realms\/sonstellation\/protocol\/openid-connect\/auth/);
  await page.locator("#username").fill(USER.username);
  await page.locator("#password").fill(USER.password!);
  await page.locator("#kc-login").click();
  await page.waitForURL((u) => u.pathname === new URL(url, "http://x").pathname);
  await expect(page.getByTestId("account")).toHaveAttribute("data-state", "signedIn", { timeout: 15_000 });
}

test("AI consent per scope: allowed with a timestamp, then turned off at once (FR-111)", async ({ page }) => {
  await signIn(page, "/en/me/ai");
  await expect(page.getByRole("heading", { level: 1 })).toHaveText("AI and your key");
  await expect(page.getByRole("heading", { level: 2, name: "AI and your notes" })).toBeVisible();
  await expect(page.getByTestId("consent-provider")).toContainText("with your own key");
  // Rule personal-data-consent-v2: the notice is there exactly while this user has no usable key of their own.
  const keyState = await page.getByTestId("own-ai-key-state").getAttribute("data-state");
  await expect(page.getByTestId("consent-inactive")).toHaveCount(keyState === "usable" ? 0 : 1);
  const notes = page.getByTestId("consent-notes");
  // The e2e user is shared between runs: start from "off".
  if ((await notes.getAttribute("data-active")) === "true") {
    await page.getByTestId("consent-notes-toggle").click();
    await expect(page.getByTestId("consent-outcome")).toHaveAttribute("data-outcome", "revoked");
  }
  await expect(notes).toHaveAttribute("data-active", "false");
  await expectNoSeriousA11yViolations(page);

  await page.getByTestId("consent-notes-toggle").click();
  await expect(page.getByTestId("consent-outcome")).toHaveAttribute("data-outcome", "granted");
  await expect(notes).toHaveAttribute("data-active", "true");
  await expect(page.getByTestId("consent-notes-state")).toContainText("On since");
  await expect(page.getByTestId("consent-personalLinks")).toHaveAttribute("data-active", "false");

  await page.getByTestId("consent-notes-toggle").click();
  await expect(page.getByTestId("consent-outcome")).toHaveAttribute("data-outcome", "revoked");
  await expect(notes).toHaveAttribute("data-active", "false");
  await expect(page.getByTestId("consent-notes-state")).toContainText("Off since");
  await expectNoSeriousA11yViolations(page);

  await page.goto("/en/me/account");
  await page.getByTestId("account-ai").click();
  await expect(page).toHaveURL(/\/en\/me\/ai$/);
});

test("the consent page in Dutch, and signed out it asks to sign in (FR-111, D-06)", async ({ page, browser }) => {
  await signIn(page, "/nl/me/ai");
  await expect(page.getByRole("heading", { level: 1 })).toHaveText("AI en je sleutel");
  await expect(page.getByRole("heading", { level: 2, name: "AI en je notities" })).toBeVisible();
  await expect(page.getByTestId("consent-notes")).toContainText("Je notities");
  await expectNoSeriousA11yViolations(page);

  const context = await browser.newContext({ baseURL: `http://localhost:${port}` });
  const anonymous = await context.newPage();
  await anonymous.goto("/en/me/ai");
  // Behind the sign-in wall (D-58) a visitor without a session never reaches the page: the sign-in screen answers.
  await expect(anonymous.getByTestId("sign-in-screen")).toBeVisible();
  await expect(anonymous.getByTestId("consent-signed-out")).toHaveCount(0);
  await context.close();
});
