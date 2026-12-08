// Shared by every journey. Since the sign-in wall (D-58) the whole app needs a session, so the suite runs signed in: import `test` from
// here and a journey starts as `e2e-user`. `test.use({ role: … })` chooses another account, or "anonymous" for the journeys about the
// wall itself, the sign-in screen, the help and shared maps.
//
// How a role is signed in: once per Playwright worker, through the real Keycloak login page (global-setup.ts empties e2e/.auth first).
// One sign-in for the whole run would not last: the realm rotates refresh tokens, so every worker needs a session of its own, and the
// saved cookie must follow each refresh. Before every test the saved session is asked "am I signed in?" (which refreshes it when
// needed, and saves the new cookie); a session that has ended — a journey signed out, the run took long — is signed in again.
// Without Keycloak (CI, D-34) a journey that needs a session is skipped.
import AxeBuilder from "@axe-core/playwright";
import { existsSync, mkdirSync, rmSync } from "node:fs";
import { dirname, join } from "node:path";
import { test as base, expect, request as playwrightRequest, type Browser, type Page } from "@playwright/test";

export { expect };

/**
 * D-60: what each account is on the user list (the stack's provisioning puts them there): `admin` is the break-glass administrator,
 * `user` and `leaver` have the role User, `dataManager` the role Data manager, and `stranger` can sign in at Keycloak but is not on the
 * list — every page behind the wall shows them the no-access page.
 */
export type Role = "user" | "admin" | "leaver" | "dataManager" | "stranger" | "anonymous";
type Account = { username: string; password: string };

export const AUTH_DIR = join(__dirname, ".auth");
/**
 * A browser without a session. `browser.newContext()` takes over the journey's own session, so a visitor who must not be signed in —
 * someone a map is shared with — is opened with `browser.newContext({ storageState: ANONYMOUS })`.
 */
export const ANONYMOUS = { cookies: [], origins: [] };

/** Why signed-in journeys cannot run here, or null when they can. Never a value, only which names are missing. */
export function signInUnavailable(): string | null {
  const missing = ["E2E_ADMIN_PASSWORD", "E2E_USER_PASSWORD", "AUTH_SECRET", "AUTH_KEYCLOAK_ISSUER", "AUTH_KEYCLOAK_ID"].filter(
    (name) => !process.env[name],
  );
  return missing.length > 0 ? `needs the local Keycloak and ${missing.join(", ")} from .env (D-34: skipped without them)` : null;
}

/** The account of a role; everybody but the admin shares the user's password (infra/keycloak/provision-dev-users.sh). */
export function accountOf(role: Exclude<Role, "anonymous">): Account {
  const password = (role === "admin" ? process.env.E2E_ADMIN_PASSWORD : process.env.E2E_USER_PASSWORD) ?? "";
  const username = {
    // `||`: an empty name in .env is the default, as in infra/keycloak/provision-dev-users.sh (`${NAME:-default}`).
    admin: process.env.E2E_ADMIN_USERNAME || "e2e-admin@example.invalid",
    user: process.env.E2E_USER_USERNAME || "e2e-user@example.invalid",
    leaver: process.env.E2E_LEAVER_USERNAME || "e2e-leaver@example.invalid",
    dataManager: process.env.E2E_DATA_USERNAME || "e2e-data@example.invalid",
    stranger: process.env.E2E_STRANGER_USERNAME || "e2e-stranger@example.invalid",
  }[role];
  return { username, password };
}

/**
 * Signs in through the sign-in screen and Keycloak's login page, starting at `url` (any page: behind the wall it leads to the sign-in
 * screen and comes back). For the journeys that are about signing in; everything else starts signed in through its role.
 */
export async function signInThroughKeycloak(page: Page, url: string, who: Account): Promise<void> {
  await page.goto(url);
  await page.getByTestId("sign-in").click();
  await page.waitForURL(/\/realms\/sonstellation\/protocol\/openid-connect\/auth/);
  await page.locator("#username").fill(who.username);
  await page.locator("#password").fill(who.password);
  await page.locator("#kc-login").click();
  await page.waitForURL((u) => !u.pathname.startsWith("/realms/") && !u.pathname.startsWith("/api/auth/"), { timeout: 30_000 });
}

/** True when the saved session still answers as signed in; the answer's refreshed cookie is saved back. */
async function stillSignedIn(file: string, baseURL: string): Promise<boolean> {
  if (!existsSync(file)) return false;
  const api = await playwrightRequest.newContext({ baseURL, storageState: file });
  try {
    const response = await api.get("/api/account");
    const body: unknown = response.ok() ? await response.json() : null;
    const signedIn = typeof body === "object" && body !== null && (body as { signedIn?: unknown }).signedIn === true;
    if (signedIn) await api.storageState({ path: file });
    return signedIn;
  } catch {
    return false;
  } finally {
    await api.dispose();
  }
}

async function signInAndSave(browser: Browser, who: Account, file: string, baseURL: string): Promise<void> {
  mkdirSync(dirname(file), { recursive: true });
  rmSync(file, { force: true });
  const context = await browser.newContext({ baseURL });
  try {
    const page = await context.newPage();
    await signInThroughKeycloak(page, "/en", who);
    await page.waitForURL((u) => u.pathname === "/en");
    await context.storageState({ path: file });
  } finally {
    await context.close();
  }
}

export const test = base.extend<{ role: Role }>({
  role: ["user", { option: true }],
  storageState: async ({ role, browser, baseURL }, provide, testInfo) => {
    if (role === "anonymous") return provide(ANONYMOUS);
    const unavailable = signInUnavailable();
    testInfo.skip(unavailable !== null, unavailable ?? "");
    const file = join(AUTH_DIR, `${role}-${testInfo.parallelIndex}.json`);
    const origin = baseURL ?? "";
    if (!(await stillSignedIn(file, origin))) await signInAndSave(browser, accountOf(role), file, origin);
    await provide(file);
  },
  // What the journey's own browser refreshed is kept for the next journey of this worker (a rotated refresh token is spent).
  context: async ({ context, role }, provide, testInfo) => {
    await provide(context);
    if (role === "anonymous" || signInUnavailable() !== null) return;
    await context.storageState({ path: join(AUTH_DIR, `${role}-${testInfo.parallelIndex}.json`) }).catch(() => undefined);
  },
});

export const KINGS_X = "c8f5272e-8a94-4807-9099-70181e92fc46";
export const artistUrl = (mbid: string, query = "", locale = "en") => `/${locale}/artist/${mbid}${query}`;

/** WCAG 2.1 AA scan; serious and critical violations fail the test (brief §7). */
export async function expectNoSeriousA11yViolations(page: Page): Promise<void> {
  // After a server action the document title is briefly absent while the new render streams in; a page that never gets one fails here.
  await expect(page).toHaveTitle(/\S/, { timeout: 15_000 });
  const result = await new AxeBuilder({ page }).withTags(["wcag2a", "wcag2aa", "wcag21a", "wcag21aa"]).analyze();
  const bad = result.violations.filter((v) => v.impact === "serious" || v.impact === "critical");
  expect(bad.map((v) => `${v.id}: ${v.nodes.map((n) => n.target.join(" ")).join(", ")}`)).toEqual([]);
}

/** Waits for the seeded layout (independent of WebGL) and returns its hash. */
export async function layoutHash(page: Page): Promise<string> {
  const sky = page.getByTestId("sky");
  await expect(sky).toHaveAttribute("data-layout-hash", /^[0-9a-f]{8}$/, { timeout: 20_000 });
  return (await sky.getAttribute("data-layout-hash")) ?? "";
}

/** D-47, design 03: the artist's side panel shows one tab at a time; open the one a test needs (and check the URL keeps it). */
export async function openPanelTab(page: Page, tab: "listen" | "about" | "facts" | "lineup" | "discography" | "links"): Promise<void> {
  await page.getByTestId(`panel-tab-${tab}`).click();
  await expect(page.getByTestId(`panel-tab-${tab}`)).toHaveAttribute("aria-selected", "true");
  await expect(page).toHaveURL(new RegExp(`[?&]tab=${tab}(&|$)`));
}

/** The account menu has its answer: the page has hydrated (e2e flake cause no. 1: interacting before hydration). */
export async function signedInHeader(page: Page): Promise<void> {
  await expect(page.getByTestId("account").first()).toHaveAttribute("data-state", "signedIn", { timeout: 15_000 });
}

/** Opens a page as the journey's role (already signed in) and waits until it has hydrated. */
export async function openSignedIn(page: Page, url: string): Promise<void> {
  await page.goto(url);
  await signedInHeader(page);
}

/** The app's own address: sign-in cookies and Keycloak's redirects are bound to `localhost`, never 127.0.0.1. */
export const E2E_PORT = Number(process.env.E2E_PORT || 3100);
export const E2E_ORIGIN = process.env.E2E_BASE_URL || `http://localhost:${E2E_PORT}`;
