// Slice 4.0a/b (D-47, design 01): the landing's living sky, Surprise me in the search bar, the "Try" chips and the page sections.
// Since D-58 this is the landing of a signed-in visitor; without a session the same address is the sign-in screen (wall.spec.ts).
import { expect, expectNoSeriousA11yViolations, KINGS_X, test } from "./fixtures";

test("the landing sky starts after load, its stars and chips travel, and Surprise me jumps from a named star (FR-001, FR-060)", async ({
  page,
}) => {
  await page.goto("/en");
  await expect(page.getByRole("heading", { level: 1, name: "Sonstellation" })).toBeVisible();
  await expect(page.getByTestId("landing-sky")).toHaveAttribute("data-ready", "true", { timeout: 10_000 });

  const surprise = page.getByTestId("landing-surprise");
  await expect(surprise).toHaveAttribute("href", /^\/en\/surprise\?from=[0-9a-f-]{36}$/);

  const tryChips = page.getByTestId("landing-try");
  await expect(tryChips.getByRole("link", { name: /King.s X/ })).toHaveAttribute("href", `/en/artist/${KINGS_X}`);
  await expect(tryChips.getByRole("link", { name: /Bo Diddley.*Queens of the Stone Age/ })).toHaveAttribute("href", /\/en\/path\?from=/);

  await page.getByRole("link", { name: "How it works" }).click();
  await expect(page).toHaveURL(/#how$/);
  await expect(page.getByRole("heading", { name: "How it works", level: 2 })).toBeInViewport();
  await expectNoSeriousA11yViolations(page);

  await tryChips.getByRole("link", { name: /King.s X/ }).click();
  await expect(page).toHaveURL(new RegExp(`/en/artist/${KINGS_X}`), { timeout: 15_000 });
});

test("the landing speaks Dutch and passes axe; reduced motion draws one still sky", async ({ page }) => {
  await page.emulateMedia({ reducedMotion: "reduce" });
  await page.goto("/nl");
  await expect(page.getByTestId("landing-sky")).toHaveAttribute("data-ready", "true", { timeout: 10_000 });
  await expect(page.getByRole("link", { name: "Hoe het werkt" })).toBeVisible();
  await expect(page.getByTestId("landing-try")).toContainText("Probeer");
  await expect(page.getByTestId("landing-surprise")).toHaveAttribute("href", /^\/nl\/surprise\?from=/);
  await expectNoSeriousA11yViolations(page);
});

// Slice 4.0j (D-48, design 01): the catalogue counts in the footer follow the language (D-06). Patterns, not exact counts: the data version changes.
test("the footer shows the catalogue counts in the page's language", async ({ page }) => {
  await page.goto("/en");
  await expect(page.getByTestId("landing-count-artists")).toHaveText(/^\d{1,3}(,\d{3})+ artists$/);
  await expect(page.getByTestId("landing-count-connections")).toHaveText(/^\d+(\.\d)?[KMB] connections$/);

  await page.goto("/nl");
  await expect(page.getByTestId("landing-count-artists")).toHaveText(/^\d{1,3}(\.\d{3})+ artiesten$/);
  await expect(page.getByTestId("landing-count-connections")).toHaveText(/^\d+(,\d)?\u00a0(mln\.|mld\.|K) verbindingen$/);
  await expectNoSeriousA11yViolations(page);
});

// Clean-install rehearsal (slice 4.6): /favicon.ico answered 404 on every page. The icon is the header's logo mark (app/icon.svg and
// app/favicon.ico), served without a redirect — also while setup is open, because the setup gate never sees a path with a dot.
test("the site has an icon: the page links it and /favicon.ico answers with an image", async ({ page, request }) => {
  await page.goto("/en");
  await expect(page.locator('head link[rel="icon"][type="image/svg+xml"]')).toHaveAttribute("href", /^\/icon\.svg/);

  const ico = await request.get("/favicon.ico", { maxRedirects: 0 });
  expect(ico.status()).toBe(200);
  expect(ico.headers()["content-type"]).toBe("image/x-icon");
  const svg = await request.get("/icon.svg", { maxRedirects: 0 });
  expect(svg.status()).toBe(200);
  expect(svg.headers()["content-type"]).toContain("image/svg+xml");
});
