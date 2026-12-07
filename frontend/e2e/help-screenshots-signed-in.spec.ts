// D-55 (kit rule 09 adapted): the help screenshots of the screens the server renders only for a real session — My maps, a map, Your data,
// AI and your notes, and the administrator's settings, source data and database cards. Opt-in: HELP_SCREENSHOTS=1, with the local Keycloak
// and the AUTH_* / E2E_* values from .env (D-34: never in CI). Writes public/help/{locale}/{name}.png like help-screenshots.spec.ts.
// The personal screens use the account the NFR-06 journey empties on every run (e2e-leaver), so the lists hold only what this spec makes;
// it removes that again at the end. Nothing personal appears: example.invalid accounts, the account menu and every name are masked, and
// the stored keys' hints and the change log are masked on the administrator's screen. No job is started and no setting is saved.
import { expect, test, type Page } from "@playwright/test";
import { artistUrl } from "./fixtures";
import { hydrated, SHOT_USE, shot, skyReady } from "./help-shots";

const LEAVER = { username: process.env.E2E_LEAVER_USERNAME ?? "e2e-leaver@example.invalid", password: process.env.E2E_USER_PASSWORD };
const ADMIN = { username: process.env.E2E_ADMIN_USERNAME ?? "e2e-admin@example.invalid", password: process.env.E2E_ADMIN_PASSWORD };
const port = Number(process.env.E2E_PORT ?? 3100);

const MELVINS = "9ccfbc94-a4f4-42f7-b6f5-d903ab77cccb";
const NIRVANA = "5b11f4ce-a62d-471e-81fc-a69a8278c7da";
const SOUNDGARDEN = "153c9281-268f-4cf3-8938-f5a4593e5df4";
const MUDHONEY = "e675295a-1efe-4247-aa3b-53b78d0cdffc";
const SCREAMING_TREES = "bc5e6e42-73ba-44fa-a41e-3379402f0429";
const MARK_LANEGAN = "a9126556-f555-4920-9617-6e013f8228a7";
const ON_THE_MAP = [NIRVANA, SOUNDGARDEN, MUDHONEY, SCREAMING_TREES, MARK_LANEGAN];

test.skip(!process.env.HELP_SCREENSHOTS, "set HELP_SCREENSHOTS=1 to make the help screenshots");
// E2E_BASE_URL points the run at an installation that is already up (as setup.spec.ts): the administrator's cards are best photographed
// where a worker runs (`-g administration`), with that installation's administrator in E2E_ADMIN_USERNAME / E2E_ADMIN_PASSWORD.
const external = process.env.E2E_BASE_URL;
test.skip(
  !LEAVER.password ||
    !ADMIN.password ||
    (!external && (!process.env.AUTH_SECRET || !process.env.AUTH_KEYCLOAK_ISSUER || !process.env.AUTH_KEYCLOAK_ID)),
  "needs the local Keycloak and the AUTH_* / E2E_* values from .env",
);
test.use({ ...SHOT_USE, baseURL: external ?? `http://localhost:${port}` });
test.describe.configure({ mode: "serial" });

async function signIn(page: Page, url: string, who: { username: string; password?: string }) {
  await page.goto(url);
  await page.getByTestId("account-sign-in").click();
  await page.waitForURL(/\/realms\/sonstellation\/protocol\/openid-connect\/auth/);
  await page.locator("#username").fill(who.username);
  await page.locator("#password").fill(who.password!);
  await page.locator("#kc-login").click();
  await page.waitForURL((u) => u.pathname === new URL(url, "http://x").pathname);
  await expect(page.getByTestId("account")).toHaveAttribute("data-state", "signedIn", { timeout: 15_000 });
}

/** A same-origin call from the page, as the app's own buttons make it (the BFF refuses anything else). */
async function call<T>(page: Page, method: string, url: string, body?: unknown): Promise<T> {
  const answer = await page.evaluate(
    async ([m, u, b]) => {
      const response = await fetch(u as string, {
        method: m as string,
        headers: b === undefined ? undefined : { "content-type": "application/json" },
        body: b === undefined ? undefined : JSON.stringify(b),
      });
      return { ok: response.ok, status: response.status, text: await response.text() };
    },
    [method, url, body] as const,
  );
  expect(answer.ok, `${method} ${url} → ${answer.status}`).toBe(true);
  return (answer.text ? JSON.parse(answer.text) : null) as T;
}

for (const locale of ["en", "nl"] as const) {
  test(`Signed-in help screenshots: your maps and your data (${locale})`, async ({ page }) => {
    test.setTimeout(240_000);
    const nl = locale === "nl";
    await signIn(page, artistUrl(MELVINS, "", locale), LEAVER);

    // Left over from an aborted run: start from an empty list, so the shots repeat.
    const before = await call<{ id: string }[]>(page, "GET", "/api/me/maps");
    expect(before, "the e2e-leaver account still has maps: run data.spec.ts (it empties the account) and try again").toHaveLength(0);

    const name = nl ? "Seattle, eind jaren tachtig" : "Seattle, late eighties";
    const { mapId } = await call<{ mapId: string }>(page, "POST", "/api/me/maps", { artist: MELVINS, name });
    for (const artist of ON_THE_MAP) await call(page, "POST", "/api/me/maps", { artist, mapId });
    await call(page, "PUT", `/api/me/notes/artist/${MELVINS}`, {
      body: nl
        ? "Waar het voor mij begon: **Gluey Porch Treatments**. Traag, zwaar, en iedereen in Seattle luisterde mee."
        : "Where it started for me: **Gluey Porch Treatments**. Slow, heavy, and all of Seattle was listening.",
      version: null,
    });
    const link = await call<{ id: string }>(page, "POST", "/api/me/links", {
      from: MELVINS,
      to: MARK_LANEGAN,
      label: nl ? "samen gezien, 2004" : "saw them together, 2004",
    });

    try {
      await page.goto(`/${locale}/me/maps`);
      await hydrated(page);
      await expect(page.getByRole("link", { name })).toBeVisible({ timeout: 15_000 });
      await shot(page, locale, "my-maps");

      await page.goto(`/${locale}/map/${mapId}`);
      await hydrated(page);
      await expect(page.getByTestId("map-name")).toHaveText(name);
      await skyReady(page);
      await shot(page, locale, "map");

      await page.goto(`/${locale}/me/account`);
      await hydrated(page);
      await expect(page.getByTestId("account-export")).toBeVisible();
      await shot(page, locale, "your-data");

      await page.goto(`/${locale}/me/ai`);
      await hydrated(page);
      await expect(page.getByRole("heading", { level: 1 })).toBeVisible();
      await shot(page, locale, "ai-consent");
    } finally {
      await page.goto(artistUrl(MELVINS, "", locale));
      await hydrated(page);
      await call(page, "DELETE", `/api/me/links/${link.id}`);
      const note = await call<{ version: number } | null>(page, "GET", `/api/me/notes/artist/${MELVINS}`);
      if (note) await call(page, "DELETE", `/api/me/notes/artist/${MELVINS}?version=${note.version}`);
      await page.goto(`/${locale}/map/${mapId}`);
      await page.getByTestId("delete-map").locator("summary").click();
      await page.getByTestId("delete-map").getByRole("button").click();
      await page.waitForURL(`**/${locale}/me/maps`);
    }
  });

  test(`Signed-in help screenshots: administration (${locale})`, async ({ page }) => {
    test.setTimeout(120_000);
    await signIn(page, `/${locale}/admin`, ADMIN);
    await hydrated(page);
    // Who is signed in, who changed what, and the hints of the stored keys stay out of the picture.
    const hidden = [
      page.getByTestId("signed-in-as"),
      page.getByTestId("audit"),
      page.getByTestId("settings-last-change"),
      page.locator('[data-testid^="credential-"][data-testid$="-status"]'),
    ];
    await expect(page.getByTestId("settings-form")).toBeVisible();
    await shot(page, locale, "admin-settings", hidden);

    const source = page.getByTestId("source-data");
    await expect(source).toBeVisible({ timeout: 15_000 });
    // "Last run, started by …" names the administrator who pressed the button: the picture shows a neutral address instead.
    await page.evaluate((name) => {
      const walker = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT);
      for (let node = walker.nextNode(); node; node = walker.nextNode()) {
        if (node.nodeValue?.includes(name)) node.nodeValue = node.nodeValue.replaceAll(name, "admin@example.org");
      }
    }, ADMIN.username);
    await source.evaluate((element) => element.scrollIntoView({ block: "start" }));
    await page.evaluate(() => window.scrollBy(0, -88));
    await page.waitForTimeout(300);
    await shot(page, locale, "admin-source-data", hidden);

    const database = page.getByTestId("database");
    await expect(database).toBeVisible({ timeout: 15_000 });
    await database.evaluate((element) => element.scrollIntoView({ block: "start" }));
    await page.evaluate(() => window.scrollBy(0, -88));
    await page.waitForTimeout(300);
    await shot(page, locale, "admin-database", hidden);
  });
}
