// D-55: what the two help-screenshot specs share — where a shot goes, when a page is ready for one, and how it is taken.
import path from "node:path";
import { expect, type Locator, type Page } from "@playwright/test";

/** Shots are 1280×800 in the dark theme with reduced motion: the sky stands still, so a shot repeats. */
export const SHOT_USE = { viewport: { width: 1280, height: 800 }, colorScheme: "dark", reducedMotion: "reduce" } as const;

const out = (locale: string, name: string) => path.resolve(__dirname, `../public/help/${locale}/${name}.png`);

export async function hydrated(page: Page) {
  await expect(page.getByTestId("account").first()).not.toHaveAttribute("data-state", "loading", { timeout: 20_000 });
}

export async function skyReady(page: Page) {
  await expect(page.getByTestId("sky")).toHaveAttribute("data-sky-phase", /ready|unavailable/, { timeout: 30_000 });
  await page.waitForTimeout(1500);
}

/**
 * Anything that could carry a person's details is masked in the header's colour (the account menu always, plus what the caller names); the
 * mouse is moved away from hover effects. The PNG is stored as a palette image (sharp, Next.js's own image library), which keeps every shot
 * well under 300 KB.
 */
export async function shot(page: Page, locale: string, name: string, mask: Locator[] = []) {
  await page.mouse.move(1279, 799);
  const png = await page.screenshot({ mask: [page.getByTestId("account"), ...mask], maskColor: "#0b0c1a", animations: "disabled" });
  const sharp = (await import("sharp")).default;
  await sharp(png).png({ palette: true, quality: 90, effort: 10, compressionLevel: 9 }).toFile(out(locale, name));
}
