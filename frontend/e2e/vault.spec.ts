// Slice 3.5 journey: FR-096 — download a map as an Obsidian vault and check what is inside (names, frontmatter, note, wikilinks), the
// reproducible variant byte for byte, and axe on the map page in en/nl. Needs the local Keycloak (skipped without it, D-34).
import { inflateRawSync } from "node:zlib";
import { expect, test, type Download, type Page } from "@playwright/test";
import { artistUrl, expectNoSeriousA11yViolations } from "./fixtures";

const USER = { username: process.env.E2E_USER_USERNAME ?? "e2e-user@example.invalid", password: process.env.E2E_USER_PASSWORD };
const port = Number(process.env.E2E_PORT ?? 3100);
// Artists no other personal spec writes to, so parallel workers never share a note.
const DEEP_PURPLE = "79491354-3d83-40e3-9d8e-7592d58d790a";
const GILLAN = "ff2a0e30-aec1-44dd-ae06-dc78877f512d";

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
  await expect(page.getByTestId("account")).toHaveAttribute("data-state", "signedIn");
}

/** The entries of a ZIP (stored or deflated), read from its central directory: enough to check the vault without a dependency. */
function unzip(zip: Buffer): Map<string, string> {
  const end = zip.lastIndexOf(Buffer.from([0x50, 0x4b, 0x05, 0x06]));
  const count = zip.readUInt16LE(end + 10);
  let at = zip.readUInt32LE(end + 16);
  const files = new Map<string, string>();
  for (let i = 0; i < count; i++) {
    const method = zip.readUInt16LE(at + 10);
    const size = zip.readUInt32LE(at + 20);
    const nameLength = zip.readUInt16LE(at + 28);
    const skip = nameLength + zip.readUInt16LE(at + 30) + zip.readUInt16LE(at + 32);
    const name = zip.subarray(at + 46, at + 46 + nameLength).toString("utf8");
    const local = zip.readUInt32LE(at + 42);
    const start = local + 30 + zip.readUInt16LE(local + 26) + zip.readUInt16LE(local + 28);
    const raw = zip.subarray(start, start + size);
    files.set(name, (method === 8 ? inflateRawSync(raw) : raw).toString("utf8"));
    at += 46 + skip;
  }
  return files;
}

async function bytes(download: Download): Promise<Buffer> {
  const chunks: Buffer[] = [];
  for await (const chunk of (await download.createReadStream())!) chunks.push(chunk as Buffer);
  return Buffer.concat(chunks);
}

async function download(page: Page, reproducible: boolean): Promise<Download> {
  const form = page.getByTestId("vault-export");
  await form.getByRole("checkbox").setChecked(reproducible);
  const waiting = page.waitForEvent("download");
  await form.getByRole("button").click();
  return waiting;
}

test("a map downloads as an Obsidian vault with notes, facts and working wikilinks (FR-096)", async ({ page }) => {
  await signIn(page, artistUrl(DEEP_PURPLE));
  const note = `Machine Head, side two ${Date.now()}`;
  const editor = page.locator('[data-testid="note-editor"][data-kind="artist"]');
  await editor.locator("summary").click();
  await editor.getByRole("textbox").fill(note);
  await editor.getByRole("button", { name: "Save note" }).click();
  await expect(editor.getByTestId("note-status")).toHaveAttribute("data-status", "saved");

  const add = page.getByTestId("add-to-map");
  await add.locator("summary").click();
  await add.getByRole("combobox", { name: "Map" }).selectOption({ label: "A new map…" });
  const name = `Vault ${Date.now()}`;
  await add.getByLabel("Name of the new map").fill(name);
  await add.getByRole("button", { name: "Add" }).click();
  await page.goto(artistUrl(GILLAN));
  await add.locator("summary").click();
  await add.getByRole("combobox", { name: "Map" }).selectOption({ label: `${name} (1)` });
  await add.getByRole("button", { name: "Add" }).click();
  await add.getByTestId("add-to-map-status").getByRole("link").click();
  await expect(page.getByTestId("map-artists").locator(":scope > li")).toHaveCount(2);
  await expectNoSeriousA11yViolations(page);

  const first = await download(page, true);
  const folder = `sonstellation-${name.toLowerCase().replace(" ", "-")}`;
  expect(first.suggestedFilename()).toBe(`${folder}.zip`);
  const zip = await bytes(first);
  const files = unzip(zip);
  expect([...files.keys()]).toEqual([`${folder}/index.md`, `${folder}/deep-purple--79491354.md`, `${folder}/ian-gillan--ff2a0e30.md`]);
  const melvins = files.get(`${folder}/deep-purple--79491354.md`)!;
  expect(melvins).toContain(`mbid: "${DEEP_PURPLE}"`);
  expect(melvins).toContain(note);
  expect(melvins).toContain("## Relations");
  expect(melvins).toContain("[[ian-gillan--ff2a0e30|Ian Gillan]]");
  expect(melvins).toContain(`/en/artist/${DEEP_PURPLE}`);
  expect(files.get(`${folder}/index.md`)).toContain("[[deep-purple--79491354|Deep Purple]]");
  expect([...files.values()].join("")).not.toContain("exported_at");
  const stems = new Set([...files.keys()].map((k) => k.slice(folder.length + 1, -3)));
  for (const content of files.values()) {
    for (const [, target] of content.matchAll(/\[\[([^\]|]+)/g)) expect(stems).toContain(target);
  }
  expect(await bytes(await download(page, true))).toEqual(zip);
  expect(unzip(await bytes(await download(page, false))).get(`${folder}/index.md`)).toContain("exported_at:");
  await expect(page.getByTestId("map-name")).toHaveText(name); // the page stays

  await page.goto(page.url().replace("/en/", "/nl/"));
  await expect(page.getByTestId("vault-export").getByRole("button", { name: "Vault downloaden (.zip)" })).toBeVisible();
  const dutch = unzip(await bytes(await download(page, true)));
  expect(dutch.get(`${folder}/deep-purple--79491354.md`)).toContain(`/nl/artist/${DEEP_PURPLE}`);
  await expectNoSeriousA11yViolations(page);

  const mapUrl = page.url();
  await page.goto(`${mapUrl}?export=failed`);
  await expect(page.getByTestId("vault-export-error")).toHaveText("De export is mislukt. Probeer het opnieuw.");

  await page.getByTestId("delete-map").locator("summary").click();
  await page.getByRole("button", { name: "Ja, verwijder de kaart" }).click();
  await page.waitForURL("**/nl/me/maps");
  await page.goto(artistUrl(DEEP_PURPLE));
  await editor.locator("summary").click();
  await editor.getByRole("button", { name: "Delete note" }).click();
  await page.getByRole("button", { name: "Yes, delete the note and its history" }).click();
  await expect(editor.getByTestId("note-status")).toHaveAttribute("data-status", "deleted");
});
