// NFR-01 render benchmark of the PRODUCTION sky renderer (frontend /[locale]/bench/sky, served only with SONSTELLATION_BENCH=1).
// Same method as the renderer spike (ADR 0016): Edge, 1440×900, vsync and frame-rate limit off so frame time shows real cost;
// dGPU and iGPU (--force_low_power_gpu ≈ mid-range laptop), DPR 1 and 2, CPU throttling 1× and 4×. Pass mark: p95 ≤ 20 ms (≥ 50 fps).
// Run: start the frontend with SONSTELLATION_BENCH=1 (e.g. `npx next start -p 3101` in frontend/), then
//   node perf/render/sky-bench.mjs http://127.0.0.1:3101 > perf/render/results-<date>.json
import { chromium } from "@playwright/test";

const BASE_URL = process.argv[2] ?? "http://127.0.0.1:3101";
const BASE = ["--enable-gpu", "--ignore-gpu-blocklist", "--use-angle=d3d11", "--disable-gpu-vsync", "--disable-frame-rate-limit"];
const GPUS = [
  { gpu: "dGPU", args: BASE, dpr: 1 },
  { gpu: "iGPU", args: [...BASE, "--force_low_power_gpu"], dpr: 1 },
  { gpu: "iGPU-dpr2", args: [...BASE, "--force_low_power_gpu"], dpr: 2 },
];
const rows = [];
for (const { gpu, args, dpr } of GPUS) {
  const browser = await chromium.launch({ channel: "msedge", headless: true, args });
  for (const tier of ["full", "reduced"]) {
    for (const rate of [1, 4]) {
      const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, deviceScaleFactor: dpr });
      const page = await ctx.newPage();
      const cdp = await ctx.newCDPSession(page);
      await cdp.send("Emulation.setCPUThrottlingRate", { rate });
      await page.goto(`${BASE_URL}/en/bench/sky?nodes=2000&tier=${tier}`);
      const bench = page.getByTestId("bench");
      await bench.waitFor({ state: "attached" });
      await page.waitForFunction(() => document.querySelector("[data-testid=bench]")?.getAttribute("data-p95"), null, { timeout: 120_000 });
      const r = await bench.evaluate((e) => ({ ...e.dataset }));
      rows.push({
        gpu,
        dpr,
        tier,
        cpuThrottle: rate,
        nodes: 2000,
        edges: Number(r.edges),
        frames: Number(r.frames),
        p95Ms: Number(r.p95),
        fps: Number(r.fps),
        renderer: r.gpu,
        pixelRatioAtEnd: Number(r.skyPixelRatio),
        pass: Number(r.p95) <= 20,
      });
      await ctx.close();
    }
  }
  await browser.close();
}
console.log(JSON.stringify({ measuredAt: new Date().toISOString(), rows }, null, 2));
