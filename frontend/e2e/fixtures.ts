import AxeBuilder from "@axe-core/playwright";
import { expect, type Page } from "@playwright/test";

export const KINGS_X = "c8f5272e-8a94-4807-9099-70181e92fc46";
export const artistUrl = (mbid: string, query = "", locale = "en") => `/${locale}/artist/${mbid}${query}`;

/** WCAG 2.1 AA scan; serious and critical violations fail the test (brief §7). */
export async function expectNoSeriousA11yViolations(page: Page): Promise<void> {
  const result = await new AxeBuilder({ page }).withTags(["wcag2a", "wcag2aa", "wcag21a", "wcag21aa"]).analyze();
  const bad = result.violations.filter((v) => v.impact === "serious" || v.impact === "critical");
  expect(bad.map((v) => `${v.id}: ${v.nodes.map((n) => n.target.join(" ")).join(", ")}`)).toEqual([]);
}

/** Waits for the seeded layout (independent of WebGL) and returns its hash. */
export async function layoutHash(page: Page): Promise<string> {
  const sky = page.getByTestId("sky");
  await expect(sky).toHaveAttribute("data-layout-hash", /^[0-9a-f]{8}$/, { timeout: 20_000 });
  return (await sky.getAttribute("data-layout-hash")) ?? "";
}

/** D-47, design 03: the artist's side panel shows one tab at a time; open the one a test needs (and check the URL keeps it). */
export async function openPanelTab(page: Page, tab: "listen" | "about" | "facts" | "lineup" | "discography" | "links"): Promise<void> {
  await page.getByTestId(`panel-tab-${tab}`).click();
  await expect(page.getByTestId(`panel-tab-${tab}`)).toHaveAttribute("aria-selected", "true");
  await expect(page).toHaveURL(new RegExp(`[?&]tab=${tab}(&|$)`));
}
