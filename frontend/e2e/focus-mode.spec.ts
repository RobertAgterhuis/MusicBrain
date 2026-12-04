// Slice 1.7: mobile focus mode (FR-101) — one hop at a time, swipe or arrows, travel; no WebGL sky on narrow screens.
import { expect, test } from "@playwright/test";
import { artistUrl, expectNoSeriousA11yViolations, KINGS_X } from "./fixtures";

test.use({ viewport: { width: 390, height: 844 }, hasTouch: true });

test("steps through neighbours with arrows, keys and a swipe, then travels (FR-101)", async ({ page }) => {
  await page.goto(artistUrl(KINGS_X));
  const focus = page.getByRole("region", { name: "Connections of King’s X, one at a time" });
  await expect(focus).toBeVisible();
  await expect(page.locator("canvas")).toHaveCount(0);

  const position = focus.locator("[aria-live]");
  await expect(position).toContainText(/^1 of \d+/);
  const total = Number(/of (\d+)/.exec((await position.textContent()) ?? "")?.[1]);
  expect(total).toBeGreaterThan(1);

  await focus.getByRole("button", { name: "Next connection" }).click();
  await expect(position).toContainText(/^2 of /);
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
