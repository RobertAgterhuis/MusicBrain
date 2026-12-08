// D-21 (revised 2026-12-05) / FR-052: live measurement of the narration's first segment, median < 3 s and p95 < 6 s. Calls the real model, so it costs money: it runs only with
// NARRATION_BENCH=1, signed in as a user who entered their own key under "AI and your key" (D-57: the tester's own key and cost; the
// installation has none). Each route is narrated once cold (a cache miss, paid) and once again
// (a cache hit, free); the times are read from the panel's data-first-segment-ms (fetch start → first grounded part on screen).
import { expect, test } from "@playwright/test";

test.skip(!process.env.NARRATION_BENCH, "live model call; set NARRATION_BENCH=1 as a signed-in user with their own AI key");
test.describe.configure({ mode: "serial" });

const ARTISTS = [
  "Bo Diddley",
  "Queens of the Stone Age",
  "Yes",
  "Deep Purple",
  "Fleetwood Mac",
  "Black Sabbath",
  "Genesis",
  "Rainbow",
  "Peter Gabriel",
  "Dio",
];

function median(values: number[]): number {
  const sorted = [...values].sort((a, b) => a - b);
  return sorted[Math.floor((sorted.length - 1) / 2)]!;
}

function p95(values: number[]): number {
  const sorted = [...values].sort((a, b) => a - b);
  return sorted[Math.min(sorted.length - 1, Math.ceil(sorted.length * 0.95) - 1)]!;
}

test("first narration segment: median < 3 s, p95 < 6 s cold; cached replay (D-21)", async ({ page, request }) => {
  test.setTimeout(15 * 60_000);
  const ids: string[] = [];
  for (const name of ARTISTS) {
    const res = await request.get(`/api/search?q=${encodeURIComponent(name)}&limit=1`);
    const hit = (await res.json()).hits?.[0];
    if (hit) ids.push(hit.mbid.toLowerCase());
  }

  const pairs = ids.slice(0, -1).map((from, i) => [from, ids[i + 1]!] as const);
  const cold: number[] = [];
  const cached: number[] = [];
  const outcomes: string[] = [];
  for (const pass of ["cold", "cached"] as const) {
    for (const [from, to] of pairs) {
      await page.goto(`/en/path?from=${from}&to=${to}`);
      if ((await page.getByTestId("narrate").count()) === 0) {
        if (pass === "cold") outcomes.push(`${from}→${to}: no route`);
        continue;
      }

      await page.getByTestId("narrate").click();
      const panel = page.getByTestId("narration");
      await expect(panel).toHaveAttribute("data-phase", /^(done|failed)$/, { timeout: 120_000 });
      const phase = await panel.getAttribute("data-phase");
      const ms = Number(await panel.getAttribute("data-first-segment-ms"));
      const code = phase === "failed" ? await page.getByTestId("narration-error").getAttribute("data-code") : null;
      if (pass === "cold") outcomes.push(`${from}→${to}: ${phase}${code ? ` (${code})` : ""} ${ms || "-"} ms`);
      if (phase === "done" && ms > 0) (pass === "cold" ? cold : cached).push(ms);
    }
  }

  console.log(outcomes.join("\n"));
  console.log(
    `cold: n=${cold.length} p95=${cold.length ? p95(cold) : "-"} ms; cached: n=${cached.length} p95=${cached.length ? p95(cached) : "-"} ms`,
  );
  expect(cold.length).toBeGreaterThan(0);
  expect(median(cold)).toBeLessThan(3_000);
  expect(p95(cold)).toBeLessThan(6_000);
});
