// Slice 3.3 journeys: FR-092 notes on an artist (Markdown, sanitised preview, versions, delete), shown on a shared map (D-41), axe en/nl.
// Runs signed in as e2e-user (fixtures.ts, D-58: without a session an artist page is the sign-in screen — wall.spec.ts); skipped without
// the local Keycloak (CI has none, D-34).
import type { Page } from "@playwright/test";
import { ANONYMOUS, artistUrl, E2E_ORIGIN, expect, expectNoSeriousA11yViolations, openSignedIn, test } from "./fixtures";

const MELVINS = "9ccfbc94-a4f4-42f7-b6f5-d903ab77cccb";

/** The artist's own note editor (the side panel), not the compact ones in the discography. */
const artistNote = (page: Page) => page.locator('[data-testid="note-editor"][data-kind="artist"]');

test("a note is written in Markdown, previewed sanitised, versioned, shown on a shared map and deleted (FR-092)", async ({
  page,
  browser,
}) => {
  // A long journey; under the full parallel suite it can pass 30 s (slice 3.11), alone it takes about 10 s.
  test.setTimeout(60_000);
  await openSignedIn(page, artistUrl(MELVINS));
  const editor = artistNote(page);
  // Start clean: an earlier aborted run may have left a note.
  await editor.locator("summary").click();
  await expect(editor.getByRole("button", { name: "Save note" })).toBeVisible();
  if ((await editor.getAttribute("data-has-note")) === "true") {
    await editor.getByRole("button", { name: "Delete note" }).click();
    await editor.getByRole("button", { name: "Yes, delete the note and its history" }).click();
    await expect(editor.getByTestId("note-status")).toHaveAttribute("data-status", "deleted");
  }

  const text = `Seen **live** in 1994 <script>window.__pwned = 1</script>\n\n[setlist](https://www.setlist.fm/) [bad](javascript:alert(1))`;
  await editor.getByLabel(/Note on Melvins/).fill(text);
  await editor.getByRole("button", { name: "Preview" }).click();
  const preview = editor.getByTestId("note-preview");
  await expect(preview.locator("strong")).toHaveText("live");
  await expect(preview.locator("script")).toHaveCount(0);
  await expect(preview.getByRole("link", { name: "setlist" })).toHaveAttribute("rel", "nofollow noopener noreferrer ugc");
  await expect(preview.getByRole("link", { name: "bad" })).toHaveCount(0);
  await editor.getByRole("button", { name: "Save note" }).click();
  await expect(editor.getByTestId("note-status")).toHaveAttribute("data-status", "saved");
  expect(await page.evaluate(() => (window as { __pwned?: number }).__pwned)).toBeUndefined();
  await expectNoSeriousA11yViolations(page);

  await page.reload();
  await artistNote(page).locator("summary").click();
  await expect(artistNote(page)).toHaveAttribute("data-has-note", "true");
  await artistNote(page)
    .getByLabel(/Note on Melvins/)
    .fill("Seen **live** twice.");
  await artistNote(page).getByRole("button", { name: "Save note" }).click();
  await expect(artistNote(page).getByTestId("note-status")).toHaveAttribute("data-status", "saved");
  const history = artistNote(page).getByTestId("note-history");
  await history.locator("summary").click();
  await expect(history.locator("li")).toHaveCount(2);

  // On a shared map the note is visible to anyone with the link, rendered sanitised.
  const add = page.getByTestId("add-to-map");
  await add.locator("summary").click();
  await add.getByRole("combobox", { name: "Map" }).selectOption({ label: "A new map…" });
  await add.getByLabel("Name of the new map").fill(`Noted ${Date.now()}`);
  await add.getByRole("button", { name: "Add" }).click();
  await add.getByTestId("add-to-map-status").getByRole("link").click();
  await page.waitForURL(/\/en\/map\/[0-9a-f-]{36}$/);
  await expect(page.getByTestId("map-note").locator("strong")).toHaveText("live");
  await page.getByRole("button", { name: "Create a read-only link" }).click();
  const shareUrl = await page.getByTestId("share-url").inputValue();
  const stranger = await (await browser.newContext({ storageState: ANONYMOUS })).newPage();
  await stranger.goto(new URL(new URL(shareUrl).pathname, E2E_ORIGIN).toString());
  await expect(stranger.getByTestId("map-note")).toContainText("Seen live twice.");
  await expectNoSeriousA11yViolations(stranger);
  await page.getByTestId("delete-map").locator("summary").click();
  await page.getByRole("button", { name: "Yes, delete the map" }).click();
  await page.waitForURL("**/en/me/maps");

  await page.goto(artistUrl(MELVINS, "", "nl"));
  const nl = artistNote(page);
  await nl.locator("summary").click();
  await nl.getByRole("button", { name: "Notitie verwijderen" }).click();
  await expectNoSeriousA11yViolations(page);
  await nl.getByRole("button", { name: "Ja, verwijder de notitie en de geschiedenis" }).click();
  await expect(nl.getByTestId("note-status")).toHaveAttribute("data-status", "deleted");
});
