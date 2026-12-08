// Phase 2 slice 2.1 journeys: FR-050 (shortest route), FR-051 (route in the sky and as a list), FR-070 (URL state), NFR-02, axe.
// Runs against the full local dump (D-11): Bo Diddley → Queens of the Stone Age is the Phase 2 demo pair.
import { expect, expectNoSeriousA11yViolations, KINGS_X, signedInHeader, test } from "./fixtures";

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
  await expect(page.getByTestId("sky")).toHaveAttribute("data-layout-hash", /^path-layout-v3:/);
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
  // Signed in, the note editors join the steps once the account is known: read the text after that, in both contexts.
  const stepsText = async (p: typeof page) => {
    await signedInHeader(p);
    await expect(p.getByTestId("route-steps")).toContainText("Add your note");
    return p.getByTestId("route-steps").innerText();
  };
  await page.goto(demo);
  const first = await stepsText(page);
  const other = await browser.newContext();
  const page2 = await other.newPage();
  await page2.goto(demo);
  expect(await stepsText(page2)).toBe(first);
  await other.close();
});

test("switching relation types off narrows the route and lives in the URL (FR-050, FR-070)", async ({ page }) => {
  await page.goto(demo);
  for (const type of ["side_project", "influenced_by"]) {
    await page.getByTestId(`via-${type}`).click();
    await expect(page.getByTestId(`via-${type}`)).toHaveAttribute("data-on", "false", { timeout: 15_000 });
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
  // D-57: a new story runs on the asker's own key. Without one (the e2e users have none, and nobody's key is borrowed) it is refused
  // calmly with the way on; a story told before, or a tester's own key, ends with grounded parts.
  await expect(panel).toHaveAttribute("data-phase", /^(done|failed)$/, { timeout: 60_000 });
  expect(calls).toHaveLength(1);
  expect(calls[0]).toContain(`from=${BO_DIDDLEY}`);
  if ((await panel.getAttribute("data-phase")) === "failed") {
    await expect(page.getByTestId("narration-error")).toHaveAttribute(
      "data-code",
      /^(sign_in_required|no_key|key_other_endpoint|key_refused|cap_reached|price_unknown|provider_unavailable|quota_exceeded)$/,
    );
    const code = await page.getByTestId("narration-error").getAttribute("data-code");
    if (code === "provider_unavailable") {
      await expect(panel.getByRole("button", { name: "Try again" })).toBeVisible();
    }
    if (code === "no_key") {
      await expect(page.getByTestId("narration-own-key")).toHaveText("Add your own AI key");
      await expect(page.getByTestId("narration-own-key")).toHaveAttribute("href", "/en/me/ai#key");
    }
    if (code === "sign_in_required") {
      await expect(page.getByTestId("narration-own-key")).toHaveAttribute("href", /^\/api\/auth\/login\?returnTo=%2Fen%2Fpath/);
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

test("other routes of equal length: the card lists them, route 2 is shown from the URL and route 1 comes back (design 04, FR-070)", async ({
  page,
}) => {
  // Over facts only the demo pair has 8 routes of 4 steps; the API returns the chosen one and the next three (path-alternatives-v1).
  await page.goto(demo);
  const card = page.getByTestId("other-routes");
  await expect(card).toBeVisible();
  await expect(card.getByRole("listitem")).toHaveCount(4);
  await expect(card).toContainText("Other routes of equal length");
  await expect(card).toContainText("4 steps each");
  await expect(page.getByTestId("route-of")).toContainText("route 1 of 4");
  await expect(page.getByTestId("other-route-1").locator('[aria-current="true"]')).toContainText("Showing");
  await expect(page.getByTestId("other-route-2")).toContainText("Show");
  await expect(page.getByTestId("other-route-2")).toContainText("… →");
  await expect(page.getByTestId("other-route-2")).toContainText("Queens of the Stone Age");

  const steps = page.getByTestId("route-steps").getByRole("listitem");
  await expect(steps).toHaveCount(4);
  // Behind the wall every visitor is signed in: the note editors join the steps once the account is known, so read the text after that.
  await signedInHeader(page);
  await expect(page.getByTestId("route-steps")).toContainText("Add your note");
  const first = await page.getByTestId("route-steps").innerText();
  const firstHash = await page.getByTestId("sky").getAttribute("data-layout-hash");
  await expect(page.getByTestId("narration")).toHaveAttribute("data-phase", "idle");

  await page.getByTestId("other-route-2").getByRole("link").click();
  await expect(page).toHaveURL(new RegExp(`via=${WITHOUT_CREDITS}&route=2$`), { timeout: 15_000 });
  await expect(page.getByTestId("route-of")).toContainText("route 2 of 4");
  await expect(page.getByTestId("other-route-2").locator('[aria-current="true"]')).toBeVisible();
  await expect(steps).toHaveCount(4);
  await expect(steps.first()).toContainText("Bo Diddley");
  await expect(steps.last()).toContainText("Queens of the Stone Age");
  expect(await page.getByTestId("route-steps").innerText()).not.toBe(first);
  await expect(page.getByTestId("sky")).not.toHaveAttribute("data-layout-hash", firstHash!);
  // The story is told for route 1 only: no narration starts here, a link leads back.
  await expect(page.getByTestId("narration")).toHaveCount(0);
  await expect(page.getByTestId("narration-other-route")).toBeVisible();
  await expectNoSeriousA11yViolations(page);

  await page.getByTestId("narration-route-one").click();
  await expect(page).toHaveURL((url) => !url.search.includes("route="), { timeout: 15_000 });
  await expect(page.getByTestId("route-of")).toContainText("route 1 of 4");
  expect(await page.getByTestId("route-steps").innerText()).toBe(first);
  await expect(page.getByTestId("narration")).toHaveAttribute("data-phase", "idle");
});

test("a route number that was not returned shows route 1, and changing the selection starts again at route 1 (FR-070)", async ({
  page,
}) => {
  await page.goto(`${demo}&route=9`);
  await expect(page.getByTestId("route-of")).toContainText("route 1 of 4");
  await page.goto(`${demo}&route=3`);
  await expect(page.getByTestId("route-of")).toContainText("route 3 of 4");
  await expect(page.getByTestId("swap")).toHaveAttribute("href", /^(?!.*route=)/);
  await expect(page.getByTestId("via-influenced_by")).toHaveAttribute("href", /^(?!.*route=)/);
});
