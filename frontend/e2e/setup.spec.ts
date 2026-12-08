// D-49 / D-51 / D-52 (ADR 0018 "Slice 4.2"): the whole first-run setup, once, against its own stack — a fresh installation with the fixture
// sources and its own Keycloak (e2e/setup-stack/run.sh brings it up; the journey locks setup, so every run needs a new stack).
// D-56: setup is finished while the Discogs download still runs (the fixture server holds it back): the Finish step shows the progress,
// the app opens, every visitor sees the notice in en and nl, the admin card shows the running job, and the notice goes when the chain ends.
// D-57 / D-58 / D-60: the keys step asks for nothing; after Finish the app is behind sign-in; setup's administrator is on the user list
// as Administrator, invites somebody (the worker makes the account while the import still runs), and that person gets in as User.
// Opt-in: SETUP_E2E=1 with E2E_BASE_URL=http://localhost:13000. Also photographs every step at 1440×900 and 390×844 into artifacts/setup/
// and, with HELP_SCREENSHOTS=1, the help screenshots (1280×800, en and nl) into public/help/: the setup steps, the sign-in screen,
// "AI and your key" of a new user, the administrator's settings and cards, and "Users and rights" — the screens a fresh installation
// shows, with no address but example ones.
import { execFileSync } from "node:child_process";
import { randomBytes } from "node:crypto";
import { readFileSync } from "node:fs";
import path from "node:path";
import { expect, test, type Page } from "@playwright/test";
import { expectNoSeriousA11yViolations } from "./fixtures";
import { adminShots, ownKeyShot, signInScreenShot, usersShot } from "./help-shots";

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
/** Whom the new administrator invites (D-60); the password is the one this person chooses at the forced change. */
const GUEST = {
  email: `invited.${randomBytes(4).toString("hex")}@example.invalid`,
  password: `Chosen-${randomBytes(18).toString("base64url")}`,
};

/** A value of the repository's .env (the stack was started from it); never printed. */
function envValue(key: string): string {
  const line = readFileSync(path.resolve(__dirname, "../../.env"), "utf8")
    .split(/\r?\n/)
    .find((l) => l.startsWith(`${key}=`));
  if (!line) throw new Error(`${key} is not in .env`);
  return line.slice(key.length + 1);
}

/**
 * A request from inside the stack's network (the fixtures container, which has Node): a client that is not this computer's browser.
 * Redirects are not followed. No secret goes in or comes out.
 */
function fromStack(
  url: string,
  method: "GET" | "POST" = "GET",
  headers: Record<string, string> = {},
): { status: number; location: string | null; body: string } {
  const script = `fetch(process.argv[1], { method: process.argv[2], headers: JSON.parse(process.argv[3]), redirect: "manual" })
    .then(async (r) => console.log(JSON.stringify({ status: r.status, location: r.headers.get("location"), body: await r.text() })))
    .catch((e) => { console.error(String(e)); process.exit(1); });`;
  const container = process.env.SETUP_E2E_FIXTURES_CONTAINER || "sonst-setup-e2e-fixtures-1";
  const out = execFileSync("docker", ["exec", container, "node", "-e", script, url, method, JSON.stringify(headers)], {
    encoding: "utf8",
    maxBuffer: 16 * 1024 * 1024,
  });
  return JSON.parse(out) as { status: number; location: string | null; body: string };
}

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

/** D-56: the Finish step, the finished screen and the notice at 1440×900 (viewport, dark), for the side-by-side check. */
const finishShots = process.env.FINISH_SHOTS_DIR ?? path.resolve(__dirname, "../../artifacts/finish-early");
async function shot(page: Page, name: string) {
  await page.screenshot({ path: path.join(finishShots, `${name}.png`) });
}

/** The same screen in both languages for the help pages; a reload lands on the step the server's state gives. */
async function helpShots(page: Page, name: string) {
  if (!process.env.HELP_SCREENSHOTS) return;
  await page.setViewportSize(HELP);
  for (const locale of ["nl", "en"]) {
    await page.goto(`/${locale}/setup`);
    await expect(wizard(page)).toBeVisible();
    // The sky behind the card fades in: without the pause the first picture of a pair comes out dimmer than the second.
    await page.waitForTimeout(1500);
    await page.screenshot({ path: help(locale, name) });
  }
  await page.setViewportSize(DESKTOP);
}

test("first run: every page leads to setup, the setup runs to the end, the new administrator signs in, and setup is gone", async ({
  page,
}) => {
  test.setTimeout(900_000);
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
    { Origin: "http://localhost:5173" }, // setup-origin-v2: another program's page on this computer
    { "Sec-Fetch-Site": "cross-site" },
    { "Sec-Fetch-Site": "same-site" },
  ];
  for (const headers of hostile) {
    expect((await api.post("/api/setup/start", { headers, data: { sources: ["musicbrainz"] } })).status()).toBe(404);
    expect((await api.post("/api/setup/finish", { headers, data: {} })).status()).toBe(404);
  }
  expect((await api.post("/api/setup/unknown", { data: {} })).status()).toBe(404);

  // S-M1 (setup-access-v3): a request passed on by a proxy, tunnel or CDN on this computer comes from loopback too — refused, and told why.
  for (const header of ["X-Forwarded-For", "Forwarded", "X-Forwarded-Host", "X-Forwarded-Proto", "X-Real-IP", "Via", "CF-Connecting-IP"]) {
    expect((await api.get("/api/setup/progress", { headers: { [header]: "203.0.113.7" } })).status(), header).toBe(404);
  }
  const tunnelled = await api.get("/en/setup", { headers: { Via: "1.1 tunnel" } });
  expect(tunnelled.status()).toBe(200);
  expect(await tunnelled.text()).toContain('data-testid="setup-forwarded"');
  expect(await tunnelled.text()).not.toContain('data-testid="setup-wizard"');

  // Another machine (here: another container on the stack's network, so not the host gateway): told that setup is under way and where
  // to finish it; the setup calls are 404s; every page leads to /setup on the name the visitor used.
  const remote = fromStack("http://web:3000/en/setup");
  expect(remote.status).toBe(200);
  expect(remote.body).toContain('data-testid="setup-remote"');
  expect(remote.body).not.toContain('data-testid="setup-wizard"');
  expect(fromStack("http://web:3000/api/setup/progress").status).toBe(404);
  expect(fromStack("http://web:3000/api/setup/finish", "POST").status).toBe(404);
  const led = fromStack("http://web:3000/en/artist/c8f5272e-8a94-4807-9099-70181e92fc46");
  expect([led.status, led.location]).toEqual([307, "/setup"]);

  // The same web image published beyond this computer, and behind a declared reverse proxy: setup is closed for everyone, and says why.
  const exposed = fromStack("http://web-exposed:3000/en/setup");
  expect(exposed.body).toContain('data-testid="setup-exposed"');
  expect(fromStack("http://web-exposed:3000/api/setup/progress").status).toBe(404);
  const proxied = fromStack("http://web-proxied:3000/en/setup", "GET", { "X-Forwarded-For": "127.0.0.1" });
  expect(proxied.body).toContain('data-testid="setup-proxy"');
  expect(fromStack("http://web-proxied:3000/api/setup/progress", "GET", { "X-Forwarded-For": "127.0.0.1" }).status).toBe(404);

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
  // D-56: the Discogs download is held back (one byte a second), so that setup is finished while it still runs.
  expect(fromStack("http://127.0.0.1:8080/control/hold", "POST").status).toBe(204);
  await page.getByTestId("setup-start").click();

  // Import: download and import MusicBrainz, then Discogs, then maintenance; progress survives a reload.
  await atStep(page, "import");
  await expect(page.getByTestId("setup-job")).toHaveCount(5);
  // What the import reports while it runs, sampled next to the screen's own polling: every step it was seen in, and whether that step
  // had a total (a percentage) or not (the moving band).
  const seen = new Map<string, boolean>();
  let watching = true;
  const watch = (async () => {
    while (watching) {
      const answer = await api.get("/api/setup/progress").catch(() => null);
      if (answer?.status() === 200) {
        const body = (await answer.json()) as {
          chain: { kind: string; state: string; step?: string | null; bytesTotal?: number | string | null }[];
        };
        for (const job of body.chain) {
          if (job.state === "running" && job.step) seen.set(`${job.kind} ${job.step}`, Number(job.bytesTotal ?? 0) > 0);
        }
      }
      await new Promise((resolve) => setTimeout(resolve, 500));
    }
  })();
  await photograph(page, "04-import");
  await page.reload();
  await atStep(page, "import");
  const jobs = page.getByTestId("setup-job");
  // MusicBrainz is in; the Discogs download runs on, with a bar that moves.
  await expect(jobs.nth(1)).toHaveAttribute("data-state", "succeeded", { timeout: 300_000 });
  await expect(jobs.nth(2)).toHaveAttribute("data-state", "running", { timeout: 60_000 });
  await expect(jobs.nth(2).getByTestId("setup-job-bar")).toBeVisible({ timeout: 60_000 });
  await expect(jobs.nth(2)).toContainText("Download Discogs · Downloading");
  watching = false;
  await watch;
  // The set-based stages of an import have no total: the screen shows the moving band with the step in words (unit-tested); here: no
  // such stage ever reported one, and every step the worker reported has words.
  const imports = [...seen].filter(([step]) => step.startsWith("import "));
  test.info().annotations.push({ type: "steps seen", description: [...seen].map(([s, total]) => `${s}${total ? " (%)" : ""}`).join(", ") });
  for (const [step, total] of imports) {
    if (step !== "import import:stage") expect(total, step).toBe(false);
  }
  await expect(page.getByTestId("setup-import-done")).toHaveCount(0);
  await expect(page.getByTestId("setup-import-next")).toHaveText("Continue while it imports");
  await expect(page.getByTestId("setup-log")).toBeVisible();
  await expectNoSeriousA11yViolations(page);
  await photograph(page, "04-import-running");
  await helpShots(page, "setup-import");
  await page.goto("/en/setup");
  await atStep(page, "import");

  // Keys (D-57): explained, nothing to fill in — the installation has no AI key; every user enters their own.
  await page.getByTestId("setup-import-next").click();
  await atStep(page, "keys");
  await expect(page.getByTestId("setup-keys-explained")).toContainText("Every user enters their own AI key");
  await expect(page.getByTestId("setup-keys-explained")).toContainText("Without an own key a user gets no new story");
  await expect(page.locator('#main input[type="password"]')).toHaveCount(0);
  await expectNoSeriousA11yViolations(page);
  await photograph(page, "05-keys");
  await expect(page.getByTestId("setup-keys-next")).toHaveText("Next");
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

  // Finish (D-56, rule setup-finish-v2): MusicBrainz is in and the administrator exists, so setup can be finished while the Discogs
  // download still runs. The step shows both groups with the same rows as the import step.
  await page.getByTestId("setup-admin-next").click();
  await atStep(page, "done");
  const needed = page.getByTestId("finish-needed");
  const background = page.getByTestId("finish-background");
  await expect(needed.locator('[data-testid="setup-job"][data-state="succeeded"]')).toHaveCount(2);
  await expect(needed.getByTestId("finish-admin")).toHaveAttribute("data-state", "done");
  await expect(background.getByTestId("setup-job")).toHaveCount(3);
  await expect(background.locator('[data-testid="setup-job"][data-state="running"]').getByTestId("setup-job-bar")).toBeVisible();
  await expect(background).toContainText("You can use Sonstellation meanwhile");
  await expect(page.getByTestId("setup-missing")).toHaveCount(0);
  await expect(page.getByTestId("setup-ready")).toHaveText("You can finish now. What still runs goes on in the background.");
  await expect(page.getByTestId("setup-finish")).toBeEnabled();
  await expectNoSeriousA11yViolations(page);
  await photograph(page, "07-finish");
  await shot(page, "finish-step-en");

  // The same step in Dutch, in a second tab that stays open over the finish.
  const dutch = await page.context().newPage();
  await dutch.setViewportSize(DESKTOP);
  await dutch.goto("/nl/setup");
  await atStep(dutch, "done");
  await expect(dutch.getByTestId("finish-background")).toContainText("Gaat op de achtergrond verder");
  await expect(dutch.getByTestId("finish-background").getByTestId("setup-job-bar")).toBeVisible();
  await expectNoSeriousA11yViolations(dutch);
  await shot(dutch, "finish-step-nl");

  await page.getByTestId("setup-finish").click();
  await expect(page.getByTestId("setup-finished")).toBeVisible();
  await expect(page.getByTestId("setup-finished-background")).toContainText(
    "Still being added in the background: credits from Discogs. You can explore already; artist pages and routes get richer when it is done. The progress is on the admin screen, under Source data.",
  );
  await expectNoSeriousA11yViolations(page);
  await photograph(page, "08-finished");
  await shot(page, "finished-en");
  // The other tab finds setup closed at its next poll and says the same.
  await expect(dutch.getByTestId("setup-finished-background")).toContainText(
    "Op de achtergrond wordt nog toegevoegd: credits van Discogs.",
    {
      timeout: 15_000,
    },
  );
  await expectNoSeriousA11yViolations(dutch);
  await shot(dutch, "finished-nl");
  await dutch.close();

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
  // S-L4: setup left its trail in the change log, as actor setup, without the address.
  await expect(page.getByText("First administrator requested in setup")).toBeVisible();
  await expect(page.getByText("Setup finished", { exact: false })).toBeVisible();

  // D-60 (ADR 0021): setup's administrator is on the user list as Administrator — the list gives every right, no Keycloak role does.
  const me = (await (await api.get("/api/account")).json()) as { role: string; rights: string[] };
  expect(me).toMatchObject({ signedIn: true, hasAccess: true, role: "administrator" });
  expect([...me.rights].sort()).toEqual(
    ["change-settings", "handle-deleted-accounts", "manage-users", "run-data-updates", "run-maintenance", "see-audit", "use-app"].sort(),
  );
  await expect(page.getByTestId("account-users").first()).toBeVisible();
  await expect(page.getByTestId("users-link")).toBeVisible();

  // D-56: the app is open while Discogs is still imported. The administrator sees the running job on the "Source data" card, and the
  // notice with a link to it.
  const card = page.getByTestId("source-data");
  await expect(card.getByTestId("source-data-chain")).toHaveAttribute("data-state", "running");
  const running = card.locator('li[data-job-state="running"]');
  await expect(running).toContainText("Download · Discogs");
  await expect(running.locator("progress")).toBeVisible();
  const notice = page.getByTestId("additions-notice");
  await expect(notice).toHaveAttribute("data-sources", "discogs");
  await expect(notice.getByTestId("additions-admin-link")).toHaveAttribute("href", "/en/admin#source-data");

  // A visitor who is not signed in meets the sign-in wall (D-58): the sign-in screen without the notice, and the read behind the
  // notice is closed like every other.
  const stranger = await page.context().browser()!.newContext({ colorScheme: "dark", reducedMotion: "reduce", viewport: DESKTOP });
  const outside = await stranger.newPage();
  expect((await outside.request.get("/api/additions")).status()).toBe(401);
  expect((await outside.request.get("/api/search?q=Xenuphobe")).status()).toBe(401);
  await outside.goto("/en/ask");
  await expect(outside).toHaveURL(/\/en\?returnTo=%2Fen%2Fask$/);
  await expect(outside.getByTestId("sign-in-screen")).toBeVisible();
  // The notice's status region is part of every page (so that its appearing moves nothing); without a session it stays empty.
  await expect(outside.getByTestId("additions-notice")).not.toHaveAttribute("data-sources", /./);
  await expect(outside.getByTestId("additions-dismiss")).toHaveCount(0);
  await expectNoSeriousA11yViolations(outside);
  if (process.env.HELP_SCREENSHOTS) {
    await outside.setViewportSize(HELP);
    for (const locale of ["nl", "en"]) await signInScreenShot(outside, locale);
  }
  await stranger.close();

  // D-60 on a fresh installation: "Users and rights" lists setup's administrator and nobody else, and an invitation completes — the
  // realm file brought the lasting client `sonstellation-invitations`, and the worker makes the account in its control lane while the
  // Discogs download holds its data lane. The temporary password is on the page once; nothing is mailed.
  const users = await page.context().newPage();
  await users.setViewportSize(DESKTOP);
  await users.goto("/en/admin/users");
  await expect(users.getByTestId("account").first()).toHaveAttribute("data-state", "signedIn", { timeout: 15_000 });
  const row = (address: string) => users.getByTestId("user-row").filter({ hasText: address });
  await expect(users.getByTestId("user-row")).toHaveCount(1);
  await expect(row(ADMIN.email).getByTestId("user-status")).toHaveAttribute("data-value", "active");
  await expect(row(ADMIN.email).getByTestId("user-role")).toHaveValue("administrator");
  await expect(row(ADMIN.email).getByTestId("user-you")).toBeVisible();
  // Rule access-guard-v1: the only administrator cannot be disabled, removed or given another role — by anybody, themselves included.
  await expect(row(ADMIN.email).getByTestId("user-role")).toBeDisabled();
  await expect(users.getByTestId("rights-matrix")).toBeVisible();
  await expectNoSeriousA11yViolations(users);
  await users.getByTestId("invite-email").fill(GUEST.email);
  await users.getByTestId("invite-role").selectOption("user");
  await users.getByTestId("invite-submit").click();
  await expect(users.getByTestId("invite-status")).toHaveAttribute("data-status", "invited", { timeout: 15_000 });
  const temporary = ((await users.getByTestId("temporary-password").textContent()) ?? "").trim();
  expect(temporary.length).toBeGreaterThanOrEqual(12);
  expect(users.url()).not.toContain(encodeURIComponent(temporary));
  await expect(row(GUEST.email).getByTestId("user-status")).toHaveAttribute("data-value", "invited", { timeout: 15_000 });
  await expect
    .poll(
      async () => {
        await users.reload();
        return row(GUEST.email).getByTestId("user-account").getAttribute("data-value");
      },
      { timeout: 90_000, intervals: [2_000] },
    )
    .toBe("created");
  // A reload never shows the temporary password again.
  await expect(users.getByTestId("temporary-password")).toHaveCount(0);
  expect(await users.content()).not.toContain(temporary);

  // The invited person's first sign-in: Keycloak forces a password of their own, and the user list lets them in as User — the app, no
  // administration. The notice is there for them too, without the link to the administrator's card.
  const invited = await page.context().browser()!.newContext({ colorScheme: "dark", reducedMotion: "reduce", viewport: DESKTOP });
  const guest = await invited.newPage();
  await guest.goto("/en/me/maps");
  await expect(guest).toHaveURL(/\/en\?returnTo=%2Fen%2Fme%2Fmaps$/);
  await guest.getByTestId("sign-in").click();
  await guest.waitForURL(/\/realms\/sonstellation\/protocol\/openid-connect\/auth/);
  await guest.locator("#username").fill(GUEST.email);
  await guest.locator("#password").fill(temporary);
  await guest.locator("#kc-login").click();
  await expect(guest.locator("#password-new")).toBeVisible({ timeout: 30_000 });
  await guest.locator("#password-new").fill(GUEST.password);
  await guest.locator("#password-confirm").fill(GUEST.password);
  await guest
    .locator("form", { has: guest.locator("#password-new") })
    .locator('button[type="submit"], input[type="submit"]')
    .first()
    .click();
  await guest.waitForURL((url) => url.pathname === "/en/me/maps", { timeout: 30_000 });
  await expect(guest.getByTestId("account").first()).toHaveAttribute("data-state", "signedIn", { timeout: 15_000 });
  await expect(guest.getByTestId("no-access")).toHaveCount(0);
  expect(await (await guest.request.get("/api/account")).json()).toMatchObject({
    signedIn: true,
    hasAccess: true,
    role: "user",
    rights: ["use-app"],
  });
  await expect(guest.getByTestId("account-admin")).toHaveCount(0);
  await expect(guest.getByTestId("account-users")).toHaveCount(0);
  await guest.goto("/en/admin/users");
  await expect(guest.getByTestId("forbidden")).toBeVisible({ timeout: 15_000 });
  await expect(guest.getByTestId("invite")).toHaveCount(0);
  await guest.goto("/en");
  await expect(guest.getByTestId("additions-notice")).toHaveAttribute("data-sources", "discogs", { timeout: 15_000 });
  await expect(guest.getByTestId("additions-admin-link")).toHaveCount(0);
  await expectNoSeriousA11yViolations(guest);
  if (process.env.HELP_SCREENSHOTS) {
    // "AI and your key" as a new user finds it: no key yet.
    await guest.setViewportSize(HELP);
    await guest.getByTestId("additions-dismiss").click();
    for (const locale of ["nl", "en"]) await ownKeyShot(guest, locale);
  }
  await invited.close();
  await users.reload();
  await expect(row(GUEST.email).getByTestId("user-status")).toHaveAttribute("data-value", "active");
  await expect(row(GUEST.email).getByTestId("user-role")).toHaveValue("user");
  await users.close();

  // Signed in, on the pages of the app: the same notice in words, in both languages — and the read behind it gives source names and
  // nothing else. A second window of the administrator's session, so the administrator's page stays open.
  const visitor = await page
    .context()
    .browser()!
    .newContext({ colorScheme: "dark", reducedMotion: "reduce", viewport: DESKTOP, storageState: await page.context().storageState() });
  const anon = await visitor.newPage();
  expect(await (await anon.request.get("/api/additions")).json()).toEqual({ sources: ["discogs"] });
  const artist = ((await (await anon.request.get("/api/search?q=Xenuphobe")).json()) as { hits: { mbid: string }[] }).hits[0]!.mbid;
  const anonNotice = anon.getByTestId("additions-notice");
  for (const [locale, text] of [
    ["en", "Still adding data: credits from Discogs. You can explore already; artist pages and routes get richer when it is done."],
    [
      "nl",
      "Er worden nog gegevens toegevoegd: credits van Discogs. Je kunt al verkennen; artiestpagina’s en routes worden rijker zodra het klaar is.",
    ],
  ] as const) {
    await anon.goto(`/${locale}`);
    await expect(anonNotice).toContainText(text);
    await expect(anonNotice).toBeInViewport();
    await expect(anon.getByRole("combobox").first()).toBeVisible();
    await expectNoSeriousA11yViolations(anon);
    await shot(anon, `notice-landing-${locale}`);
    await anon.goto(`/${locale}/artist/${artist}`);
    await expect(anonNotice).toContainText(text);
    await expect(anon.getByRole("heading", { level: 1 })).toBeVisible();
    await expectNoSeriousA11yViolations(anon);
    await shot(anon, `notice-artist-${locale}`);
  }
  // On a phone it sits under the one-row header and makes nothing scroll sideways.
  await anon.setViewportSize(PHONE);
  await anon.goto("/en");
  await expect(anonNotice).toBeInViewport();
  expect(await anon.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(PHONE.width);
  await expectNoSeriousA11yViolations(anon);
  await shot(anon, "notice-landing-phone-en");
  // Closed for this browser session: gone here and on the next page.
  await anon.getByTestId("additions-dismiss").click();
  await expect(anonNotice).not.toHaveAttribute("data-sources", /./);
  await anon.goto(`/en/artist/${artist}`);
  await expect(anon.getByRole("heading", { level: 1 })).toBeVisible();
  await expect(anonNotice).not.toHaveAttribute("data-sources", /./);
  await visitor.close();

  // The download is let go: Discogs is imported, and the notice on the page the administrator still has open goes away by itself.
  await expect(notice).toHaveAttribute("data-sources", "discogs");
  expect(fromStack("http://127.0.0.1:8080/control/release", "POST").status).toBe(204);
  await expect(notice).not.toHaveAttribute("data-sources", /./, { timeout: 300_000 });
  expect(await (await api.get("/api/additions")).json()).toEqual({ sources: [] });
  await expect(async () => {
    await page.reload();
    await expect(card.getByTestId("source-data-chain")).toHaveAttribute("data-state", "succeeded", { timeout: 5000 });
  }).toPass({ timeout: 300_000 });
  await expect(card.locator('li[data-job-state="succeeded"]')).toHaveCount(5);
  await expect(notice).not.toHaveAttribute("data-sources", /./);

  // D-53 on a fresh installation: "Check now" — the worker asks the sources for their newest release, and what is installed is it.
  await page.getByTestId("check-now").click();
  await expect(page.getByTestId("check-status")).toHaveText("Check started.", { timeout: 15_000 });
  await expect(async () => {
    await page.reload();
    await expect(page.getByTestId("update-check-times")).toContainText("Last check", { timeout: 5000 });
  }).toPass({ timeout: 120_000 });
  for (const source of ["musicbrainz", "discogs"]) {
    await expect(page.getByTestId(`source-${source}`), source).toHaveAttribute("data-advice", "up_to_date");
    await expect(page.getByTestId(`check-error-${source}`), source).toHaveCount(0);
  }

  // S-M2 / C-M1: the setup client still signs in to Keycloak, but may no longer touch the realm's users (403).
  const keycloak = process.env.SETUP_E2E_KEYCLOAK_URL || "http://localhost:18081";
  const token = await fetch(`${keycloak}/realms/sonstellation/protocol/openid-connect/token`, {
    method: "POST",
    body: new URLSearchParams({
      grant_type: "client_credentials",
      client_id: "sonstellation-setup",
      client_secret: envValue("SONSTELLATION_SETUP_CLIENT_SECRET"),
    }),
  });
  expect(token.status).toBe(200);
  const { access_token: accessToken } = (await token.json()) as { access_token: string };
  const realmUsers = await fetch(`${keycloak}/admin/realms/sonstellation/users?max=1`, {
    headers: { Authorization: `Bearer ${accessToken}` },
  });
  expect(realmUsers.status).toBe(403);

  // Setup is gone: the page and every setup call are 404s, and the app's pages open as usual for the signed-in administrator.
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

  // The help's pictures of the administrator's screens, on an installation whose worker has run: the settings, the Source data and
  // Database cards (the fixture releases; sizes and free space are those of the stack's own volumes) and "Users and rights". The two
  // addresses of this run are shown as neutral example ones.
  if (process.env.HELP_SCREENSHOTS) {
    await page.setViewportSize(HELP);
    for (const locale of ["nl", "en"]) {
      await adminShots(page, locale, ADMIN.email);
      await usersShot(page, locale, { [ADMIN.email]: "admin@example.org", [GUEST.email]: "robin@example.org" });
    }
  }
});
