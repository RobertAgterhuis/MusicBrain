// Slice 2.7 journeys: FR-060 (Surprise me: a seeded jump two to four steps away), FR-070 (the seed in the URL), WCAG 2.1 AA.
import { expect, test } from "@playwright/test";
import { artistUrl, expectNoSeriousA11yViolations } from "./fixtures";

const DEEP_PURPLE = "79491354-3d83-40e3-9d8e-7592d58d790a";
const ISOLATED = "b997d01a-dd9c-4b28-a99c-01732b08257d"; // no relations at all in the full dump
const ARTIST = /\/en\/artist\/([0-9a-f-]{36})\?/;

test("Surprise me jumps elsewhere, keeps the start on the trail and the seed in the URL (FR-060)", async ({ page }) => {
  await page.goto(artistUrl(DEEP_PURPLE));
  await page.getByTestId("surprise-me").click();
  await page.waitForURL(ARTIST);

  const url = new URL(page.url());
  expect(url.pathname).not.toContain(DEEP_PURPLE);
  expect(url.searchParams.get("trail")).toBe(DEEP_PURPLE);
  expect(url.searchParams.get("surprise")).toMatch(/^\d+$/);
  await expect(page.getByTestId("surprise-landed")).toContainText("Deep Purple");
  await expectNoSeriousA11yViolations(page);

  // The shareable link repeats the same jump.
  const landed = url.pathname;
  await page.getByTestId("surprise-again").click();
  await page.waitForURL(ARTIST);
  expect(new URL(page.url()).pathname).toBe(landed);
});

test("the same seeded link lands on the same artist every time (FR-060, NFR-02)", async ({ page }) => {
  const seeded = `/en/surprise?from=${DEEP_PURPLE}&seed=1979`;
  await page.goto(seeded);
  const first = page.url();
  await page.goto(seeded);
  expect(page.url()).toBe(first);
  expect(new URL(first).searchParams.get("surprise")).toBe("1979");

  await page.goto(`/en/surprise?from=${DEEP_PURPLE}&seed=1980`);
  // Another seed may land elsewhere; it is still a jump from Deep Purple.
  expect(new URL(page.url()).searchParams.get("trail")).toBe(DEEP_PURPLE);
});

test("an artist without neighbours says so instead of jumping, in Dutch too (FR-060)", async ({ page }) => {
  await page.goto(`/nl/surprise?from=${ISOLATED}&seed=7`);
  await expect(page.getByTestId("surprise-outcome")).toHaveAttribute("data-outcome", "isolated");
  await expect(page.getByRole("heading", { level: 1 })).toHaveText("Geen verrassing vanaf hier");
  await expectNoSeriousA11yViolations(page);
});

test("the button speaks Dutch on a Dutch page", async ({ page }) => {
  await page.goto(artistUrl(DEEP_PURPLE, "", "nl"));
  await expect(page.getByTestId("surprise-me")).toHaveText("Verras me");
});
