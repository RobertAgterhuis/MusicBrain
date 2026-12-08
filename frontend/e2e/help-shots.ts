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

/** Replaces text on the page before a shot: a real or random address becomes a neutral example one. Never a secret. */
export async function rename(page: Page, names: Record<string, string>) {
  await page.evaluate((pairs) => {
    const walker = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT);
    for (let node = walker.nextNode(); node; node = walker.nextNode()) {
      for (const [from, to] of pairs) {
        if (node.nodeValue?.includes(from)) node.nodeValue = node.nodeValue.replaceAll(from, to);
      }
    }
  }, Object.entries(names));
}

/** A card of the admin screen at the top of the picture, clear of the header. */
async function cardOnTop(page: Page, card: Locator) {
  await expect(card).toBeVisible({ timeout: 15_000 });
  await card.evaluate((element) => element.scrollIntoView({ block: "start" }));
  await page.evaluate(() => window.scrollBy(0, -88));
  await page.waitForTimeout(300);
}

/** The sign-in screen (D-58), for a browser without a session. */
export async function signInScreenShot(page: Page, locale: string) {
  await page.goto(`/${locale}`);
  await hydrated(page);
  await expect(page.getByTestId("landing-sky")).toHaveAttribute("data-ready", "true", { timeout: 10_000 });
  await page.waitForTimeout(1000);
  await shot(page, locale, "sign-in");
}

/**
 * The administrator's screen: the settings, then the Source data and Database cards — best where a worker runs. Who is signed in, who
 * changed what, and the hints of the stored keys stay out of the picture; "started by …" shows a neutral address instead of `admin`.
 */
export async function adminShots(page: Page, locale: string, admin: string) {
  await page.goto(`/${locale}/admin`);
  await hydrated(page);
  const hidden = [
    page.getByTestId("signed-in-as"),
    page.getByTestId("audit"),
    page.getByTestId("settings-last-change"),
    page.locator('[data-testid^="credential-"][data-testid$="-status"]'),
  ];
  await expect(page.getByTestId("settings-form")).toBeVisible();
  await rename(page, { [admin]: "admin@example.org" });
  await cardOnTop(page, page.locator("#settings-title"));
  await shot(page, locale, "admin-settings", hidden);
  await cardOnTop(page, page.getByTestId("source-data"));
  await shot(page, locale, "admin-source-data", hidden);
  await cardOnTop(page, page.getByTestId("database"));
  await shot(page, locale, "admin-database", hidden);
}

/** "Users and rights" (D-60) as an administrator sees it; `names` maps the addresses on the list to neutral example ones. */
export async function usersShot(page: Page, locale: string, names: Record<string, string>) {
  await page.goto(`/${locale}/admin/users`);
  await hydrated(page);
  await expect(page.getByTestId("rights-matrix")).toBeVisible({ timeout: 15_000 });
  await rename(page, names);
  await shot(page, locale, "users-and-rights");
}

/** "AI and your key" (D-57) of whoever is signed in: no key yet, the cap, and the two consents. */
export async function ownKeyShot(page: Page, locale: string) {
  await page.goto(`/${locale}/me/ai`);
  await hydrated(page);
  await expect(page.getByRole("heading", { level: 1 })).toBeVisible();
  await shot(page, locale, "ai-consent");
}
