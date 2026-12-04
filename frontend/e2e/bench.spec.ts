// NFR-01: graph renders ≥ 50 fps (p95 frame time ≤ 20 ms) with 2,000 nodes. Run with BENCH=1 (the app must run with SONSTELLATION_BENCH=1;
// playwright.config.ts passes it when BENCH=1). Measures the production renderer on this machine's GPU, which the result names.
import { expect, test } from "@playwright/test";

test.skip(!process.env.BENCH, "set BENCH=1 to run the render benchmark");

for (const tier of ["full", "reduced"] as const) {
  test(`2,000 nodes, tier ${tier}: p95 frame time ≤ 20 ms`, async ({ page }) => {
    test.setTimeout(60_000);
    await page.setViewportSize({ width: 1440, height: 900 });
    await page.goto(`/en/bench/sky?nodes=2000&tier=${tier}`);
    const bench = page.getByTestId("bench");
    await expect(bench).toHaveAttribute("data-p95", /\d/, { timeout: 30_000 });
    const r = await bench.evaluate((e) => ({ ...(e as HTMLElement).dataset }));
    test.info().annotations.push({ type: "result", description: JSON.stringify(r) });
    expect(Number(r.p95)).toBeLessThanOrEqual(20);
  });
}
