// Phase 2 gate demo (brief §8, plan slice 2.9): the Bo Diddley → Queens of the Stone Age route with narrated, evidence-linked hops, then a
// band scrubbed through three decades, and the shared URL gives the same view elsewhere. Runs on the full local dump (D-11).
// The narration is the recorded Sonnet 5.5 answer of eval scenario `bo-diddley-to-qotsa` (D-28: tests gate on recorded outputs, no API key),
// streamed through the browser's request to the BFF exactly as the API would. FR-030, FR-050, FR-051, FR-052, FR-070, AI-07, NFR-02.
import { readFileSync } from "node:fs";
import path from "node:path";
import { expect, test } from "@playwright/test";
import { artistUrl, expectNoSeriousA11yViolations, layoutHash } from "./fixtures";

const BO_DIDDLEY = "bf659d74-0b61-488c-8a7d-594f43bed9e0";
const QOTSA = "7dc8f5bd-9d0b-4087-9f73-dc164950bbd8";
const DEEP_PURPLE = "79491354-3d83-40e3-9d8e-7592d58d790a";
// The eval scenario was captured before Discogs credits (slice 2.8); without credits the route is the same four relations.
const WITHOUT_CREDITS = "member_of,side_project,solo_project,collaboration,featured_on,influenced_by,similar_to";
const evals = path.resolve(__dirname, "../../evals/narration");

interface Segment {
  hopIndex: number | null;
  text: string;
  evidenceRelationIds: string[];
}

function recorded(): { segments: Segment[]; route: string[]; relationIds: string[]; sse: string } {
  const recording = JSON.parse(
    readFileSync(path.join(evals, "recordings/narration-v2/claude-sonnet-5-5/bo-diddley-to-qotsa.json"), "utf8"),
  );
  const scenario = JSON.parse(readFileSync(path.join(evals, "scenarios/bo-diddley-to-qotsa.json"), "utf8"));
  const segments = (JSON.parse(recording.output) as { segments: Segment[] }).segments;
  const events = [
    {
      type: "start",
      narrationId: "recorded-bo-diddley-to-qotsa",
      model: recording.model,
      promptVersion: recording.promptVersion,
      dataVersion: "recorded",
      cached: false,
    },
    ...segments.map((segment, index) => ({ type: "segment", index, segment })),
    { type: "end", segmentsEmitted: segments.length, segmentsDropped: 0, evidenceCoverage: 1 },
  ];
  return {
    segments,
    route: scenario.bundle.route,
    relationIds: scenario.bundle.hops.map((h: { relationId: string }) => h.relationId),
    sse: events.map((e) => `event: ${e.type}\ndata: ${JSON.stringify(e)}\n\n`).join(""),
  };
}

test("Phase 2 demo: a narrated route from Bo Diddley to QOTSA, then Deep Purple through three decades, shared", async ({
  page,
  browser,
}) => {
  test.setTimeout(120_000);
  const story = recorded();
  const narrationCalls: string[] = [];
  await page.route("**/api/narration/path?**", async (route) => {
    narrationCalls.push(route.request().url());
    await route.fulfill({ status: 200, headers: { "content-type": "text/event-stream", "cache-control": "no-store" }, body: story.sse });
  });

  // 1. The route, step by step with sources (FR-050, FR-051).
  const routeUrl = `/en/path?from=${BO_DIDDLEY}&to=${QOTSA}&via=${WITHOUT_CREDITS}`;
  await page.goto(routeUrl);
  const steps = page.getByTestId("route-steps").getByRole("listitem");
  await expect(steps).toHaveCount(story.relationIds.length);
  for (const [i, name] of story.route.entries()) {
    await expect(steps.nth(Math.min(i, story.relationIds.length - 1))).toContainText(name);
  }
  const routeHash = await page.getByTestId("sky").getAttribute("data-layout-hash");

  // 2. Narration only on request; every part tied to a step (FR-052, AI-07).
  const panel = page.getByTestId("narration");
  await expect(panel).toHaveAttribute("data-phase", "idle");
  expect(narrationCalls).toHaveLength(0);
  await page.getByTestId("narrate").click();
  await expect(panel).toHaveAttribute("data-phase", "done");
  expect(narrationCalls).toHaveLength(1);
  const parts = page.getByTestId("narration-segments").getByRole("listitem");
  await expect(parts).toHaveCount(story.segments.length);
  await expect(parts.first()).toContainText(story.segments[0]!.text);
  for (const [i, segment] of story.segments.entries()) {
    if (segment.hopIndex === null) continue;
    await expect(
      parts
        .nth(i)
        .getByRole("link", { name: /step \d/ })
        .first(),
    ).toHaveAttribute("href", `#step-${segment.hopIndex + 1}`);
  }
  await expectNoSeriousA11yViolations(page);

  // 3. A band through three decades (FR-030, FR-031, FR-070).
  await page.goto(artistUrl(DEEP_PURPLE, "?at=1968"));
  const members = page.locator(`tbody[data-group="member_of_in"]`);
  const slider = page.getByRole("slider", { name: "Year" });
  await expect(members.getByRole("link", { name: "Rod Evans", exact: true }).first()).toBeVisible();
  // The slider only writes the URL once the page is hydrated; the account menu leaving "loading" is the first client-side sign of that.
  await expect(page.getByTestId("account")).not.toHaveAttribute("data-state", "loading");
  await slider.fill("1984");
  // The App Router writes the URL when the new server render commits; under a full parallel suite on the full dump that can exceed 5 s.
  await expect(page).toHaveURL(/[?&]at=1984/, { timeout: 15_000 });
  await expect(members.getByRole("link", { name: "Ian Gillan", exact: true }).first()).toBeVisible();
  await expect(members.getByRole("link", { name: "Rod Evans", exact: true })).toHaveCount(0);
  await slider.fill("2002");
  await expect(page).toHaveURL(/[?&]at=2002/, { timeout: 15_000 });
  await expect(members.getByRole("link", { name: "Steve Morse", exact: true }).first()).toBeVisible();
  await expect(members.getByRole("link", { name: "Ritchie Blackmore", exact: true })).toHaveCount(0);
  const bandUrl = page.url();
  // After a client-side year change the sky may still show the previous layout for a moment; load the URL itself for the reference hash.
  await page.goto(bandUrl);
  const bandHash = await layoutHash(page);
  const bandMembers = (await members.getByRole("link").allTextContents()).map((s) => s.trim());

  // 4. Both URLs give the same view in a fresh context (NFR-02).
  const fresh = await browser.newContext();
  const other = await fresh.newPage();
  await other.goto(routeUrl);
  await expect(other.getByTestId("route-steps").getByRole("listitem")).toHaveCount(story.relationIds.length);
  expect(await other.getByTestId("sky").getAttribute("data-layout-hash")).toBe(routeHash);
  await other.goto(bandUrl);
  expect(await layoutHash(other)).toBe(bandHash);
  expect((await other.locator(`tbody[data-group="member_of_in"]`).getByRole("link").allTextContents()).map((s) => s.trim())).toEqual(
    bandMembers,
  );
  await fresh.close();
});
