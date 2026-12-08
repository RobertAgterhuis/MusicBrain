// Photographs the built site for a review by eye: `node tools/screenshots.mjs <folder>` (build first). It starts its own server on a
// loopback port, takes the pictures at 1440 × 900 and 390 × 844, and stops the server again.
import { spawn } from "node:child_process";
import { mkdirSync } from "node:fs";
import { dirname, join, resolve } from "node:path";
import { fileURLToPath } from "node:url";
import { chromium } from "@playwright/test";

const here = dirname(fileURLToPath(import.meta.url));
const out = resolve(process.argv[2] ?? join(here, "../test-results/screenshots"));
const port = 43119;
const origin = `http://127.0.0.1:${port}/sonstellation/`;
const pages = [
  ["home", ""],
  ["home-nl", "nl/"],
  ["use", "use/"],
  ["guide-paths", "use/guides/paths/"],
  ["guide-paths-nl", "nl/use/guides/paths/"],
  ["build", "build/"],
  ["install", "build/install/"],
  ["api", "build/api/"],
  ["adr", "build/adr/"],
  ["licences", "build/licences/"],
  ["not-found", "no-such-page/"],
];
const sizes = [
  ["desktop", { width: 1440, height: 900 }],
  ["phone", { width: 390, height: 844 }],
];

mkdirSync(out, { recursive: true });
const server = spawn(process.execPath, [join(here, "../serve.mjs"), "--port", String(port)], { stdio: "ignore" });
try {
  const browser = await chromium.launch();
  for (const [size, viewport] of sizes) {
    const context = await browser.newContext({ viewport, colorScheme: "dark" });
    const page = await context.newPage();
    for (const [name, path] of pages) {
      for (let attempt = 0; ; attempt++) {
        try {
          await page.goto(origin + path, { waitUntil: "load" });
          break;
        } catch (error) {
          if (attempt > 20) throw error;
          await new Promise((r) => setTimeout(r, 150)); // the server is still starting
        }
      }
      await page.screenshot({ path: join(out, `${name}-${size}.png`), fullPage: name === "home" || name === "build" });
    }
    await context.close();
  }
  await browser.close();
  console.log(`Screenshots written to ${out}`);
} finally {
  server.kill();
}
