// Slice 3.2 journeys: FR-091 trails and maps, D-41 read-only share link (revocable, no account needed), D-38 retention hint, axe en/nl.
// Needs the local Keycloak with the users from infra/keycloak/provision-dev-users.sh and the AUTH_* / E2E_* values from .env; skipped
// without them (CI has no Keycloak, D-34).
import { expect, test, type Page } from "@playwright/test";
import { artistUrl, expectNoSeriousA11yViolations } from "./fixtures";

const USER = { username: process.env.E2E_USER_USERNAME ?? "e2e-user@example.invalid", password: process.env.E2E_USER_PASSWORD };
const port = Number(process.env.E2E_PORT ?? 3100);
const MELVINS = "9ccfbc94-a4f4-42f7-b6f5-d903ab77cccb";
const NIRVANA = "5b11f4ce-a62d-471e-81fc-a69a8278c7da";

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

/** The trail step is sent after the page has loaded; wait for its answer so the next page counts as the next step. */
async function visit(page: Page, url: string) {
  const step = page.waitForResponse((r) => r.url().endsWith("/api/me/trail") && r.request().method() === "POST");
  await page.goto(url);
  expect((await step).status()).toBe(204);
}

test("signed out, my maps asks to sign in and an unknown share link is not found", async ({ page }) => {
  await page.goto("/en/me/maps");
  await expect(page.getByTestId("maps-signed-out")).toBeVisible();
  const missing = await page.goto("/en/shared/AAAAAAAAAAAAAAAAAAAAAA");
  expect(missing?.status()).toBe(404);
});

test("a trail is kept as a map, shared read-only without an account, revoked and deleted (FR-091, D-41)", async ({ page, browser }) => {
  // A long journey; under the full parallel suite it can pass 30 s (slice 3.11), alone it takes about 10 s.
  test.setTimeout(60_000);
  await signIn(page, artistUrl(MELVINS));
  const firstStep = page.waitForResponse((r) => r.url().endsWith("/api/me/trail"));
  await page.reload();
  expect((await firstStep).status()).toBe(204);
  await visit(page, artistUrl(NIRVANA));

  await page.getByTestId("account-maps").click();
  await page.waitForURL("**/en/me/maps");
  await expect(page.getByText("Trails you do not keep are deleted after 90 days.", { exact: false })).toBeVisible();
  const trail = page.getByTestId("trail").first();
  await expect(trail.getByRole("link", { name: "Melvins" })).toBeVisible();
  await expect(trail.getByRole("link", { name: "Nirvana" })).toBeVisible();
  await expectNoSeriousA11yViolations(page);

  const name = `Seattle ${Date.now()}`;
  await trail.getByLabel("Map name").fill(name);
  await trail.getByRole("button", { name: "Keep as map" }).click();
  await page.waitForURL(/\/en\/map\/[0-9a-f-]{36}$/);
  const mapUrl = page.url();
  await expect(page.getByTestId("map-name")).toHaveText(name);
  await expect(page.getByTestId("map-artists").getByRole("link", { name: "Nirvana" })).toBeVisible();
  await expect(page.getByTestId("map-relations").locator("li").first()).toBeVisible();
  // Design 08: the trail kept as this map runs along the bottom; the map is current in "Your maps".
  await expect(page.getByTestId("map-trail").getByRole("link", { name: "Nirvana" }).first()).toBeVisible();
  await expect(page.getByTestId("map-sidebar").locator('[aria-current="page"]')).toHaveCount(1);
  await expectNoSeriousA11yViolations(page);

  await page.getByRole("button", { name: "Create a read-only link" }).click();
  await expect(page.getByTestId("share-map")).toHaveAttribute("data-shared", "true", { timeout: 15_000 });
  const shareUrl = await page.getByTestId("share-url").inputValue();
  expect(shareUrl).toMatch(/\/en\/shared\/[A-Za-z0-9_-]{22}$/);

  const stranger = await (await browser.newContext()).newPage();
  const shared = await stranger.goto(new URL(new URL(shareUrl).pathname, `http://localhost:${port}`).toString());
  expect(shared?.status()).toBe(200);
  await expect(stranger.getByTestId("map-name")).toHaveText(name);
  await expect(stranger.getByTestId("shared-eyebrow")).toBeVisible();
  await expect(stranger.locator('meta[name="robots"]')).toHaveAttribute("content", /noindex/);
  await expect(stranger.getByRole("button", { name: "Revoke the link" })).toHaveCount(0);
  await expect(stranger.getByTestId("account")).toHaveAttribute("data-state", "signedOut");
  await expectNoSeriousA11yViolations(stranger);

  await page.getByRole("button", { name: "Revoke the link" }).click();
  await expect(page.getByTestId("share-map")).toHaveAttribute("data-shared", "false", { timeout: 15_000 });
  expect((await stranger.reload())?.status()).toBe(404);

  await page.getByTestId("delete-map").locator("summary").click();
  await page.getByRole("button", { name: "Yes, delete the map" }).click();
  await page.waitForURL("**/en/me/maps");
  expect((await page.goto(mapUrl))?.status()).toBe(404);
});

test("add to map from an artist page, rename and remove an artist, in Dutch too (FR-091)", async ({ page }) => {
  // Seven page loads incl. a delete; under the full parallel suite it passed 30 s (4.0 integration), as the journeys in note 38.
  test.setTimeout(60_000);
  await signIn(page, artistUrl(MELVINS, "", "nl"));
  const add = page.getByTestId("add-to-map");
  await add.locator("summary").click();
  await add.getByRole("combobox", { name: "Kaart" }).selectOption({ label: "Een nieuwe kaart…" });
  const name = `Rond Melvins ${Date.now()}`;
  await add.getByLabel("Naam van de nieuwe kaart").fill(name);
  await add.getByRole("button", { name: "Toevoegen" }).click();
  await add.getByTestId("add-to-map-status").getByRole("link").click();
  await page.waitForURL(/\/nl\/map\/[0-9a-f-]{36}$/);
  await expect(page.getByTestId("map-name")).toHaveText(name);
  await expectNoSeriousA11yViolations(page);

  await page.goto(artistUrl(NIRVANA, "", "nl"));
  await add.locator("summary").click();
  await add.getByRole("combobox", { name: "Kaart" }).selectOption({ label: `${name} (1)` });
  await add.getByRole("button", { name: "Toevoegen" }).click();
  await add.getByTestId("add-to-map-status").getByRole("link").click();
  await expect(page.getByTestId("map-artists").locator(":scope > li")).toHaveCount(2);

  const renamed = `${name} hernoemd`;
  await page.getByTestId("rename-map").getByLabel("Naam").fill(renamed);
  await page.getByTestId("rename-map").getByRole("button", { name: "Opslaan" }).click();
  await expect(page.getByTestId("rename-status")).toHaveAttribute("data-status", "saved");
  await expect(page.getByTestId("map-name")).toHaveText(renamed);

  await page.getByRole("button", { name: "Verwijder Nirvana van deze kaart" }).click();
  await expect(page.getByTestId("map-artists").locator(":scope > li")).toHaveCount(1);

  await page.getByTestId("delete-map").locator("summary").click();
  await page.getByRole("button", { name: "Ja, verwijder de kaart" }).click();
  await page.waitForURL("**/nl/me/maps");
});
