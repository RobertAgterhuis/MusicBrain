import { defineConfig } from "@playwright/test";

// The spec starts its own servers on free loopback ports (servers.ts): nothing here touches a running installation.
export default defineConfig({
  testDir: ".",
  outputDir: "../test-results",
  fullyParallel: true,
  workers: 2,
  reporter: [["list"]],
  timeout: 45_000,
  use: { colorScheme: "dark", viewport: { width: 1440, height: 900 } },
  projects: [
    {
      name: "chromium",
      // WAKE_CHROMIUM=<path to a Chromium executable> runs the checks on a browser that is already on the computer.
      use: { browserName: "chromium", launchOptions: process.env.WAKE_CHROMIUM ? { executablePath: process.env.WAKE_CHROMIUM } : {} },
    },
  ],
});
