// D-55 (kit rule 09 adapted): the How-to screenshots, made from the running app in both languages. Opt-in: HELP_SCREENSHOTS=1. Writes
// public/help/{locale}/{name}.png at 1280×800 in the dark theme with reduced motion (the sky stands still, so shots repeat). Runs on the full
// local dump through the API; the AI is never called (the story is the recorded eval answer, as in phase-2-demo.spec.ts) and signed-in parts
// are mocked in the browser (account, note, marks), so no real account, e-mail address or key appears. Screens that the server renders only
// for a real session (My maps, a map, Your data, AI and your notes, the settings) need a Keycloak sign-in and are not made here.
import { readFileSync } from "node:fs";
import path from "node:path";
import { expect, test, type Page } from "@playwright/test";
import { artistUrl, KINGS_X } from "./fixtures";

const BO_DIDDLEY = "bf659d74-0b61-488c-8a7d-594f43bed9e0";
const QOTSA = "7dc8f5bd-9d0b-4087-9f73-dc164950bbd8";
const DEEP_PURPLE = "79491354-3d83-40e3-9d8e-7592d58d790a";
/** Phase 2 demo route without credits: the recorded story belongs to it. */
const WITHOUT_CREDITS = "member_of,side_project,solo_project,collaboration,featured_on,influenced_by,similar_to";
const evals = path.resolve(__dirname, "../../evals/narration");
const out = (locale: string, name: string) => path.resolve(__dirname, `../public/help/${locale}/${name}.png`);

test.skip(!process.env.HELP_SCREENSHOTS, "set HELP_SCREENSHOTS=1 to make the help screenshots");
test.use({ viewport: { width: 1280, height: 800 }, colorScheme: "dark", reducedMotion: "reduce" });
test.describe.configure({ mode: "serial" });

function recordedStory(): string {
  const recording = JSON.parse(
    readFileSync(path.join(evals, "recordings/narration-v2/claude-sonnet-5-5/bo-diddley-to-qotsa.json"), "utf8"),
  );
  const segments = (JSON.parse(recording.output) as { segments: unknown[] }).segments;
  const events = [
    {
      type: "start",
      narrationId: "help-shot",
      model: recording.model,
      promptVersion: recording.promptVersion,
      dataVersion: "recorded",
      cached: false,
    },
    ...segments.map((segment, index) => ({ type: "segment", index, segment })),
    { type: "end", segmentsEmitted: segments.length, segmentsDropped: 0, evidenceCoverage: 1 },
  ];
  return events.map((e) => `event: ${e.type}\ndata: ${JSON.stringify(e)}\n\n`).join("");
}

async function hydrated(page: Page) {
  await expect(page.getByTestId("account").first()).not.toHaveAttribute("data-state", "loading", { timeout: 20_000 });
}

async function skyReady(page: Page) {
  await expect(page.getByTestId("sky")).toHaveAttribute("data-sky-phase", /ready|unavailable/, { timeout: 30_000 });
  await page.waitForTimeout(1500);
}

/**
 * Anything that could carry a person's details is masked in the header's colour; the mouse is moved away from hover effects. The PNG is
 * stored as a palette image (sharp, Next.js's own image library), which keeps every shot well under 300 KB.
 */
async function shot(page: Page, locale: string, name: string) {
  await page.mouse.move(1279, 799);
  const png = await page.screenshot({ mask: [page.getByTestId("account")], maskColor: "#0b0c1a", animations: "disabled" });
  const sharp = (await import("sharp")).default;
  await sharp(png).png({ palette: true, quality: 90, effort: 10, compressionLevel: 9 }).toFile(out(locale, name));
}

/** A signed-in visitor without a real account: the account endpoint and the personal reads are answered in the browser. */
async function mockSignedIn(page: Page, note: string) {
  await page.route("**/api/account", (r) => r.fulfill({ json: { signedIn: true, name: null, isAdmin: false } }));
  await page.route("**/api/me/notes/**", (r) =>
    r.request().method() === "GET" && !r.request().url().includes("history")
      ? r.fulfill({ json: { body: note, version: 3, updatedAt: "2026-12-01T20:15:00Z" } })
      : r.fulfill({ json: [] }),
  );
  await page.route("**/api/me/artists/*/marks", (r) => r.fulfill({ json: { favourite: true, tags: ["90s", "grunge-ish"] } }));
  await page.route("**/api/me/tags", (r) => r.fulfill({ json: [{ name: "90s" }, { name: "grunge-ish" }] }));
  await page.route("**/api/me/links?**", (r) => r.fulfill({ json: [] }));
  await page.route("**/api/me/maps**", (r) => r.fulfill({ json: [] }));
  await page.route("**/api/me/trail/**", (r) => r.fulfill({ status: 204 }));
}

for (const locale of ["en", "nl"] as const) {
  test(`How-to screenshots (${locale})`, async ({ page }) => {
    test.setTimeout(240_000);
    const nl = locale === "nl";

    // Start page and search.
    await page.goto(`/${locale}`);
    await hydrated(page);
    await page.waitForTimeout(1000);
    await shot(page, locale, "landing");
    await page.getByRole("combobox").first().fill("King's X");
    await expect(page.getByRole("option").first()).toBeVisible({ timeout: 15_000 });
    await shot(page, locale, "search");

    // Artist page with the panel.
    await page.goto(artistUrl(KINGS_X, "", locale));
    await hydrated(page);
    await skyReady(page);
    await shot(page, locale, "artist");

    // Filters open.
    await page.getByTestId("filters").locator("summary").click();
    await page.waitForTimeout(500);
    await shot(page, locale, "filters");

    // Time panel in a year with line-up changes.
    await page.goto(artistUrl(DEEP_PURPLE, "?at=1984", locale));
    await hydrated(page);
    await skyReady(page);
    await shot(page, locale, "time");

    // List view.
    await page.goto(artistUrl(KINGS_X, "?view=list", locale));
    await hydrated(page);
    await expect(page.getByTestId("list-view")).toHaveAttribute("data-open", "true", { timeout: 15_000 });
    await page.waitForTimeout(800);
    await shot(page, locale, "list-view");

    // A route, then its story (the recorded answer).
    await page.route("**/api/narration/path?**", (r) =>
      r.fulfill({ status: 200, headers: { "content-type": "text/event-stream", "cache-control": "no-store" }, body: recordedStory() }),
    );
    await page.goto(`/${locale}/path?from=${BO_DIDDLEY}&to=${QOTSA}&via=${WITHOUT_CREDITS}`);
    await hydrated(page);
    await expect(page.getByTestId("route-steps").getByRole("listitem").first()).toBeVisible({ timeout: 30_000 });
    await page.waitForTimeout(2000);
    await shot(page, locale, "path");
    await page.getByTestId("narrate").click();
    await expect(page.getByTestId("narration")).toHaveAttribute("data-phase", "done", { timeout: 15_000 });
    await page.waitForTimeout(500);
    await shot(page, locale, "narration");

    // Surprise me: a seeded jump lands on the same artist every time.
    await page.goto(`/${locale}/surprise?from=${DEEP_PURPLE}&seed=1979`);
    await page.waitForURL(/\/artist\//, { timeout: 30_000 });
    await hydrated(page);
    await skyReady(page);
    await shot(page, locale, "surprise");

    // Ask: a shared query runs without AI.
    const query = {
      schemaVersion: "1.0",
      find: "artist",
      where: {
        all: [
          { field: "kind", op: "eq", value: "group" },
          { field: "country", op: "eq", value: "DE" },
          { field: "genre", op: "eq", value: "krautrock" },
        ],
      },
      orderBy: [{ field: "prominence", direction: "desc" }],
      limit: 25,
    };
    await page.goto(`/${locale}/ask?query=${encodeURIComponent(JSON.stringify(query))}`);
    await expect(page.getByTestId("ask-answer")).toHaveAttribute("data-outcome", "found", { timeout: 30_000 });
    await hydrated(page);
    await shot(page, locale, "ask");

    // Signed in (mocked): the About tab with Yours and an open note.
    await mockSignedIn(
      page,
      nl
        ? "Eerste keer gehoord op **Gretchen Goes to Nebraska**. Die harmonieën!\n\n- live bekijken\n- vergelijk met *Galactic Cowboys*"
        : "First heard on **Gretchen Goes to Nebraska**. Those harmonies!\n\n- watch them live\n- compare with *Galactic Cowboys*",
    );
    await page.goto(artistUrl(KINGS_X, "?tab=about", locale));
    await hydrated(page);
    await skyReady(page);
    const editor = page.getByTestId("note-editor").first();
    await editor.locator("summary").click();
    await expect(editor.locator("textarea")).toBeVisible({ timeout: 15_000 });
    await editor.locator("textarea").scrollIntoViewIfNeeded();
    await page.waitForTimeout(500);
    await shot(page, locale, "note");
  });
}
