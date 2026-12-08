// Slice 3.5 journey: FR-096 — download a map as an Obsidian vault and check what is inside (names, frontmatter, note, wikilinks), the
// reproducible variant byte for byte, and axe on the map page in en/nl. Runs signed in as e2e-user (fixtures.ts, D-58); skipped without the
// local Keycloak (D-34).
import type { Download, Page } from "@playwright/test";
import { artistUrl, expect, expectNoSeriousA11yViolations, openSignedIn, test } from "./fixtures";
import { bytes, unzip } from "./zip";

// Artists no other personal spec writes to, so parallel workers never share a note.
const DEEP_PURPLE = "79491354-3d83-40e3-9d8e-7592d58d790a";
const GILLAN = "ff2a0e30-aec1-44dd-ae06-dc78877f512d";

async function download(page: Page, reproducible: boolean): Promise<Download> {
  const form = page.getByTestId("vault-export");
  await form.getByRole("checkbox").setChecked(reproducible);
  const waiting = page.waitForEvent("download");
  await form.getByRole("button").click();
  return waiting;
}

test("a map downloads as an Obsidian vault with notes, facts and working wikilinks (FR-096)", async ({ page }) => {
  await openSignedIn(page, artistUrl(DEEP_PURPLE));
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
  // The map exists only once the request is answered; navigating earlier can cancel it (seen under the full suite, slice 3.11).
  await expect(add.getByTestId("add-to-map-status").getByRole("link")).toBeVisible();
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
