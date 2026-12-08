// Browser checks of the built site (ADR 0020). Two servers on loopback ports of their own: the project site under /sonstellation/
// and the same site built for a custom domain under /. Nothing here touches the application or its ports.
import { defineConfig } from "@playwright/test";

export const PROJECT_SITE = "http://127.0.0.1:43117/sonstellation/";
export const ROOT_SITE = "http://127.0.0.1:43118/";

export default defineConfig({
  testDir: "e2e",
  outputDir: "test-results",
  fullyParallel: true,
  forbidOnly: !!process.env.CI,
  retries: 0,
  workers: process.env.CI ? 2 : 4,
  reporter: process.env.CI ? [["github"], ["list"]] : [["list"]],
  use: { baseURL: PROJECT_SITE, colorScheme: "dark", trace: "retain-on-failure" },
  projects: [
    { name: "desktop", use: { browserName: "chromium", viewport: { width: 1440, height: 900 } } },
    { name: "phone", use: { browserName: "chromium", viewport: { width: 390, height: 844 }, hasTouch: true, isMobile: true } },
  ],
  webServer: [
    { command: "node build.mjs && node serve.mjs --port 43117", url: PROJECT_SITE, reuseExistingServer: false, timeout: 60_000 },
    {
      // Written under node_modules so that every tool that skips node_modules skips this second copy too.
      command:
        "node build.mjs --base / --out node_modules/.cache/site-root && node serve.mjs --base / --port 43118 --dir node_modules/.cache/site-root",
      url: ROOT_SITE,
      reuseExistingServer: false,
      timeout: 60_000,
    },
  ],
});
