// Slice 3.10 journey: FR-097 — export a map, edit the vault "in Obsidian", upload it: a vault-only edit is saved, a note changed in both
// places is a conflict the visitor resolves, other files are reported; en + axe. Needs the local Keycloak (skipped without it, D-34).
import { expect, test, type Download, type Page } from "@playwright/test";
import { artistUrl, expectNoSeriousA11yViolations } from "./fixtures";
import { bytes, unzip, zip } from "./zip";

const USER = { username: process.env.E2E_USER_USERNAME ?? "e2e-user@example.invalid", password: process.env.E2E_USER_PASSWORD };
const port = Number(process.env.E2E_PORT ?? 3100);
// Artists no other personal spec writes to, so parallel workers never share a note.
const SABBATH = "5182c1d9-c7d2-4dad-afa0-ccfeada921a8";
const OZZY = "8aa5b65a-5b3c-4029-92bf-47a544356934";
const START = "<!-- sonstellation:note -->";
const END = "<!-- /sonstellation:note -->";

test.skip(
  !USER.password || !process.env.AUTH_SECRET || !process.env.AUTH_KEYCLOAK_ISSUER || !process.env.AUTH_KEYCLOAK_ID,
  "needs the local Keycloak and the AUTH_* / E2E_* values from .env",
);
test.use({ baseURL: `http://localhost:${port}` });

async function signIn(page: Page, url: string) {
  await page.goto(url);
  await page.getByTestId("account-sign-in").click();
  await page.waitForURL(/\/realms\/sonstellation\/protocol\/openid-connect\/auth/);
  await page.locator("#username").fill(USER.username);
  await page.locator("#password").fill(USER.password!);
  await page.locator("#kc-login").click();
  await page.waitForURL((u) => u.pathname === new URL(url, "http://x").pathname);
  await expect(page.getByTestId("account")).toHaveAttribute("data-state", "signedIn", { timeout: 15_000 });
}

/** The visitor's note through the BFF: [body, version] or null. */
async function note(page: Page, artist: string): Promise<[string, number] | null> {
  return page.evaluate(async (a) => {
    const r = await fetch(`/api/me/notes/artist/${a}`);
    if (r.status !== 200) return null;
    const n = (await r.json()) as { body: string; version: number };
    return [n.body, n.version] as [string, number];
  }, artist);
}

async function putNote(page: Page, artist: string, body: string, version: number | null) {
  const status = await page.evaluate(
    async ([a, b, v]) =>
      (
        await fetch(`/api/me/notes/artist/${a}`, {
          method: "PUT",
          headers: { "Content-Type": "application/json" },
          body: JSON.stringify({ body: b, version: v }),
        })
      ).status,
    [artist, body, version] as const,
  );
  expect(status).toBe(200);
}

async function removeNote(page: Page, artist: string) {
  const current = await note(page, artist);
  if (current)
    await page.evaluate(async ([a, v]) => fetch(`/api/me/notes/artist/${a}?version=${v}`, { method: "DELETE" }), [
      artist,
      current[1],
    ] as const);
}

function withNote(file: string, text: string): string {
  const start = file.indexOf(START) + START.length;
  return `${file.slice(0, start)}\n${text}\n${file.slice(file.indexOf(END))}`;
}

test("an edited vault brings notes back: vault-only edits saved, conflicts chosen, other files reported (FR-097)", async ({ page }) => {
  test.setTimeout(60_000);
  await signIn(page, artistUrl(SABBATH));
  await removeNote(page, SABBATH);
  await removeNote(page, OZZY);
  await putNote(page, SABBATH, "Paranoid on repeat.", null);

  const add = page.getByTestId("add-to-map");
  await add.locator("summary").click();
  await add.getByRole("combobox", { name: "Map" }).selectOption({ label: "A new map…" });
  const name = `Round trip ${Date.now()}`;
  await add.getByLabel("Name of the new map").fill(name);
  await add.getByRole("button", { name: "Add" }).click();
  // The map exists only once the request is answered; navigating earlier can cancel it (seen under the full suite, slice 3.11).
  await expect(add.getByTestId("add-to-map-status").getByRole("link")).toBeVisible();
  await page.goto(artistUrl(OZZY));
  await add.locator("summary").click();
  await add.getByRole("combobox", { name: "Map" }).selectOption({ label: `${name} (1)` });
  await add.getByRole("button", { name: "Add" }).click();
  await add.getByTestId("add-to-map-status").getByRole("link").click();
  await expect(page.getByTestId("map-artists").locator(":scope > li")).toHaveCount(2);

  const form = page.getByTestId("vault-export");
  const waiting: Promise<Download> = page.waitForEvent("download");
  await form.getByRole("button").click();
  const vault = unzip(await bytes(await waiting));

  // Meanwhile in Sonstellation the Black Sabbath note changes; in "Obsidian" both notes are edited and a stray file is added.
  await putNote(page, SABBATH, "Paranoid on repeat. Master of Reality too.", 1);
  const edited = new Map<string, string>();
  for (const [path, text] of vault) {
    edited.set(
      path,
      text.includes(`mbid: "${SABBATH}"`)
        ? withNote(text, "Paranoid, written in Obsidian.")
        : text.includes(`mbid: "${OZZY}"`)
          ? withNote(text, "Blizzard of Ozz.")
          : text,
    );
  }
  edited.set("attachments/cover.txt", "not a note");

  // The export was a form post that ended in a download; under the full suite the page then sometimes never finished hydrating (4.0
  // integration: the account menu stayed "loading" for 15 s). A fresh load of the map page is what a visitor sees after a download anyway.
  await page.reload();
  // The import button only works once the page has hydrated (the account menu leaves "loading" then).
  await expect(page.getByTestId("account")).toHaveAttribute("data-state", "signedIn", { timeout: 15_000 });
  const importer = page.getByTestId("vault-import");
  await importer.locator('input[type="file"]').setInputFiles({ name: "vault.zip", mimeType: "application/zip", buffer: zip(edited) });
  await importer.getByRole("button", { name: "Import notes" }).click();
  // Upload and three-way decisions; under the full parallel suite this can pass 5 s (4.0b).
  await expect(importer.getByTestId("vault-import-status")).toHaveAttribute("data-state", "done", { timeout: 15_000 });
  await expect(importer.getByTestId("vault-import-summary")).toContainText("1 note updated · 1 conflict");
  await expect(importer.getByTestId("vault-import-applied")).toContainText("ozzy-osbourne");
  expect(await note(page, OZZY)).toEqual(["Blizzard of Ozz.", 1]);

  const conflict = importer.getByTestId("vault-import-conflict");
  await expect(conflict.getByTestId("conflict-vault")).toHaveText("Paranoid, written in Obsidian.");
  await expect(conflict.getByTestId("conflict-current")).toHaveText("Paranoid on repeat. Master of Reality too.");
  await importer.locator("details summary").click();
  await expect(importer.getByTestId("vault-import-skipped")).toContainText("attachments/cover.txt");
  await expectNoSeriousA11yViolations(page);

  await conflict.getByRole("button", { name: "Keep the vault’s version" }).click();
  await expect(conflict.getByTestId("conflict-choice")).toHaveAttribute("data-choice", "vault");
  expect(await note(page, SABBATH)).toEqual(["Paranoid, written in Obsidian.", 3]);
});

test("a file that is no ZIP is refused with an explanation, in Dutch too (FR-097, D-06)", async ({ page }) => {
  await signIn(page, artistUrl(SABBATH));
  await page.goto("/nl/me/maps");
  const first = page.locator('a[href*="/nl/map/"]').first();
  test.skip((await first.count()) === 0, "needs a map of this user (the journey above makes one)");
  await first.click();
  const importer = page.getByTestId("vault-import");
  await importer
    .locator('input[type="file"]')
    .setInputFiles({ name: "notes.zip", mimeType: "application/zip", buffer: Buffer.from("hello") });
  await importer.getByRole("button", { name: "Notities importeren" }).click();
  await expect(importer.getByTestId("vault-import-status")).toContainText("Dat bestand is geen ZIP.");
  await expectNoSeriousA11yViolations(page);
});
