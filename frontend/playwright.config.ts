// Playwright + axe journeys (brief §7, ADR 0013). Needs the API with the full local dump (D-11):
// SONSTELLATION_API_URL (default http://127.0.0.1:8080). Locally the Microsoft Edge channel is used (no bundled Chromium download);
// set PW_CHANNEL= (empty) to use Playwright's Chromium, e.g. in CI.
// Since the sign-in wall (D-58) the suite runs signed in (e2e/fixtures.ts): it needs the local Keycloak with the users of
// infra/keycloak/provision-dev-users.sh and AUTH_* / E2E_* from .env; without them the signed-in journeys are skipped (D-34).
// E2E_PORT (default 3100) moves the web server the suite starts; the realm must allow that address (see the README).
import { defineConfig, devices } from "@playwright/test";

// `||`, not `??`, for every address read from the environment: a developer's .env may hold a name with nothing after it (KEYCLOAK_PORT=),
// and an empty value must mean "the default", not port 0 or an address without a host.
const port = Number(process.env.E2E_PORT || 3100);
// localhost, not 127.0.0.1: the session cookie and Keycloak's redirect addresses are bound to the name in AUTH_URL.
const baseURL = process.env.E2E_BASE_URL || `http://localhost:${port}`;
const channel = process.env.PW_CHANNEL ?? "msedge";

export default defineConfig({
  testDir: "./e2e",
  globalSetup: "./e2e/global-setup.ts",
  fullyParallel: true,
  // One `next start` serves every worker. At 12 workers (half of 24 threads) each GPU-drawing a sky, server renders took 8–9 s and a
  // filter's navigation sometimes never committed within 15 s (traced at 4.1 integration: the RSC answered in 0.2 s, the transition waited
  // on a starved server). Six workers keep the server at a load a person can reach; override with PW_WORKERS.
  workers: process.env.PW_WORKERS ? Number(process.env.PW_WORKERS) : process.env.CI ? undefined : 6,
  forbidOnly: !!process.env.CI,
  retries: process.env.CI ? 1 : 0,
  reporter: [["list"]],
  outputDir: "./test-results",
  use: {
    baseURL,
    ...devices["Desktop Edge"],
    viewport: { width: 1440, height: 900 },
    trace: "retain-on-failure",
    ...(channel ? { channel } : {}),
    launchOptions: { args: ["--enable-gpu", "--ignore-gpu-blocklist", "--use-angle=d3d11"] },
  },
  webServer: process.env.E2E_BASE_URL
    ? undefined
    : {
        // Through the launcher: it stamps every request with its TCP peer, as the production image does (scripts/next-with-peer.cjs).
        command: `node scripts/next-with-peer.cjs start -p ${port}`,
        url: `http://127.0.0.1:${port}/api/health`,
        reuseExistingServer: true,
        timeout: 120_000,
        env: {
          SONSTELLATION_API_URL: process.env.SONSTELLATION_API_URL || "http://127.0.0.1:8080",
          SONSTELLATION_TRUSTED_PROXY_HOPS: "0",
          // Sign-in needs the local Keycloak and the AUTH_* values from .env; the browser uses localhost, because the callback URL
          // registered in the realm is http://localhost:<port>/api/auth/callback/keycloak.
          ...Object.fromEntries(
            ["AUTH_SECRET", "AUTH_KEYCLOAK_ID", "AUTH_KEYCLOAK_SECRET", "AUTH_KEYCLOAK_ISSUER"].flatMap((k) =>
              process.env[k] ? [[k, process.env[k]!]] : [],
            ),
          ),
          AUTH_URL: `http://localhost:${port}`,
          ...(process.env.BENCH ? { SONSTELLATION_BENCH: "1" } : {}),
        },
      },
});
