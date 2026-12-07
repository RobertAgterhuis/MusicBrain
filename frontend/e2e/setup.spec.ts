// D-49 / D-51 / D-52 (ADR 0018 "Slice 4.2"): the whole first-run setup, once, against its own stack — a fresh installation with the fixture
// sources and its own Keycloak (e2e/setup-stack/run.sh brings it up; the journey locks setup, so every run needs a new stack).
// Opt-in: SETUP_E2E=1 with E2E_BASE_URL=http://localhost:13000. Also photographs every step at 1440×900 and 390×844 into artifacts/setup/
// and, with HELP_SCREENSHOTS=1, the help screenshots (1280×800, en and nl) into public/help/.
import { randomBytes } from "node:crypto";
import path from "node:path";
import { expect, test, type Page } from "@playwright/test";
import { expectNoSeriousA11yViolations } from "./fixtures";

test.skip(!process.env.SETUP_E2E, "set SETUP_E2E=1 (and run e2e/setup-stack/run.sh) for the first-run setup journey");
test.describe.configure({ mode: "serial" });
test.use({ colorScheme: "dark", reducedMotion: "reduce" });

const shots = path.resolve(__dirname, "../../artifacts/setup");
const help = (locale: string, name: string) => path.resolve(__dirname, `../public/help/${locale}/${name}.png`);
const DESKTOP = { width: 1440, height: 900 };
const PHONE = { width: 390, height: 844 };
const HELP = { width: 1280, height: 800 };
/** Made for this run only; never printed. */
const ADMIN = { email: `first.admin.${randomBytes(4).toString("hex")}@example.invalid`, password: randomBytes(18).toString("base64url") };

const wizard = (page: Page) => page.getByTestId("setup-wizard");
const atStep = (page: Page, step: string) => expect(wizard(page)).toHaveAttribute("data-step", step, { timeout: 15_000 });

/** The step as a person sees it, on a desktop and on a phone; the page is left at the desktop size. */
async function photograph(page: Page, name: string) {
  await page.screenshot({ path: path.join(shots, `${name}-1440x900.png`), fullPage: true });
  await page.setViewportSize(PHONE);
  await page.screenshot({ path: path.join(shots, `${name}-390x844.png`), fullPage: true });
  // No sideways scrolling on a phone (WCAG 1.4.10 reflow).
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(PHONE.width);
  await page.setViewportSize(DESKTOP);
}

/** The same screen in both languages for the help pages; a reload lands on the step the server's state gives. */
async function helpShots(page: Page, name: string) {
  if (!process.env.HELP_SCREENSHOTS) return;
  await page.setViewportSize(HELP);
  for (const locale of ["nl", "en"]) {
    await page.goto(`/${locale}/setup`);
    await expect(wizard(page)).toBeVisible();
    await page.screenshot({ path: help(locale, name) });
  }
  await page.setViewportSize(DESKTOP);
}

test("first run: every page leads to setup, the setup runs to the end, the new administrator signs in, and setup is gone", async ({
  page,
}) => {
  test.setTimeout(600_000);
  await page.setViewportSize(DESKTOP);

  // Before setup every page leads to it; the status tells anyone the phase and nothing more.
  await page.goto("/");
  await expect(page).toHaveURL(/\/en\/setup$/);
  await page.goto("/en/artist/c8f5272e-8a94-4807-9099-70181e92fc46");
  await expect(page).toHaveURL(/\/en\/setup$/);
  await atStep(page, "welcome");
  await expect(page.getByRole("heading", { level: 1 })).toHaveText("Set up Sonstellation");
  expect((await page.request.get("/en/help/administration")).status()).toBe(200);
  expect((await page.request.get("/api/health")).status()).toBe(200);

  // D-52 and its rebinding / cross-site defences, through the web tier: refusals are 404s and change nothing.
  const api = page.request;
  expect((await api.get("/api/setup/progress")).status()).toBe(200);
  expect((await api.get("/api/setup/progress", { headers: { Host: "evil.example:13000" } })).status()).toBe(404);
  const hostile: Record<string, string>[] = [
    { Origin: "http://evil.example:13000" },
    { "Sec-Fetch-Site": "cross-site" },
    { "Sec-Fetch-Site": "same-site" },
  ];
  for (const headers of hostile) {
    expect((await api.post("/api/setup/start", { headers, data: { sources: ["musicbrainz"] } })).status()).toBe(404);
    expect((await api.post("/api/setup/finish", { headers, data: {} })).status()).toBe(404);
  }
  expect((await api.post("/api/setup/unknown", { data: {} })).status()).toBe(404);
  expect((await (await api.get("/api/setup/progress")).json()).chain).toEqual([]);

  await expectNoSeriousA11yViolations(page);
  await photograph(page, "01-welcome");
  await helpShots(page, "setup-welcome");
  await page.goto("/en/setup");

  // Disk space: the worker measures the fixture releases and the free space.
  await page.getByTestId("setup-begin").click();
  await atStep(page, "disk");
  await expect(page.getByTestId("setup-step-title")).toBeFocused();
  const probe = page.getByTestId("setup-probe");
  await expect(probe).toBeVisible({ timeout: 60_000 });
  await expect(probe.getByRole("row", { name: /MusicBrainz/ })).toContainText("20261202-002233");
  await expect(probe.getByRole("row", { name: /Discogs/ })).toContainText("20261201");
  await expect(page.getByTestId("setup-free-data")).toContainText(/GB|TB/);
  await expectNoSeriousA11yViolations(page);
  await photograph(page, "02-disk");

  // Sources: MusicBrainz cannot be switched off; Wikimedia needs a contact, so this run leaves it out (the fixture stack has no Wikimedia).
  await page.getByTestId("setup-disk-next").click();
  await atStep(page, "sources");
  await page.getByTestId("setup-source-musicbrainz").click();
  await expect(page.getByTestId("setup-source-musicbrainz")).toBeChecked();
  await expect(page.getByTestId("setup-contact")).toBeVisible();
  await expectNoSeriousA11yViolations(page);
  await photograph(page, "03-sources");
  await page.getByTestId("setup-start").click();
  await expect(
    page.getByText("Wikimedia needs your contact first.").or(page.getByText(/Enter an e-mail address or an https address/)),
  ).toBeVisible();
  await atStep(page, "sources");
  await page.getByTestId("setup-source-wikimedia").uncheck();
  await expect(page.getByTestId("setup-contact")).toHaveCount(0);
  await expect(page.getByTestId("setup-estimate")).toContainText("There is enough room.");
  await page.getByTestId("setup-start").click();

  // Import: download and import MusicBrainz, then Discogs, then maintenance; progress survives a reload.
  await atStep(page, "import");
  await expect(page.getByTestId("setup-job")).toHaveCount(5);
  await photograph(page, "04-import");
  await page.reload();
  await atStep(page, "import");
  await expect(page.getByTestId("setup-import-done")).toBeVisible({ timeout: 300_000 });
  await expect(page.locator('[data-testid="setup-job"][data-state="succeeded"]')).toHaveCount(5);
  await expect(page.getByTestId("setup-log")).toBeVisible();
  await expectNoSeriousA11yViolations(page);
  await photograph(page, "04-import-done");
  await helpShots(page, "setup-import");
  await page.goto("/en/setup");
  await atStep(page, "import");

  // Keys: explained, skippable.
  await page.getByTestId("setup-import-next").click();
  await atStep(page, "keys");
  await expect(page.getByTestId("setup-key-state")).toHaveText("No key stored.");
  await expect(page.getByText("Without it: no narration on routes and no plain-language questions.")).toBeVisible();
  await expectNoSeriousA11yViolations(page);
  await photograph(page, "05-keys");
  await expect(page.getByTestId("setup-keys-next")).toHaveText("Skip for now");
  await page.getByTestId("setup-keys-next").click();

  // The first administrator: the rules are checked before anything is stored, then the worker creates the account in Keycloak.
  await atStep(page, "admin");
  await page.getByTestId("setup-email").fill(ADMIN.email);
  await page.getByTestId("setup-password").fill("too-short");
  await page.getByTestId("setup-passwordConfirmation").fill("different");
  await page.getByTestId("setup-admin-create").click();
  await expect(page.getByText("At least 12 characters.", { exact: true })).toBeVisible();
  await expect(page.getByText("The passwords are not the same.")).toBeVisible();
  await expect(page.getByTestId("setup-password")).toHaveAttribute("aria-invalid", "true");
  await expectNoSeriousA11yViolations(page);
  await photograph(page, "06-admin");
  await page.getByTestId("setup-email").fill(ADMIN.email);
  await page.getByTestId("setup-password").fill(ADMIN.password);
  await page.getByTestId("setup-passwordConfirmation").fill(ADMIN.password);
  await page.getByTestId("setup-admin-create").click();
  await expect(page.getByTestId("setup-admin-created")).toBeVisible({ timeout: 120_000 });
  // Nothing of the account is ever shown again.
  expect(JSON.stringify(await (await api.get("/api/setup/progress")).json())).not.toContain(ADMIN.email);
  await photograph(page, "06-admin-created");

  // Finish: locks setup for good.
  await page.getByTestId("setup-admin-next").click();
  await atStep(page, "done");
  await expect(page.getByText("Everything is ready.")).toBeVisible();
  await expectNoSeriousA11yViolations(page);
  await photograph(page, "07-finish");
  await page.getByTestId("setup-finish").click();
  await expect(page.getByTestId("setup-finished")).toBeVisible();
  await expectNoSeriousA11yViolations(page);
  await photograph(page, "08-finished");

  // The new administrator signs in and reaches the admin screen.
  await page.getByTestId("setup-sign-in").click();
  await page.waitForURL(/\/realms\/sonstellation\/protocol\/openid-connect\/auth/);
  await page.locator("#username").fill(ADMIN.email);
  await page.locator("#password").fill(ADMIN.password);
  await page.locator("#kc-login").click();
  await page.waitForURL((url) => url.pathname === "/en/admin");
  await expect(page.getByTestId("signed-in-as")).toContainText(ADMIN.email);
  await expect(page.getByTestId("settings-form")).toBeVisible();
  await expect(page.getByTestId("settings-wikimedia-contact")).toHaveValue("");

  // Setup is gone: the page and every setup call are 404s, and the app's pages open as usual.
  expect((await api.get("/en/setup")).status()).toBe(404);
  expect((await api.get("/nl/setup")).status()).toBe(404);
  expect((await api.get("/api/setup/progress")).status()).toBe(404);
  expect((await api.post("/api/setup/finish", { data: {} })).status()).toBe(404);
  expect(
    (await api.post("/api/setup/admin", { data: { email: "x@example.org", password: "x", passwordConfirmation: "x" } })).status(),
  ).toBe(404);
  await page.goto("/en");
  await expect(page).toHaveURL(/\/en$/);
  await expect(page.getByRole("combobox").first()).toBeVisible();
  for (const pathName of ["/en/help", "/en/ask", "/nl", "/en/path"]) {
    expect((await api.get(pathName)).status(), pathName).toBe(200);
  }
  // The imported fixture catalogue is searchable.
  const hits = (await (await api.get("/api/search?q=Xenuphobe")).json()) as { hits: unknown[] };
  expect(hits.hits.length).toBeGreaterThan(0);
});
