// Slice 4.0m journeys: a link to another website opens in its own tab (target="_blank", rel with noopener) and says so to assistive
// technology; links inside Sonstellation stay in the same tab. Landing, artist page (every panel tab) and the path page, plus axe.
import { expect, test, type Page } from "@playwright/test";
import { artistUrl, expectNoSeriousA11yViolations, KINGS_X, openPanelTab } from "./fixtures";

const BO_DIDDLEY = "bf659d74-0b61-488c-8a7d-594f43bed9e0";
const QOTSA = "7dc8f5bd-9d0b-4087-9f73-dc164950bbd8";
const PANEL_TABS = ["listen", "about", "facts", "lineup", "discography", "links"] as const;

interface Anchor {
  href: string;
  target: string | null;
  rel: string | null;
  text: string;
}

/** Every anchor in the document (hidden tabs included) with an absolute http(s) href. */
async function webAnchors(page: Page): Promise<{ origin: string; anchors: Anchor[] }> {
  return page.evaluate(() => ({
    origin: window.location.origin,
    anchors: [...document.querySelectorAll<HTMLAnchorElement>('a[href^="http"]')].map((a) => ({
      href: a.href,
      target: a.getAttribute("target"),
      rel: a.getAttribute("rel"),
      text: (a.textContent ?? "").trim(),
    })),
  }));
}

/** External anchors open in a new tab with noopener; same-origin ones do not. Returns how many external anchors were checked. */
async function expectExternalLinksOpenNewTab(page: Page): Promise<number> {
  const { origin, anchors } = await webAnchors(page);
  const external = anchors.filter((a) => new URL(a.href).origin !== origin);
  const wrong = external.filter((a) => a.target !== "_blank" || !(a.rel ?? "").split(/\s+/).includes("noopener"));
  expect(wrong, "external links without target=_blank and rel=noopener").toEqual([]);
  const internalInNewTab = anchors.filter((a) => new URL(a.href).origin === origin && a.target === "_blank");
  expect(internalInNewTab, "same-origin links opening a new tab").toEqual([]);
  return external.length;
}

test("the landing page's source links open in a new tab, say so, and one click keeps the page (4.0m)", async ({ page, context }) => {
  await page.goto("/en");
  expect(await expectExternalLinksOpenNewTab(page)).toBeGreaterThanOrEqual(8);

  const sources = page.locator("#sources");
  const musicbrainz = sources.getByRole("link", { name: "MusicBrainz (opens in a new tab)" });
  await expect(musicbrainz).toBeVisible();
  // Internal links stay in the same tab.
  await expect(page.getByRole("link", { name: "How it works" })).not.toHaveAttribute("target", /.*/);

  // Do not load the real site: answer the popup's request locally.
  await context.route("https://musicbrainz.org/**", (route) =>
    route.fulfill({ status: 200, contentType: "text/html", body: "<title>stub</title>" }),
  );
  const [popup] = await Promise.all([page.waitForEvent("popup"), musicbrainz.click()]);
  await popup.waitForLoadState();
  expect(popup.url()).toBe("https://musicbrainz.org/");
  expect(await popup.evaluate(() => window.opener)).toBeNull();
  await popup.close();
  await expect(page).toHaveURL(/\/en$/);
  await expectNoSeriousA11yViolations(page);
});

test("the Dutch landing names the new tab in Dutch (4.0m)", async ({ page }) => {
  await page.goto("/nl");
  await expect(page.locator("#sources").getByRole("link", { name: "MusicBrainz (opent in een nieuw tabblad)" })).toBeVisible();
});

test("on the artist page every external link opens in a new tab, in every panel tab (4.0m)", async ({ page }) => {
  test.setTimeout(60_000);
  await page.goto(artistUrl(KINGS_X));
  await expect(page.getByRole("heading", { level: 1 })).toBeVisible();
  let checked = 0;
  for (const tab of PANEL_TABS) {
    await openPanelTab(page, tab);
    checked = Math.max(checked, await expectExternalLinksOpenNewTab(page));
  }
  // Discography, sources, licences and the artist's own links: King's X has plenty.
  expect(checked).toBeGreaterThan(10);

  await openPanelTab(page, "links");
  const chip = page.locator('a[target="_blank"][rel~="nofollow"]:visible').first();
  await expect(chip).toBeVisible();
  await expectNoSeriousA11yViolations(page);
});

test("on the path page every external link opens in a new tab (4.0m)", async ({ page }) => {
  await page.goto(`/en/path?from=${BO_DIDDLEY}&to=${QOTSA}`);
  await expect(page.getByTestId("route-steps").getByRole("listitem").first()).toBeVisible();
  await expectExternalLinksOpenNewTab(page);
  await expectNoSeriousA11yViolations(page);
});
