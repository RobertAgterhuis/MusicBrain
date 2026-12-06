// Slice 1.7: mobile focus mode (FR-101) — one hop at a time, swipe or arrows, travel. Slice 4.0e (design 07, D-47): the sky shows above
// the card in the reduced tier and rings the artist on the card; the panel is a bottom sheet.
import { expect, test } from "@playwright/test";
import { artistUrl, expectNoSeriousA11yViolations, KINGS_X } from "./fixtures";

test.use({ viewport: { width: 390, height: 844 }, hasTouch: true });

test("steps through neighbours with arrows, keys and a swipe, then travels (FR-101)", async ({ page }) => {
  await page.goto(artistUrl(KINGS_X));
  const focus = page.getByRole("region", { name: "Connections of King’s X, one at a time" });
  await expect(focus).toBeVisible();
  const sky = page.getByTestId("sky");
  await expect(sky).toHaveAttribute("data-sky-phase", /ready|unavailable/, { timeout: 30_000 });

  const position = focus.locator("[aria-live]");
  await expect(position).toContainText(/^1 of \d+/);
  const total = Number(/of (\d+)/.exec((await position.textContent()) ?? "")?.[1]);
  expect(total).toBeGreaterThan(1);

  await focus.getByRole("button", { name: "Next connection" }).click();
  await expect(position).toContainText(/^2 of /);
  if ((await sky.getAttribute("data-sky-phase")) === "ready") {
    await expect(sky).toHaveAttribute("data-sky-tier", /reduced|static/);
    const shown = (await focus.getByRole("link", { name: /^Travel to / }).getAttribute("href"))!;
    const focusedId = await sky.getAttribute("data-focused");
    expect(focusedId).toBeTruthy();
    expect(shown).toContain(focusedId!);
  }
  await focus.getByRole("button", { name: "Previous connection" }).click();
  await focus.getByRole("button", { name: "Previous connection" }).click();
  await expect(position).toContainText(new RegExp(`^${total} of `));

  // Wraps around: from the last connection the right arrow key goes back to the first.
  await focus.getByRole("button", { name: "Next connection" }).press("ArrowRight");
  await expect(position).toContainText(/^1 of /);

  const card = position.locator("..");
  const box = (await card.boundingBox())!;
  await page.mouse.move(box.x + box.width - 20, box.y + box.height / 2);
  await page.mouse.down();
  await page.mouse.move(box.x + 20, box.y + box.height / 2, { steps: 5 });
  await page.mouse.up();
  await expect(position).toContainText(/^2 of /);

  await expectNoSeriousA11yViolations(page);
  const travel = focus.getByRole("link", { name: /^Travel to / });
  const name = ((await travel.textContent()) ?? "").replace("Travel to ", "");
  await travel.click();
  await expect(page.getByRole("heading", { level: 1, name })).toBeVisible();
  await expect(page).toHaveURL(new RegExp(`trail=.*${KINGS_X}`));
});

test("the panel is a bottom sheet on phones: tabs first, a tab opens it, Escape closes it; no sideways scrolling (design 07)", async ({
  page,
}) => {
  await page.goto(artistUrl(KINGS_X));
  await expect(page.getByTestId("account")).not.toHaveAttribute("data-state", "loading");
  const sheet = page.getByTestId("artist-panel");
  await expect(sheet).toHaveAttribute("data-sheet", "closed");
  await expect(page.getByTestId("panel-tab-about")).toBeVisible();
  await expect(page.getByTestId("panel-about")).toBeHidden();

  await page.getByTestId("panel-tab-facts").click();
  await expect(sheet).toHaveAttribute("data-sheet", "open");
  await expect(page.getByTestId("panel-facts")).toBeVisible();
  await expect(page.getByTestId("sheet-handle")).toHaveAttribute("aria-expanded", "true");
  await expectNoSeriousA11yViolations(page);

  await page.keyboard.press("Escape");
  await expect(sheet).toHaveAttribute("data-sheet", "closed");
  await page.getByTestId("sheet-handle").click();
  await expect(sheet).toHaveAttribute("data-sheet", "open");

  const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
  expect(overflow).toBeLessThanOrEqual(0);
});
