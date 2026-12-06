// Slice 3.9 journey: FR-095 / D-43 — a map as a listening list per service, in map order, links only (RK-18), en/nl and axe. Needs the
// local Keycloak (skipped without it, D-34).
import { expect, test, type Page } from "@playwright/test";
import { artistUrl, expectNoSeriousA11yViolations } from "./fixtures";

const USER = { username: process.env.E2E_USER_USERNAME ?? "e2e-user@example.invalid", password: process.env.E2E_USER_PASSWORD };
const port = Number(process.env.E2E_PORT ?? 3100);
const DEEP_PURPLE = "79491354-3d83-40e3-9d8e-7592d58d790a";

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

test("a map's listening list links each service's artist page in a new tab, never one player (FR-095, RK-18)", async ({ page }) => {
  test.setTimeout(60_000);
  await signIn(page, artistUrl(DEEP_PURPLE));
  const add = page.getByTestId("add-to-map");
  await add.locator("summary").click();
  await add.getByRole("combobox", { name: "Map" }).selectOption({ label: "A new map…" });
  await add.getByLabel("Name of the new map").fill(`Listen ${Date.now()}`);
  await add.getByRole("button", { name: "Add" }).click();
  await add.getByTestId("add-to-map-status").getByRole("link").click();
  await page.waitForURL(/\/en\/map\/[0-9a-f-]{36}$/);

  const playlist = page.getByTestId("map-playlist");
  await expect(playlist).toBeVisible();
  const providers = playlist.locator("[data-testid^='playlist-']:not([data-testid$='-missing'])");
  await expect(providers).toHaveCount(3);
  expect(await providers.evaluateAll((els) => els.map((e) => e.getAttribute("data-testid")))).toEqual([
    "playlist-youtube",
    "playlist-spotify",
    "playlist-deezer",
  ]);
  const spotify = playlist.getByTestId("playlist-spotify").getByRole("link");
  await expect(spotify).toHaveCount(1);
  await expect(spotify).toHaveAttribute("href", /^https:\/\/open\.spotify\.com\/artist\/[A-Za-z0-9]{22}$/);
  await expect(spotify).toHaveAttribute("target", "_blank");
  await expect(spotify).toHaveAttribute("rel", "noopener noreferrer");
  await expect(spotify).toHaveText("Deep Purple on Spotify (opens in a new tab)");
  await expect(playlist.locator("iframe, audio, video")).toHaveCount(0);
  await expectNoSeriousA11yViolations(page);

  await page.goto(page.url().replace("/en/map/", "/nl/map/"));
  await expect(page.getByRole("heading", { name: "Meeluisteren" })).toBeVisible();
  await expect(page.getByTestId("playlist-spotify").getByRole("link")).toHaveText("Deep Purple op Spotify (opent in een nieuw tabblad)");
  await expectNoSeriousA11yViolations(page);
});
