// NFR-01: artist page LCP < 2.5 s. Cold page loads (fresh context, no cache) in Edge with CDP throttling that approximates Lighthouse's
// mobile profile (150 ms RTT, 1.6 Mbps down, 750 kbps up, 4× CPU) and an unthrottled desktop run. 5 runs per page; median and worst.
// Run: start the frontend (`npx next start -p 3104` in frontend/, API reachable), then node perf/web/lcp.mjs http://127.0.0.1:3104
import { chromium } from "@playwright/test";

const BASE = process.argv[2] ?? "http://127.0.0.1:3104";
const PAGES = { landing: "/en", artist: "/en/artist/c8f5272e-8a94-4807-9099-70181e92fc46" };
const PROFILES = {
  desktop: null,
  "mobile-slow4g-cpu4x": { latency: 150, downloadThroughput: (1.6 * 1024 * 1024) / 8, uploadThroughput: (750 * 1024) / 8, cpu: 4 },
};
const browser = await chromium.launch({ channel: "msedge", headless: true });
const out = [];
for (const [profile, net] of Object.entries(PROFILES)) {
  for (const [name, path] of Object.entries(PAGES)) {
    const runs = [];
    for (let i = 0; i < 5; i++) {
      const ctx = await browser.newContext(
        net ? { viewport: { width: 390, height: 844 }, deviceScaleFactor: 2, isMobile: true } : { viewport: { width: 1440, height: 900 } },
      );
      const page = await ctx.newPage();
      const cdp = await ctx.newCDPSession(page);
      if (net) {
        await cdp.send("Network.enable");
        await cdp.send("Network.emulateNetworkConditions", {
          offline: false,
          latency: net.latency,
          downloadThroughput: net.downloadThroughput,
          uploadThroughput: net.uploadThroughput,
        });
        await cdp.send("Emulation.setCPUThrottlingRate", { rate: net.cpu });
      }
      await page.addInitScript(() => {
        window.__lcp = 0;
        new PerformanceObserver((l) => {
          for (const e of l.getEntries()) window.__lcp = e.startTime;
        }).observe({ type: "largest-contentful-paint", buffered: true });
      });
      await page.goto(BASE + path, { waitUntil: "load" });
      await page.waitForTimeout(1500);
      await page.mouse.click(5, 5); // LCP stops at the first input; the value is final after this
      runs.push(await page.evaluate(() => window.__lcp));
      await ctx.close();
    }
    runs.sort((a, b) => a - b);
    out.push({ profile, page: name, medianMs: Math.round(runs[2]), worstMs: Math.round(runs[4]), pass: runs[4] < 2500 });
  }
}
await browser.close();
console.log(JSON.stringify({ measuredAt: new Date().toISOString(), rows: out }, null, 2));
