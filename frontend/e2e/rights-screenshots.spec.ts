// Slice 4.9 (D-60, D-47): screenshots of the screens the user list adds — "Users and rights" as an administrator, the admin screen as
// a data manager, and the no-access page — in the dark theme, en and nl, at 1440×900 and 390×844. Opt-in: RIGHTS_SCREENSHOTS=1 and
// RIGHTS_SCREENSHOTS_OUT=<folder> (written there, never into the repository). Read-only: nothing is invited, changed or removed, and
// no temporary password is ever on a shot. Only example.org / example.invalid addresses may be visible: a row with any other address
// is masked, and so is the account menu.
import { mkdirSync } from "node:fs";
import path from "node:path";
import type { Locator, Page } from "@playwright/test";
import { expect, openSignedIn, test } from "./fixtures";

const OUT = process.env.RIGHTS_SCREENSHOTS_OUT;
const SIZES = [
  { name: "desktop", width: 1440, height: 900 },
  { name: "phone", width: 390, height: 844 },
] as const;
const LOCALES = ["en", "nl"] as const;
// An "@" that is not followed by an example domain. No word boundary after the domain: a row's text runs on without a space
// ("…@example.invalidActive"), and with one every row was masked.
const EXAMPLE_ONLY = /@(?!(?:[a-z0-9-]+\.)*example\.(?:org|invalid))/i;

test.skip(process.env.RIGHTS_SCREENSHOTS !== "1" || !OUT, "set RIGHTS_SCREENSHOTS=1 and RIGHTS_SCREENSHOTS_OUT=<folder>");
test.use({ colorScheme: "dark", reducedMotion: "reduce" });

/** Everything on the page that shows an address outside the example domains, to be masked. */
async function foreignAddresses(page: Page, candidates: Locator): Promise<Locator[]> {
  const masks: Locator[] = [];
  for (const candidate of await candidates.all()) {
    if (EXAMPLE_ONLY.test((await candidate.textContent()) ?? "")) masks.push(candidate);
  }
  return masks;
}

async function shoot(page: Page, name: string, extraMasks: Locator[] = []) {
  mkdirSync(OUT!, { recursive: true });
  await page.mouse.move(0, 0);
  await page.screenshot({
    path: path.join(OUT!, `${name}.png`),
    fullPage: true,
    animations: "disabled",
    mask: [page.getByTestId("account"), ...extraMasks],
    maskColor: "#0b0c1a",
  });
}

for (const locale of LOCALES) {
  for (const size of SIZES) {
    const tag = `${locale}-${size.name}`;

    test.describe(`administrator ${tag}`, () => {
      test.use({ role: "admin", viewport: { width: size.width, height: size.height } });

      test(`users and rights (${tag})`, async ({ page }) => {
        await openSignedIn(page, `/${locale}/admin/users`);
        await expect(page.getByTestId("rights-matrix")).toBeVisible({ timeout: 15_000 });
        await shoot(page, `users-and-rights-${tag}`, await foreignAddresses(page, page.getByTestId("user-row")));
      });
    });

    test.describe(`data manager ${tag}`, () => {
      test.use({ role: "dataManager", viewport: { width: size.width, height: size.height } });

      test(`administration with source data and database only (${tag})`, async ({ page }) => {
        await openSignedIn(page, `/${locale}/admin`);
        await expect(page.locator("#source-data")).toBeVisible({ timeout: 15_000 });
        await shoot(page, `administration-data-manager-${tag}`, [page.getByTestId("signed-in-as")]);
      });
    });

    test.describe(`stranger ${tag}`, () => {
      test.use({ role: "stranger", viewport: { width: size.width, height: size.height } });

      test(`no access (${tag})`, async ({ page }) => {
        await page.goto(`/${locale}/me/maps`);
        await expect(page.getByTestId("no-access")).toBeVisible({ timeout: 15_000 });
        await expect(page.getByTestId("account").first()).toHaveAttribute("data-state", "signedIn", { timeout: 15_000 });
        // The page names who is signed in: an example.invalid account here, shown; anything else would be masked.
        await shoot(page, `no-access-${tag}`, await foreignAddresses(page, page.getByTestId("no-access-who")));
      });
    });
  }
}
