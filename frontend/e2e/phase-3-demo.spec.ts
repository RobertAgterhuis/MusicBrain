// Phase 3 gate demo (brief §8, plan slice 3.11): build a map, add notes and a personal link, export it as an Obsidian vault whose
// wikilinks all resolve, share it read-only, and bring an edit made "in Obsidian" back. Runs on the full local dump with the local Keycloak
// (D-11, D-34). FR-090, FR-091, FR-092, FR-093, FR-096, FR-097, D-41, NFR-02.
// PHASE3_VAULT_OUT=<file.zip> keeps the exported vault for opening in Obsidian; PHASE3_TIMINGS_OUT=<file.json> writes the timings measured
// through the web tier (local indication for the gate report, not an SLO run).
import { writeFileSync } from "node:fs";
import { expect, test, type Page } from "@playwright/test";
import { artistUrl, expectNoSeriousA11yViolations } from "./fixtures";
import { bytes, unzip, zip } from "./zip";

const USER = { username: process.env.E2E_USER_USERNAME ?? "e2e-user@example.invalid", password: process.env.E2E_USER_PASSWORD };
const port = Number(process.env.E2E_PORT ?? 3100);
// Ronnie James Dio and three of his groups; no other spec writes to these artists.
const RJD = "fc4953aa-6bf4-4f1f-8e47-5ac79ca428e2";
const ELF = "57e0e9f3-24b5-46a6-be00-be793ca26e21";
const RAINBOW = "e3cb4543-210f-499a-b0d1-3882c312dfb9";
const DIO = "c55193fb-f5d2-4839-a263-4c044fca1456";
const ARTISTS = [RJD, ELF, RAINBOW, DIO];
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

/** No notes or personal links on the demo artists (an aborted earlier run may have left some). */
async function clean(page: Page) {
  await page.evaluate(async (artists) => {
    for (const a of artists) {
      const note = await fetch(`/api/me/notes/artist/${a}`);
      if (note.status === 200) {
        const { version } = (await note.json()) as { version: number };
        await fetch(`/api/me/notes/artist/${a}?version=${version}`, { method: "DELETE" });
      }
      const links = (await (await fetch(`/api/me/links?artist=${a}`)).json()) as { id: string }[];
      for (const l of links) await fetch(`/api/me/links/${l.id}`, { method: "DELETE" });
    }
  }, ARTISTS);
}

async function writeNote(page: Page, artist: string, text: string) {
  await page.goto(artistUrl(artist));
  const editor = page.locator('[data-testid="note-editor"][data-kind="artist"]');
  await editor.locator("summary").click();
  await editor.getByRole("textbox").fill(text);
  await editor.getByRole("button", { name: "Save note" }).click();
  await expect(editor.getByTestId("note-status")).toHaveAttribute("data-status", "saved");
}

async function addToMap(page: Page, artist: string, map: string, size: number) {
  await page.goto(artistUrl(artist));
  const add = page.getByTestId("add-to-map");
  await add.locator("summary").click();
  if (size === 0) {
    await add.getByRole("combobox", { name: "Map" }).selectOption({ label: "A new map…" });
    await add.getByLabel("Name of the new map").fill(map);
  } else {
    await add.getByRole("combobox", { name: "Map" }).selectOption({ label: `${map} (${size})` });
  }
  await add.getByRole("button", { name: "Add" }).click();
  await expect(add.getByTestId("add-to-map-status").getByRole("link")).toBeVisible();
}

/** Milliseconds per call of a same-origin request through the web tier (BFF → API), sorted. */
async function time(page: Page, url: string, init: { method?: string; form?: Record<string, string> }, runs: number): Promise<number[]> {
  return page.evaluate(
    async ({ url, init, runs }) => {
      const out: number[] = [];
      for (let i = 0; i < runs; i++) {
        const t = performance.now();
        const r = await fetch(url, { method: init.method ?? "GET", body: init.form ? new URLSearchParams(init.form) : undefined });
        await r.arrayBuffer();
        if (!r.ok) throw new Error(`${url}: ${r.status}`);
        out.push(performance.now() - t);
      }
      return out.sort((a, b) => a - b);
    },
    { url, init, runs },
  );
}

const pct = (sorted: number[], p: number) =>
  Math.round(sorted[Math.min(sorted.length - 1, Math.ceil((p / 100) * sorted.length) - 1)] ?? Number.NaN);

test("build a map with notes and a personal link, export it as a vault with working wikilinks, share it, bring an edit back", async ({
  page,
  browser,
}) => {
  test.setTimeout(120_000);
  await signIn(page, artistUrl(RJD));
  await clean(page);

  // Notes on the singer and on Rainbow; a personal link between his first and his last band.
  await writeNote(page, RJD, "Heard *Holy Diver* first, then went back to **Rainbow Rising**.");
  await writeNote(page, RAINBOW, "Stargazer — the long one.");
  const linked = await page.evaluate(
    async ([from, to]) =>
      (
        await fetch("/api/me/links", {
          method: "POST",
          headers: { "Content-Type": "application/json" },
          body: JSON.stringify({ from, to, label: "where it started and where it ended" }),
        })
      ).status,
    [ELF, DIO],
  );
  expect(linked).toBe(201);

  // The map: four artists, the notes and the link on it.
  const name = `Dio ${Date.now()}`;
  for (const [i, a] of ARTISTS.entries()) await addToMap(page, a, name, i);
  await page.getByTestId("add-to-map").getByTestId("add-to-map-status").getByRole("link").click();
  const mapUrl = page.url();
  await expect(page.getByTestId("map-artists").locator(":scope > li")).toHaveCount(4);
  await expect(page.getByTestId("map-personal-links")).toContainText("“where it started and where it ended”");
  await expect(page.getByTestId("map-artists")).toContainText("Stargazer");
  await expectNoSeriousA11yViolations(page);

  // Export: one note per artist, the notes between the markers, every wikilink resolves to a file of the vault.
  const form = page.getByTestId("vault-export");
  await form.getByRole("checkbox").setChecked(true);
  const waiting = page.waitForEvent("download");
  await form.getByRole("button").click();
  const download = await waiting;
  const vaultZip = await bytes(download);
  if (process.env.PHASE3_VAULT_OUT) writeFileSync(process.env.PHASE3_VAULT_OUT, vaultZip);
  const vault = unzip(vaultZip);
  const folder = download.suggestedFilename().replace(/\.zip$/, "");
  const stems = new Set([...vault.keys()].map((k) => k.slice(folder.length + 1, -3)));
  expect(stems.size).toBe(5); // index + four artists
  let wikilinks = 0;
  for (const content of vault.values()) {
    for (const [, target] of content.matchAll(/\[\[([^\]|]+)/g)) {
      expect(stems).toContain(target);
      wikilinks++;
    }
  }
  expect(wikilinks).toBeGreaterThan(8);
  const fileOf = (mbid: string) => [...vault.entries()].find(([, c]) => c.includes(`mbid: "${mbid}"`))!;
  const [rjdPath, rjd] = fileOf(RJD);
  expect(rjd).toContain(`${START}\nHeard *Holy Diver* first, then went back to **Rainbow Rising**.\n${END}`);
  expect(rjd).toMatch(/note_version: 1\nnote_id: "[0-9a-f-]{36}"/);
  expect(rjd).toMatch(/\[\[rainbow--e3cb4543\|Rainbow\]\]/);
  const [, elf] = fileOf(ELF);
  expect(elf).toContain("## Your links");
  expect(elf).toMatch(/\[\[dio--c55193fb\|Dio\]\].*where it started and where it ended/);

  // Shared read-only: a stranger sees the map, the notes and the link, nothing to edit.
  await page.getByRole("button", { name: "Create a read-only link" }).click();
  const shareUrl = await page.getByTestId("share-url").inputValue();
  const strangerContext = await browser.newContext();
  const stranger = await strangerContext.newPage();
  await stranger.goto(new URL(new URL(shareUrl).pathname, `http://localhost:${port}`).toString());
  await expect(stranger.getByTestId("map-personal-links")).toContainText("“where it started and where it ended”");
  await expect(stranger.getByTestId("map-artists")).toContainText("Stargazer");
  await expect(stranger.getByTestId("vault-export")).toHaveCount(0);
  await expectNoSeriousA11yViolations(stranger);
  await strangerContext.close();

  // An edit made in Obsidian comes back; the untouched notes stay as they are.
  const edited = new Map(vault);
  const start = rjd.indexOf(START) + START.length;
  edited.set(rjdPath, `${rjd.slice(0, start)}\nHeard *Holy Diver* first. Edited in Obsidian.\n${rjd.slice(rjd.indexOf(END))}`);
  const importer = page.getByTestId("vault-import");
  await importer.locator('input[type="file"]').setInputFiles({ name: "vault.zip", mimeType: "application/zip", buffer: zip(edited) });
  await importer.getByRole("button", { name: "Import notes" }).click();
  await expect(importer.getByTestId("vault-import-summary")).toContainText("1 note updated");
  await expect(importer.getByTestId("vault-import-conflicts")).toHaveCount(0);
  const saved = await page.evaluate(
    async (a) => (await (await fetch(`/api/me/notes/artist/${a}`)).json()) as { body: string; version: number },
    RJD,
  );
  expect(saved).toMatchObject({ body: "Heard *Holy Diver* first. Edited in Obsidian.", version: 2 });

  // Timings through the web tier (BFF → API → Postgres with RLS), for the gate report.
  await page.goto(mapUrl);
  const mapId = new URL(mapUrl).pathname.split("/").pop()!;
  const timings = {
    measuredAt: new Date().toISOString(),
    runs: 30,
    notesGet: await time(page, `/api/me/notes/artist/${RJD}`, {}, 30),
    mapsList: await time(page, "/api/me/maps", {}, 30),
    obsidianExport: await time(
      page,
      `/api/me/maps/${mapId}/export/obsidian`,
      { method: "POST", form: { locale: "en", reproducible: "on" } },
      30,
    ),
  };
  const summary = Object.fromEntries(
    (["notesGet", "mapsList", "obsidianExport"] as const).map((k) => [k, { p50: pct(timings[k], 50), p95: pct(timings[k], 95) }]),
  );
  console.log(`phase-3 timings (ms): ${JSON.stringify(summary)}`);
  if (process.env.PHASE3_TIMINGS_OUT) writeFileSync(process.env.PHASE3_TIMINGS_OUT, JSON.stringify({ ...timings, summary }, null, 2));

  // Clean up: the map, the notes and the link.
  await page.getByTestId("delete-map").locator("summary").click();
  await page.getByRole("button", { name: "Yes, delete the map" }).click();
  await page.waitForURL("**/en/me/maps");
  await clean(page);
});
