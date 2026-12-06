// Slice 1.7: inline listening (FR-041, D-05) behind a click-to-load facade (NFR-06).
import { expect, test } from "@playwright/test";
import { artistUrl, KINGS_X, openPanelTab } from "./fixtures";

const THIRD_PARTY = /youtube|ytimg|googlevideo|spotify|scdn\.co|deezer|dzcdn/;

test("no third-party request before the visitor loads a player; then the chosen official embed loads", async ({ page }) => {
  const thirdParty: string[] = [];
  // Never reach the real services from tests: record and answer locally.
  await page.route(THIRD_PARTY, (route) => {
    thirdParty.push(route.request().url());
    return route.fulfill({ status: 200, contentType: "text/html", body: "<!doctype html><title>stub</title>" });
  });

  await page.goto(artistUrl(KINGS_X));
  await openPanelTab(page, "listen");
  const panel = page.getByRole("region", { name: "Listen" });
  await expect(panel.getByRole("button", { name: "YouTube", pressed: true })).toBeVisible();
  await expect(panel.locator("iframe")).toHaveCount(0);

  await panel.getByRole("button", { name: "Spotify" }).click();
  await panel.getByRole("button", { name: "Load Spotify player" }).click();
  const frame = panel.locator("iframe");
  await expect(frame).toHaveAttribute("src", /^https:\/\/open\.spotify\.com\/embed\/artist\/[A-Za-z0-9]{22}$/);
  await expect(frame).toHaveAttribute("title", "Spotify player: King’s X");
  await expect.poll(() => thirdParty.length).toBeGreaterThan(0);
  expect(thirdParty.every((u) => u.startsWith("https://open.spotify.com/"))).toBe(true);
});
