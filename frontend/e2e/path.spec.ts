// Phase 2 slice 2.1 journeys: FR-050 (shortest route), FR-051 (route in the sky and as a list), FR-070 (URL state), NFR-02, axe.
// Runs against the full local dump (D-11): Bo Diddley → Queens of the Stone Age is the Phase 2 demo pair.
import { expect, test } from "@playwright/test";
import { expectNoSeriousA11yViolations, KINGS_X } from "./fixtures";

const BO_DIDDLEY = "bf659d74-0b61-488c-8a7d-594f43bed9e0";
const QOTSA = "7dc8f5bd-9d0b-4087-9f73-dc164950bbd8";
// The demo story runs over MusicBrainz and Wikidata facts; Discogs credits (slice 2.8) give a shorter route, tested on its own below.
const WITHOUT_CREDITS = "member_of,side_project,solo_project,collaboration,featured_on,influenced_by,similar_to";
const demo = `/en/path?from=${BO_DIDDLEY}&to=${QOTSA}&via=${WITHOUT_CREDITS}`;
const demoAllTypes = `/en/path?from=${BO_DIDDLEY}&to=${QOTSA}`;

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
  await expect(page.getByTestId("sky")).toHaveAttribute("data-layout-hash", /^path-layout-v2:/);
});

test("with Discogs credits on, the route is shorter and one step names Discogs as its source (D-27, FR-051)", async ({ page }) => {
  await page.goto(demoAllTypes);
  const steps = page.getByTestId("route-steps").getByRole("listitem");
  await expect(steps.first()).toBeVisible();
  expect(await steps.count()).toBeLessThan(4);
  await expect(steps.filter({ hasText: "Discogs" }).first()).toBeVisible();
  await expect(page.getByTestId("via-credit")).toHaveAttribute("data-on", "true");
});

test("writer credits stay out of the route until switched on, and the choice lives in the URL (D-33, FR-070)", async ({ page }) => {
  await page.goto(demoAllTypes);
  const chip = page.getByTestId("via-writer-credits");
  await expect(chip).toHaveAttribute("data-on", "false");
  const steps = page.getByTestId("route-steps").getByRole("listitem");
  await expect(steps.first()).toBeVisible();
  await expect(page.locator('[data-testid="route-steps"] li[data-role="writer"]')).toHaveCount(0);

  await chip.click();
  await expect(page).toHaveURL(/[?&]writers=true/);
  await expect(page.getByTestId("via-writer-credits")).toHaveAttribute("data-on", "true");
  await expect(page.locator('[data-testid="route-steps"] li[data-role="writer"]').first()).toBeVisible();

  // Without the credit type the writer chip has nothing to switch.
  await page.getByTestId("via-credit").click();
  await expect(page.getByTestId("via-writer-credits")).toHaveCount(0);
  await expectNoSeriousA11yViolations(page);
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

test("the route is narrated only on request, every part tied to a step (FR-052, AI-07, NFR-08)", async ({ page }) => {
  const calls: string[] = [];
  page.on("request", (r) => {
    if (r.url().includes("/api/narration/")) calls.push(r.url());
  });
  await page.goto(demo);
  const panel = page.getByTestId("narration");
  await expect(panel).toHaveAttribute("data-phase", "idle");
  expect(calls).toHaveLength(0);
  await expectNoSeriousA11yViolations(page);

  await page.getByTestId("narrate").click();
  // Without a key (CI) the story fails calmly with a retry; with a key (locally, after the admin screen) it ends with grounded parts.
  await expect(panel).toHaveAttribute("data-phase", /^(done|failed)$/, { timeout: 60_000 });
  expect(calls).toHaveLength(1);
  expect(calls[0]).toContain(`from=${BO_DIDDLEY}`);
  if ((await panel.getAttribute("data-phase")) === "failed") {
    await expect(page.getByTestId("narration-error")).toHaveAttribute(
      "data-code",
      /^(provider_unavailable|global_cap_reached|quota_exceeded)$/,
    );
    if ((await page.getByTestId("narration-error").getAttribute("data-code")) === "provider_unavailable") {
      await expect(panel.getByRole("button", { name: "Try again" })).toBeVisible();
    }
  } else {
    const parts = page.getByTestId("narration-segments").getByRole("listitem");
    expect(await parts.count()).toBeGreaterThan(0);
    for (const part of await parts.all()) {
      await expect(part.getByRole("link", { name: /step \d/ }).first()).toHaveAttribute("href", /^#step-[1-4]$/);
    }
  }

  await expectNoSeriousA11yViolations(page);
});

test("a new route selection starts a new, idle narration (FR-052)", async ({ page }) => {
  await page.goto(demo);
  await page.getByTestId("via-influenced_by").click();
  await expect(page).toHaveURL(/via=/);
  await expect(page.getByTestId("narration").or(page.getByTestId("route-outcome"))).toBeVisible();
  if ((await page.getByTestId("narration").count()) > 0) {
    await expect(page.getByTestId("narration")).toHaveAttribute("data-phase", "idle");
  }
});
