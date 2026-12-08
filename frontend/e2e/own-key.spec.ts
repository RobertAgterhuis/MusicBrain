// Slice 4.7 journeys (D-57): every user brings their own AI key and the solution never uses anybody else's.
//   1. the administrator chooses the AI service — there is no key, budget or agreement of the installation to enter
//   2. a user without a key is refused with the way on, and nothing is sent to the AI service
//   3. the user enters a key (write-only), sets a cap, and their story runs on exactly that key; usage and cost show up
//   4. their notes join a story only with consent and their own key, and that story stays theirs
//   5. another user without a key sees the story already told and gets no new one — the first user's key is not borrowed
//   6. the key is removed again: no new story
// The AI service is a stub on this computer (provider-stub.ts) that records every call, so no test calls a real model or holds a real key
// (D-28). The journey CHANGES the installation's AI settings, so it never runs by itself: OWN_KEY_E2E=1, on a throwaway stack only —
// own Postgres and Keycloak with the users of infra/keycloak/provision-dev-users.sh, the API with Ai__OpenAiCompatibleAllowedHosts=127.0.0.1
// and the repository's MusicBrainz fixture. Signs in by itself (it does not rely on a sign-in wall or on shared fixtures).
//   OWN_KEY_STUB_PORT   the stub's port (default 38190)
//   OWN_KEY_SHOTS       a folder for screenshots of the AI page and the admin screen, en and nl (the key's last characters masked)
import { mkdirSync } from "node:fs";
import { join } from "node:path";
import { expect, test, type Browser, type BrowserContext, type Page } from "@playwright/test";
import { expectNoSeriousA11yViolations } from "./fixtures";
import { startProviderStub, type ProviderStub } from "./provider-stub";

const ADMIN = { username: process.env.E2E_ADMIN_USERNAME || "e2e-admin@example.invalid", password: process.env.E2E_ADMIN_PASSWORD };
const USER = { username: process.env.E2E_USER_USERNAME || "e2e-user@example.invalid", password: process.env.E2E_USER_PASSWORD };
const port = Number(process.env.E2E_PORT || 3100);
const stubPort = Number(process.env.OWN_KEY_STUB_PORT || 38190);
const shots = process.env.OWN_KEY_SHOTS;
const baseURL = process.env.E2E_BASE_URL || `http://localhost:${port}`;

// Both in the repository's MusicBrainz fixture: a route of two steps through a shared member.
const KINGS_X = "c8f5272e-8a94-4807-9099-70181e92fc46";
const JELLY_JAM = "246f0c12-d09c-4c75-a1ff-970a58fb3d24";
const route = `/en/path?from=${KINGS_X}&to=${JELLY_JAM}`;
const reverse = `/en/path?from=${JELLY_JAM}&to=${KINGS_X}`;

// Not real keys, and unlike any provider's format. The stub refuses a key that contains "REFUSED".
const USER_KEY = "fake-own-key-of-the-first-user-WXYZ";
const REFUSED_KEY = "fake-own-key-REFUSED-by-the-service-QRST";
// A model name of its own per run: stories are kept per model, so a second run starts without a story told before.
const run = Date.now().toString(36);
const NARRATION_MODEL = `stub-narrator-${run}`;
const QUERY_MODEL = "stub-query";

test.skip(!process.env.OWN_KEY_E2E, "changes the installation's AI settings; set OWN_KEY_E2E=1 on a throwaway stack");
test.skip(
  !ADMIN.password || !USER.password || !process.env.AUTH_SECRET || !process.env.AUTH_KEYCLOAK_ISSUER || !process.env.AUTH_KEYCLOAK_ID,
  "needs the stack's Keycloak and its AUTH_* / E2E_* values",
);
test.use({ baseURL });
test.describe.configure({ mode: "serial" });

let stub: ProviderStub;
const sent = () => stub.requests.filter((r) => r.path.endsWith("/chat/completions"));

test.beforeAll(async () => {
  stub = await startProviderStub(stubPort);
});
test.afterAll(async () => {
  await stub?.close();
});

async function signedIn(browser: Browser, who: { username: string; password?: string }, returnTo: string): Promise<BrowserContext> {
  const context = await browser.newContext({ baseURL, viewport: { width: 1440, height: 900 }, colorScheme: "dark" });
  const page = await context.newPage();
  await page.goto(`/api/auth/login?returnTo=${encodeURIComponent(returnTo)}`);
  await page.waitForURL(/\/realms\/sonstellation\/protocol\/openid-connect\/auth/);
  await page.locator("#username").fill(who.username);
  await page.locator("#password").fill(who.password!);
  await page.locator("#kc-login").click();
  await page.waitForURL((url) => url.pathname === new URL(returnTo, baseURL).pathname);
  return context;
}

async function narrate(page: Page, url: string) {
  await page.goto(url);
  const panel = page.getByTestId("narration");
  await expect(panel).toHaveAttribute("data-phase", "idle");
  await page.getByTestId("narrate").click();
  await expect(panel).toHaveAttribute("data-phase", /^(done|failed)$/, { timeout: 60_000 });
  return panel;
}

async function photograph(page: Page, name: string) {
  if (!shots) return;
  mkdirSync(shots, { recursive: true });
  await page.screenshot({ path: join(shots, `${name}.png`), fullPage: true, mask: [page.getByTestId("own-ai-key-hint")] });
}

async function saveKey(page: Page, key: string) {
  await page.getByTestId("own-ai-key-input").fill(key);
  await page.getByTestId("own-ai-key-save").click();
  await expect(page.getByTestId("own-ai-outcome")).toBeVisible();
}

test("the administrator chooses the AI service and has no key, budget or agreement to enter (D-57)", async ({ browser }) => {
  const context = await signedIn(browser, ADMIN, "/en/admin");
  const page = context.pages()[0]!;
  await expect(page.getByTestId("settings-form")).toBeVisible();

  // What existed only for the installation's own key is gone.
  await expect(page.getByTestId("settings-own-keys")).toContainText("no AI key and no AI budget of its own");
  await expect(page.getByLabel("Monthly AI budget (€)")).toHaveCount(0);
  await expect(page.getByTestId("settings-dpa")).toHaveCount(0);
  await expect(page.getByTestId("credential-anthropic")).toHaveCount(0);
  await expect(page.getByTestId("credential-openai-compatible")).toHaveCount(0);
  await expect(page.getByTestId("credential-discogs")).toBeVisible();

  // Start from the other provider, so this run always makes the switch (a second run finds the stub's service already chosen).
  if ((await page.getByLabel("Provider").inputValue()) !== "anthropic") {
    await page.getByLabel("Provider").selectOption("anthropic");
    await page.getByRole("button", { name: "Save settings" }).click();
    await expect(page.getByTestId("settings-status")).toContainText("Settings saved.", { timeout: 15_000 });
    await expect(page.getByLabel("Provider")).toHaveValue("anthropic");
  }

  await page.getByLabel("Provider").selectOption("openai-compatible");
  await page.getByLabel("Endpoint of the OpenAI-compatible service").fill(`http://127.0.0.1:${stubPort}/v1`);
  await page.getByLabel("Model for narration").fill(NARRATION_MODEL);
  await page.getByLabel("Model for questions").fill(QUERY_MODEL);
  const table = page.getByTestId("price-table");
  for (const box of await table.getByRole("textbox").all()) await box.fill("");
  for (const [row, model] of [
    [1, NARRATION_MODEL],
    [2, QUERY_MODEL],
  ] as const) {
    await table.getByRole("textbox", { name: `Model, row ${row}` }).fill(model);
    await table.getByRole("textbox", { name: `Input price, row ${row}` }).fill("2");
    await table.getByRole("textbox", { name: `Output price, row ${row}` }).fill("10");
  }
  await page.getByRole("button", { name: "Save settings" }).click();
  await expect(page.getByTestId("settings-status")).toContainText("Settings saved.", { timeout: 15_000 });
  await expect(page.getByTestId("settings-status")).toContainText("each user must enter a key again");
  // The form shows what was saved, so a second save cannot silently send the old provider (and strand every user's key).
  await expect(page.getByLabel("Provider")).toHaveValue("openai-compatible");
  await expectNoSeriousA11yViolations(page);
  await photograph(page, "admin-en");
  await page.goto("/nl/admin");
  await expect(page.getByTestId("settings-own-keys")).toContainText("geen eigen AI-sleutel");
  await expectNoSeriousA11yViolations(page);
  await photograph(page, "admin-nl");
  await context.close();
});

test("without an own key a story and a question are refused with the way on, and nothing is sent (D-57)", async ({ browser }) => {
  const context = await signedIn(browser, USER, "/en/me/ai");
  const page = context.pages()[0]!;
  await expect(page.getByRole("heading", { level: 1 })).toHaveText("AI and your key");
  // The user is shared between runs: start without a key and without consent.
  if ((await page.getByTestId("own-ai-key-state").getAttribute("data-state")) !== "not_set") {
    await page.getByTestId("own-ai-key-remove").click();
    await expect(page.getByTestId("own-ai-outcome")).toHaveAttribute("data-outcome", "keyRemoved");
  }
  for (const scope of ["notes", "personalLinks"]) {
    if ((await page.getByTestId(`consent-${scope}`).getAttribute("data-active")) === "true") {
      await page.getByTestId(`consent-${scope}-toggle`).click();
      await expect(page.getByTestId("consent-outcome")).toHaveAttribute("data-outcome", "revoked");
    }
  }
  await expect(page.getByTestId("own-ai-key-state")).toHaveAttribute("data-state", "not_set");
  await expect(page.getByTestId("own-ai-provider")).toContainText(`http://127.0.0.1:${stubPort}/v1`);
  await expect(page.getByTestId("own-ai-key-remove")).toHaveCount(0);
  // personal-data-consent-v2: without a usable own key nothing of the user's is sent, whatever they choose.
  await expect(page.getByTestId("consent-inactive")).toContainText("no usable AI key of your own");
  await expectNoSeriousA11yViolations(page);

  const before = sent().length;
  const panel = await narrate(page, route);
  await expect(panel).toHaveAttribute("data-phase", "failed");
  await expect(page.getByTestId("narration-error")).toHaveAttribute("data-code", "no_key");
  await expect(page.getByTestId("narration-error")).toContainText("Nobody else's key is ever used");
  await expect(panel.getByRole("button", { name: "Try again" })).toHaveCount(0);
  await expectNoSeriousA11yViolations(page);

  await page.goto("/en/ask");
  await page.getByTestId("ask-question").fill("Bands from Texas");
  await page.getByTestId("ask-submit").click();
  await expect(page.getByTestId("ask-error")).toHaveAttribute("data-code", "no_key");
  await expect(page.getByTestId("ask-own-key")).toHaveText("Add your own AI key");
  await expectNoSeriousA11yViolations(page);
  expect(sent().length).toBe(before);

  await page.getByTestId("ask-own-key").click();
  await expect(page).toHaveURL(/\/en\/me\/ai#key$/);
  await context.close();
});

test("a user enters their own key, write-only, and their story runs on exactly that key (D-57)", async ({ browser }) => {
  const context = await signedIn(browser, USER, "/en/me/ai");
  const page = context.pages()[0]!;

  // A key that cannot be one is refused on its field; nothing of it comes back.
  await saveKey(page, "two words");
  await expect(page.getByTestId("own-ai-outcome")).toHaveAttribute("data-outcome", "keyInvalid");
  await expect(page.getByTestId("own-ai-key-input")).toHaveAttribute("aria-invalid", "true");
  await expect(page.getByTestId("own-ai-key-input")).toHaveValue("");
  await expect(page.getByTestId("own-ai-key-state")).toHaveAttribute("data-state", "not_set");
  expect(page.url()).not.toContain("two");
  await expectNoSeriousA11yViolations(page);

  await saveKey(page, USER_KEY);
  await expect(page.getByTestId("own-ai-outcome")).toHaveAttribute("data-outcome", "keySaved");
  await expect(page.getByTestId("own-ai-key-state")).toHaveAttribute("data-state", "usable");
  await expect(page.getByTestId("own-ai-key-hint")).toContainText("WXYZ");
  // Write-only: the key is nowhere in the page, the address or the field.
  await expect(page.getByTestId("own-ai-key-input")).toHaveValue("");
  expect(await page.content()).not.toContain(USER_KEY);
  expect(page.url()).not.toContain(USER_KEY);
  await expect(page.getByTestId("consent-inactive")).toHaveCount(0);

  // The user's own monthly cap, in either notation.
  await page.getByTestId("own-ai-cap-input").fill("lots");
  await page.getByTestId("own-ai-cap-save").click();
  await expect(page.getByTestId("own-ai-outcome")).toHaveAttribute("data-outcome", "capInvalid");
  await expect(page.getByTestId("own-ai-cap-input")).toHaveAttribute("aria-invalid", "true");
  await page.getByTestId("own-ai-cap-input").fill("2,50");
  await page.getByTestId("own-ai-cap-save").click();
  await expect(page.getByTestId("own-ai-outcome")).toHaveAttribute("data-outcome", "capSaved");
  await expect(page.getByTestId("own-ai-cap-input")).toHaveValue("2.50");
  await expect(page.getByTestId("own-ai-cap-default")).toHaveText("You chose this cap yourself.");
  await expect(page.getByTestId("own-ai-spent")).toContainText("€2.50");

  const before = sent().length;
  const storiesBefore = await page.getByTestId("own-ai-usage-path").getByRole("cell").nth(1).innerText();
  const panel = await narrate(page, route);
  await expect(panel).toHaveAttribute("data-phase", "done");
  await expect(page.getByTestId("narration-cached")).toHaveCount(0);
  await expect(page.getByTestId("narration-segments").getByRole("listitem").first()).toContainText("are connected");
  await expect(page.getByTestId("narration-end")).toContainText(NARRATION_MODEL);
  await expectNoSeriousA11yViolations(page);

  // One call left, to the configured service, with this user's key in the Authorization header and nowhere else.
  const calls = sent().slice(before);
  expect(calls).toHaveLength(1);
  expect(calls[0]!.authorization).toBe(`Bearer ${USER_KEY}`);
  expect(calls[0]!.path).toBe("/v1/chat/completions");
  expect(calls[0]!.body).not.toContain(USER_KEY);

  // The call is counted for this user, with an estimated cost from the administrator's prices (900 in, 250 out at 2 / 10 per million).
  await page.goto("/en/me/ai");
  const stories = page.getByTestId("own-ai-usage-path");
  await expect(stories.getByRole("cell").nth(1)).toHaveText(String(Number(storiesBefore) + 1));
  await expect(stories.getByRole("cell").nth(3)).not.toHaveText("€0.00");
  await expect(page.getByTestId("own-ai-spent")).not.toContainText("€0.00 of");
  await expectNoSeriousA11yViolations(page);
  await photograph(page, "ai-en");
  await page.goto("/nl/me/ai");
  await expect(page.getByRole("heading", { level: 1 })).toHaveText("AI en je sleutel");
  await expect(page.getByTestId("own-ai-key-state")).toContainText("Er is een sleutel ingesteld");
  await expectNoSeriousA11yViolations(page);
  await photograph(page, "ai-nl");
  await context.close();
});

test("with consent and an own key the user's note joins their story, which stays theirs (FR-111, D-57)", async ({ browser }) => {
  const context = await signedIn(browser, USER, "/en/me/ai");
  const page = context.pages()[0]!;
  const noteUrl = `/api/me/notes/artist/${KINGS_X}`;
  const existing = await page.request.get(noteUrl);
  const version = existing.status() === 200 ? ((await existing.json()) as { version: number }).version : null;
  const marker = `own-key journey note ${run}`;
  expect((await page.request.put(noteUrl, { data: { body: marker, version } })).status()).toBe(200);

  await page.getByTestId("consent-notes-toggle").click();
  await expect(page.getByTestId("consent-outcome")).toHaveAttribute("data-outcome", "granted");
  await expect(page.getByTestId("consent-notes")).toHaveAttribute("data-active", "true");

  const before = sent().length;
  const panel = await narrate(page, route);
  await expect(panel).toHaveAttribute("data-phase", "done");
  await expect(page.getByTestId("narration-personal")).toBeVisible();
  await expect(page.getByTestId("narration-segments")).toContainText("as your own note says");
  const calls = sent().slice(before);
  expect(calls).toHaveLength(1);
  expect(calls[0]!.authorization).toBe(`Bearer ${USER_KEY}`);
  expect(calls[0]!.body).toContain(marker);
  await context.close();
});

test("another user without a key sees the story already told, gets no new one, and no key is borrowed (D-57)", async ({ browser }) => {
  // The administrator is just another user here: no key of their own.
  const context = await signedIn(browser, ADMIN, "/en/me/ai");
  const page = context.pages()[0]!;
  if ((await page.getByTestId("own-ai-key-state").getAttribute("data-state")) !== "not_set") {
    await page.getByTestId("own-ai-key-remove").click();
    await expect(page.getByTestId("own-ai-outcome")).toHaveAttribute("data-outcome", "keyRemoved");
  }
  await expect(page.getByTestId("own-ai-key-state")).toHaveAttribute("data-state", "not_set");
  // Usage is per user: the first user's calls are not this user's.
  await expect(page.getByTestId("own-ai-usage-path").getByRole("cell").nth(1)).toHaveText("0");

  const before = sent().length;
  // The story the first user paid for, over public data: shown to anyone, without their note.
  const told = await narrate(page, route);
  await expect(told).toHaveAttribute("data-phase", "done");
  await expect(page.getByTestId("narration-cached")).toBeVisible();
  await expect(page.getByTestId("narration-personal")).toHaveCount(0);
  await expect(page.getByTestId("narration-segments")).not.toContainText("as your own note says");

  // A route nobody told yet needs a model call: refused, although a usable key of another user exists.
  const fresh = await narrate(page, reverse);
  await expect(fresh).toHaveAttribute("data-phase", "failed");
  await expect(page.getByTestId("narration-error")).toHaveAttribute("data-code", "no_key");
  await expect(page.getByTestId("narration-own-key")).toHaveAttribute("href", "/en/me/ai#key");
  expect(sent().length).toBe(before);
  await context.close();
});

test("a key the service refuses says so; a removed key tells no new story (D-57)", async ({ browser }) => {
  const context = await signedIn(browser, USER, "/en/me/ai");
  const page = context.pages()[0]!;
  await saveKey(page, REFUSED_KEY);
  await expect(page.getByTestId("own-ai-outcome")).toHaveAttribute("data-outcome", "keySaved");
  const refused = await narrate(page, reverse);
  await expect(refused).toHaveAttribute("data-phase", "failed");
  await expect(page.getByTestId("narration-error")).toHaveAttribute("data-code", "key_refused");
  await expect(page.getByTestId("narration-own-key")).toHaveText("Check your AI key");
  expect(await page.content()).not.toContain(REFUSED_KEY);
  expect(sent().at(-1)!.authorization).toBe(`Bearer ${REFUSED_KEY}`);

  await page.goto("/en/me/ai");
  await page.getByTestId("own-ai-key-remove").click();
  await expect(page.getByTestId("own-ai-outcome")).toHaveAttribute("data-outcome", "keyRemoved");
  await expect(page.getByTestId("own-ai-key-state")).toHaveAttribute("data-state", "not_set");
  await expect(page.getByTestId("consent-inactive")).toBeVisible();
  // Consent still on, but without a key nothing personal is sent and no story is made.
  await page.getByTestId("consent-notes-toggle").click();
  await expect(page.getByTestId("consent-outcome")).toHaveAttribute("data-outcome", "revoked");

  const before = sent().length;
  const none = await narrate(page, reverse);
  await expect(none).toHaveAttribute("data-phase", "failed");
  await expect(page.getByTestId("narration-error")).toHaveAttribute("data-code", "no_key");
  expect(sent().length).toBe(before);
  await context.close();
});

test("a form on another site cannot plant or remove a key (CSRF)", async ({ browser }) => {
  const context = await signedIn(browser, USER, "/en/me/ai");
  const page = context.pages()[0]!;
  const foreign: Record<string, string>[] = [{ Origin: "https://evil.example" }, { Origin: baseURL, "Sec-Fetch-Site": "cross-site" }];
  for (const headers of foreign) {
    const response = await page.request.post("/api/me/ai", {
      headers,
      form: { locale: "en", action: "setKey", key: "planted-by-another-site" },
      maxRedirects: 0,
    });
    expect(response.status()).toBe(403);
  }
  await page.reload();
  await expect(page.getByTestId("own-ai-key-state")).toHaveAttribute("data-state", "not_set");
  await context.close();
});
