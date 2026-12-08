// Phase 1 gate demo (brief): search "King's X", click through 5 hops, share the URL, and the view is identical elsewhere — a fresh
// context in the same browser and, when installed, a different browser (Google Chrome next to Microsoft Edge). FR-001, FR-010, FR-015,
// FR-070, NFR-02.
import { chromium, type Page } from "@playwright/test";
import { E2E_ORIGIN, expect, layoutHash, test } from "./fixtures";

interface View {
  heading: string;
  hash: string;
  crumbs: string[];
  connections: string[];
}

async function view(page: Page): Promise<View> {
  const hash = await layoutHash(page);
  return {
    heading: (await page.getByRole("heading", { level: 1 }).textContent())?.trim() ?? "",
    hash,
    crumbs: (await page.getByRole("navigation", { name: "Your trail" }).getByRole("link").allTextContents()).map((s) => s.trim()),
    connections: (await page.locator("#connections a[data-row-link]").allTextContents()).map((s) => s.trim()),
  };
}

test("search, 5 hops, share the URL: identical view in a fresh context and another browser", async ({ page, browser }) => {
  test.setTimeout(120_000);
  await page.goto("/en");
  // Type only once the page is hydrated (the account menu leaving "loading" is the first client-side sign), or the keystrokes are lost.
  await expect(page.getByTestId("account")).not.toHaveAttribute("data-state", "loading");
  await page.getByRole("combobox").fill("King's X");
  await page.getByRole("option").filter({ hasText: "King’s X" }).first().click();
  await expect(page.getByRole("heading", { level: 1, name: "King’s X" })).toBeVisible({ timeout: 15_000 });

  const visited = new Set<string>([new URL(page.url()).pathname.split("/").pop()!]);
  for (let hop = 1; hop <= 5; hop++) {
    await layoutHash(page);
    const links = page.locator("#connections a[data-row-link]");
    const hrefs = await links.evaluateAll((els) => els.map((e) => (e as HTMLAnchorElement).getAttribute("href") ?? ""));
    // Deterministic route: the first connection in list order that has not been visited yet.
    const index = hrefs.findIndex((h) => !visited.has(h.split("?")[0]!.split("/").pop()!));
    expect(index, `hop ${hop}: an unvisited connection`).toBeGreaterThanOrEqual(0);
    const target = (await links.nth(index).textContent())?.trim() ?? "";
    await links.nth(index).click();
    // A server render under the full parallel suite sometimes takes longer than the default 5 s (as in the Phase 2 demo, slice 3.5).
    await expect(page.getByRole("heading", { level: 1, name: target })).toBeVisible({ timeout: 15_000 });
    visited.add(new URL(page.url()).pathname.split("/").pop()!);
  }

  const shared = page.url();
  const original = await view(page);
  expect(original.crumbs.length).toBeGreaterThanOrEqual(5);

  const fresh = await browser.newContext({ viewport: { width: 1280, height: 800 } });
  const p2 = await fresh.newPage();
  await p2.goto(shared);
  expect(await view(p2)).toEqual(original);
  await fresh.close();

  let chrome;
  try {
    chrome = await chromium.launch({ channel: "chrome" });
  } catch {
    test.info().annotations.push({ type: "note", description: "Google Chrome not installed: cross-browser step skipped" });
  }
  if (chrome) {
    // Another browser is another visitor: it brings this journey's session along (D-58), as someone who signed in there too.
    const p3 = await chrome.newPage({
      viewport: { width: 1440, height: 900 },
      baseURL: E2E_ORIGIN,
      storageState: await page.context().storageState(),
    });
    await p3.goto(shared);
    expect(await view(p3)).toEqual(original);
    await chrome.close();
    test.info().annotations.push({ type: "note", description: "Identical in Google Chrome" });
  }
  test.info().annotations.push({ type: "shared-url", description: shared });
});
