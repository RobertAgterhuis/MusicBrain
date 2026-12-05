// Phase 2 slice 2.1 journeys: FR-050 (shortest route), FR-051 (route in the sky and as a list), FR-070 (URL state), NFR-02, axe.
// Runs against the full local dump (D-11): Bo Diddley → Queens of the Stone Age is the Phase 2 demo pair.
import { expect, test } from "@playwright/test";
import { expectNoSeriousA11yViolations, KINGS_X } from "./fixtures";

const BO_DIDDLEY = "bf659d74-0b61-488c-8a7d-594f43bed9e0";
const QOTSA = "7dc8f5bd-9d0b-4087-9f73-dc164950bbd8";
const demo = `/en/path?from=${BO_DIDDLEY}&to=${QOTSA}`;

test("the demo route runs from Bo Diddley to Queens of the Stone Age, step by step with sources (FR-050, FR-051)", async ({ page }) => {
  await page.goto(demo);
  await expect(page.getByRole("heading", { level: 1 })).toContainText("Bo Diddley");
  await expect(page.getByRole("heading", { level: 1 })).toContainText("Queens of the Stone Age");
  const steps = page.getByTestId("route-steps").getByRole("listitem");
  await expect(steps).toHaveCount(4);
  await expect(steps.first()).toContainText("Bo Diddley");
  await expect(steps.last()).toContainText("Queens of the Stone Age");
  await expect(steps.first()).toContainText("MusicBrainz");
  await expect(page.getByTestId("route-summary")).toContainText("4 steps · 5 artists");
  await expect(page.getByTestId("sky")).toHaveAttribute("data-layout-hash", /^path-layout-v1:/);
});

test("the same URL gives the same route in another browser context (FR-070, NFR-02)", async ({ page, browser }) => {
  await page.goto(demo);
  const first = await page.getByTestId("route-steps").innerText();
  const other = await browser.newContext();
  const page2 = await other.newPage();
  await page2.goto(demo);
  expect(await page2.getByTestId("route-steps").innerText()).toBe(first);
  await other.close();
});

test("switching relation types off narrows the route and lives in the URL (FR-050, FR-070)", async ({ page }) => {
  await page.goto(demo);
  for (const type of ["side_project", "influenced_by"]) {
    await page.getByTestId(`via-${type}`).click();
    await expect(page.getByTestId(`via-${type}`)).toHaveAttribute("data-on", "false");
  }
  await expect(page).toHaveURL(/via=/);
  await expect(page.getByTestId("route-outcome")).toContainText("No route of at most 6 steps");
});

test("swap turns the route around", async ({ page }) => {
  await page.goto(demo);
  await page.getByTestId("swap").click();
  await expect(page).toHaveURL(new RegExp(`from=${QOTSA}&to=${BO_DIDDLEY}`));
  await expect(page.getByTestId("route-steps").getByRole("listitem").first()).toContainText("Queens of the Stone Age");
});

test("the pickers search like the site search and put the choice in the URL", async ({ page }) => {
  await page.goto(`/en/path?from=${BO_DIDDLEY}`);
  const to = page.getByRole("combobox", { name: "Destination artist" });
  await to.fill("King's X");
  const option = page.getByRole("option").filter({ hasText: "King’s X" }).first();
  await expect(option).toBeVisible({ timeout: 15_000 });
  await option.click();
  await expect(page).toHaveURL(new RegExp(`from=${BO_DIDDLEY}&to=${KINGS_X}`));
  await expect(page.getByRole("combobox", { name: "Start artist" })).toHaveValue("Bo Diddley");
});

test("an artist page links to a route from that artist", async ({ page }) => {
  await page.goto(`/en/artist/${KINGS_X}`);
  await page.getByTestId("path-from-here").click();
  await expect(page).toHaveURL((url) => url.pathname === "/en/path" && url.search === `?from=${KINGS_X}`);
  await expect(page.getByRole("heading", { level: 1 })).toContainText("Find the route between two artists");
});

test("the path page has no serious accessibility violations, in English and Dutch (axe)", async ({ page }) => {
  for (const url of [demo, demo.replace("/en/", "/nl/"), "/en/path", `${demo}&via=credit`]) {
    await page.goto(url);
    await expectNoSeriousA11yViolations(page);
  }
});
