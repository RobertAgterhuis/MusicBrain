// Slice 3.4 journeys: FR-093 personal links (listed apart, dotted aurora, on a shared map), FR-094 favourites and tags with the map filter,
// axe en/nl. Needs the local Keycloak and the AUTH_* / E2E_* values from .env; skipped without them (CI has no Keycloak, D-34).
import { expect, test, type Page } from "@playwright/test";
import { artistUrl, expectNoSeriousA11yViolations, openPanelTab } from "./fixtures";

const USER = { username: process.env.E2E_USER_USERNAME ?? "e2e-user@example.invalid", password: process.env.E2E_USER_PASSWORD };
const port = Number(process.env.E2E_PORT ?? 3100);
const MELVINS = "9ccfbc94-a4f4-42f7-b6f5-d903ab77cccb";
const NIRVANA = "5b11f4ce-a62d-471e-81fc-a69a8278c7da";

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

/** Leave the artist without marks or links (an aborted earlier run may have left some). */
async function clean(page: Page) {
  await page.evaluate(
    async ([melvins]) => {
      const links = (await (await fetch(`/api/me/links?artist=${melvins}`)).json()) as { id: string }[];
      for (const l of links) await fetch(`/api/me/links/${l.id}`, { method: "DELETE" });
      await fetch(`/api/me/artists/${melvins}/marks`, {
        method: "PUT",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ favourite: false, tags: [] }),
      });
    },
    [MELVINS],
  );
}

test("signed out, no personal panels are offered", async ({ page }) => {
  await page.goto(artistUrl(MELVINS));
  await expect(page.getByTestId("account")).toHaveAttribute("data-state", "signedOut");
  await expect(page.getByTestId("artist-marks")).toHaveCount(0);
  await expect(page.getByTestId("personal-links")).toHaveCount(0);
});

test("favourite, tags and a personal link show on the artist page and on a filtered, shared map (FR-093, FR-094)", async ({
  page,
  browser,
}) => {
  // A long journey (two languages, a map, a share link); under the full parallel suite it takes 25–35 s, alone about 9 s.
  test.setTimeout(60_000);
  await signIn(page, artistUrl(MELVINS));
  await clean(page);
  await page.reload();

  const marks = page.getByTestId("artist-marks");
  await marks.getByTestId("favourite").click();
  await expect(marks.getByTestId("favourite")).toHaveAttribute("aria-pressed", "true");
  await marks.getByLabel("Add a tag").fill("Sludge");
  await marks.getByRole("button", { name: "Add", exact: true }).click();
  await expect(marks.getByTestId("artist-tags")).toContainText("#Sludge");
  await marks.getByLabel("Add a tag").fill("bad#tag");
  await marks.getByRole("button", { name: "Add", exact: true }).click();
  await expect(marks.getByTestId("marks-status")).toHaveAttribute("data-status", "invalid");

  await openPanelTab(page, "links");
  const links = page.getByTestId("personal-links");
  await links.getByRole("combobox", { name: "Other artist" }).fill("Nirvana");
  await links.getByRole("option").filter({ hasText: "Nirvana" }).first().click();
  await links.getByLabel("Your label").fill("same scene");
  await links.getByRole("button", { name: /Link with Nirvana/ }).click();
  await expect(links.getByTestId("personal-links-status")).toHaveAttribute("data-status", "added");
  await expect(links.getByTestId("personal-link")).toContainText("“same scene”");
  await links.getByRole("button", { name: "Rename your link with Nirvana" }).click();
  await links.getByLabel("Label of your link with Nirvana").fill("Aberdeen");
  await links.getByRole("button", { name: "Save" }).click();
  await expect(links.getByTestId("personal-link")).toContainText("“Aberdeen”");
  await expectNoSeriousA11yViolations(page);

  // A map with both artists: the link is drawn and listed, the favourite and tag are shown, the filter narrows the list.
  const mapName = `Marked ${Date.now()}`;
  const add = page.getByTestId("add-to-map");
  await add.locator("summary").click();
  await add.getByRole("combobox", { name: "Map" }).selectOption({ label: "A new map…" });
  await add.getByLabel("Name of the new map").fill(mapName);
  await add.getByRole("button", { name: "Add" }).click();
  await expect(add.getByTestId("add-to-map-status")).toBeVisible();
  await page.goto(artistUrl(NIRVANA));
  const addNirvana = page.getByTestId("add-to-map");
  await addNirvana.locator("summary").click();
  await addNirvana.getByRole("combobox", { name: "Map" }).selectOption({ label: `${mapName} (1)` });
  await addNirvana.getByRole("button", { name: "Add" }).click();
  await addNirvana.getByTestId("add-to-map-status").getByRole("link").click();
  await page.waitForURL(/\/en\/map\/[0-9a-f-]{36}$/);
  const mapUrl = page.url();

  await expect(page.getByTestId("map-personal-links")).toContainText("“Aberdeen”");
  await expect(page.getByTestId("map-favourite")).toHaveCount(1);
  await expect(page.getByTestId("map-artists")).toContainText("#Sludge");
  await page.getByTestId("map-filter").getByRole("link", { name: "Favourites only" }).click();
  await page.waitForURL(/only=favourites/);
  await expect(page.getByTestId("map-artists").locator(":scope > li")).toHaveCount(1);
  await expect(page.getByTestId("map-filtered")).toContainText("1 of 2");
  await page.getByTestId("map-filter").getByRole("link", { name: "Tag #Sludge" }).click();
  await page.waitForURL(/tag=Sludge/);
  await expect(page.getByTestId("map-artists").locator(":scope > li")).toHaveCount(1);
  await expectNoSeriousA11yViolations(page);

  await page.goto(mapUrl);
  await page.getByRole("button", { name: "Create a read-only link" }).click();
  const shareUrl = await page.getByTestId("share-url").inputValue();
  const stranger = await (await browser.newContext()).newPage();
  await stranger.goto(new URL(new URL(shareUrl).pathname, `http://localhost:${port}`).toString());
  await expect(stranger.getByTestId("map-personal-links")).toContainText("“Aberdeen”");
  await expect(stranger.getByTestId("map-favourite")).toHaveCount(0);
  await expect(stranger.getByTestId("map-artists")).not.toContainText("#Sludge");
  await expect(stranger.getByTestId("map-filter")).toHaveCount(0);
  await expectNoSeriousA11yViolations(stranger);

  await page.getByTestId("delete-map").locator("summary").click();
  await page.getByRole("button", { name: "Yes, delete the map" }).click();
  await page.waitForURL("**/en/me/maps");

  // Dutch, then delete the link and clear the marks.
  await page.goto(artistUrl(MELVINS, "?tab=links", "nl"));
  const nl = page.getByTestId("personal-links");
  await expect(nl.getByRole("heading", { name: "Je eigen links" })).toBeVisible();
  await expectNoSeriousA11yViolations(page);
  await nl.getByRole("button", { name: "Je link met Nirvana verwijderen" }).click();
  await nl.getByRole("button", { name: "Ja, verwijderen" }).click();
  await expect(nl.getByTestId("personal-links-status")).toHaveAttribute("data-status", "deleted");
  await expect(nl.getByTestId("personal-link")).toHaveCount(0);
  await clean(page);
});
