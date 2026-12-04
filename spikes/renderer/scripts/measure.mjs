// Measures renderer A (gpu + cpu modes) and B in Edge at 1440×900: p50/p95 frame time over 10 s after warm-up, unthrottled and with
// CDP CPU throttling 4×; layout hash twice; hover hit-testing; keyboard focus. Writes results.json and screenshots.
import { spawn } from "node:child_process";
import { writeFileSync, mkdirSync } from "node:fs";
import { chromium } from "playwright";

const OUT = process.argv[2] ?? "results";
mkdirSync(OUT, { recursive: true });
const server = spawn("npx", ["vite", "preview", "--port", "4173", "--strictPort"], { shell: true, stdio: "ignore" });
await new Promise((r) => setTimeout(r, 2500));

const pages = [
  { id: "A-sigma-gpu", url: "http://localhost:4173/a-sigma.html?mode=gpu&sync=1" },
  { id: "A-sigma-cpu", url: "http://localhost:4173/a-sigma.html?mode=cpu&sync=1" },
  { id: "B-three", url: "http://localhost:4173/b-three.html?sync=1" },
];
const pct = (a, p) => { const s = [...a].sort((x, y) => x - y); return s[Math.min(s.length - 1, Math.floor((p / 100) * s.length))]; };
// Uncapped (no vsync, no frame-rate limit) so frame time shows the real cost and headroom; iGPU ≈ mid-range laptop GPU.
const BASE = ["--enable-gpu", "--ignore-gpu-blocklist", "--use-angle=d3d11", "--disable-gpu-vsync", "--disable-frame-rate-limit"];
const GPUS = [
  { gpu: "dGPU", args: BASE, dpr: 1 },
  { gpu: "iGPU", args: [...BASE, "--force_low_power_gpu"], dpr: 1 },
  { gpu: "iGPU-dpr2", args: [...BASE, "--force_low_power_gpu"], dpr: 2 },
];
const results = [];
for (const { gpu, args, dpr } of GPUS) {
const browser = await chromium.launch({ channel: "msedge", headless: true, args });
try {
  for (const pg of pages) {
    const row = { id: pg.id, gpu };
    const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, deviceScaleFactor: dpr });
    const page = await ctx.newPage();
    const errors = [];
    page.on("pageerror", (e) => errors.push(String(e)));
    page.on("console", (m) => { if (m.type() === "error") errors.push(m.text()); });
    const hashes = [];
    for (let load = 0; load < 2; load++) {
      await page.goto(pg.url);
      await page.waitForFunction(() => window.spike?.ready === true, null, { timeout: 120000 });
      hashes.push(await page.evaluate(() => window.spike.layoutHash));
    }
    row.layoutHashes = hashes; row.layoutDeterministic = hashes[0] === hashes[1];
    row.layoutMs = Math.round(await page.evaluate(() => window.spike.layoutMs));
    row.glRenderer = await page.evaluate(() => window.spike.glRenderer);
    const cdp = await ctx.newCDPSession(page);
    for (const rate of [1, 4]) {
      await cdp.send("Emulation.setCPUThrottlingRate", { rate });
      await page.mouse.move(720 + rate * 10, 450);
      await page.waitForTimeout(2000);
      await page.evaluate(() => window.spike.resetFrames());
      await page.waitForTimeout(10000);
      const { ft, wt } = await page.evaluate(() => ({ ft: window.spike.frameTimes.slice(1), wt: window.spike.workTimes.slice(1) }));
      row[`x${rate}`] = { frames: ft.length, fps: +(ft.length / (ft.reduce((a, b) => a + b, 0) / 1000)).toFixed(1), p50: +pct(ft, 50).toFixed(2), p95: +pct(ft, 95).toFixed(2), jsP50: +pct(wt, 50).toFixed(2), jsP95: +pct(wt, 95).toFixed(2) };
    }
    await cdp.send("Emulation.setCPUThrottlingRate", { rate: 1 });
    // Hover: move the mouse onto a prominent node (fixture-independent: ask the page where node 0 of the top list is).
    const target = await page.evaluate(() => {
      const p = window.spike; let best = -1, bestPr = -1;
      for (let i = 0; i < 2000; i++) { const [x, y] = p.screenOf(i); if (x > 200 && x < 1240 && y > 150 && y < 750) { /* prefer central */ const pr = 1 - Math.hypot(x - 720, y - 450) / 900; if (pr > bestPr) { bestPr = pr; best = i; } } }
      return best;
    });
    let hoverOk = false;
    for (let attempt = 0; attempt < 5 && !hoverOk; attempt++) {
      const [x, y] = await page.evaluate((i) => window.spike.screenOf(i), target);
      await page.mouse.move(x, y, { steps: 2 });
      await page.waitForTimeout(150);
      const [x2, y2] = await page.evaluate((i) => window.spike.screenOf(i), target);
      await page.mouse.move(x2, y2);
      await page.waitForTimeout(120);
      const hovered = await page.evaluate(() => window.spike.lastHover);
      hoverOk = hovered >= 0;
      row.hover = { target, hovered };
    }
    row.hoverWorks = hoverOk;
    await page.focus("#stage");
    await page.keyboard.press("ArrowRight");
    row.keyboardFocus = await page.evaluate(() => ({ focused: window.spike.focused, active: document.activeElement?.id, live: document.getElementById("live").textContent }));
    await page.mouse.move(1000, 260);
    await page.waitForTimeout(800);
    await page.screenshot({ path: `${OUT}/${pg.id}-${gpu}.png` });
    row.errors = errors;
    results.push(row);
    console.log(JSON.stringify(row));
    await ctx.close();
  }
} finally {
  await browser.close();
}
}
{
  server.kill();
  if (process.platform === "win32") spawn("taskkill", ["/pid", String(server.pid), "/t", "/f"], { shell: true });
}
writeFileSync(`${OUT}/results.json`, JSON.stringify(results, null, 2));
