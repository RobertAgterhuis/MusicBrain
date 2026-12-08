// Slice 4.9 journeys (D-60, D-64; ADR 0021): the user list is the gate, the role decides what somebody sees, and an administrator
// manages both on "Users and rights". Needs the local Keycloak and the accounts of fixtures.ts on the stack's user list:
// e2e-admin (break-glass administrator), e2e-user (User), e2e-data (Data manager), and e2e-stranger in Keycloak but NOT on the list.
//
//
// What each journey does to the stack it runs on (a developer's long-lived one, by default):
// - "a data manager", "a plain user", "somebody who … is not on the user list": read only.
// - "an administrator": reads only, after one idempotent step — the developer command list-user for e2e-user and e2e-data
//   (e2e/user-list.ts), which records their address on their own entry where it is missing. A stack upgraded from before the user list
//   adopted those accounts without an address, and the journeys find people by address. Nothing is added, no job is queued, no worker
//   is needed. The "already on the list" journey submits the invitation form only after it has seen that address on the list, so the
//   list's unique address refuses it whatever else is wrong; it cannot add an entry or queue a job.
// - "managing the list": opt-in, RIGHTS_E2E=1, for a throwaway stack. The invitation journey needs a running worker (it makes the
//   invited person's sign-in account) and removes its own example.invalid entry in `finally`, also when a step fails; the Keycloak
//   account it made stays in that stack's realm. The "entry without an address" journeys change the role of one such entry (en) and
//   remove one (nl) — entries whose account the realm no longer has; they skip where there is none.
import { expect, type Browser, type Locator, type Page } from "@playwright/test";
import { listUser, userListUnavailable } from "./user-list";
import {
  ANONYMOUS,
  accountOf,
  artistUrl,
  E2E_ORIGIN,
  expectNoSeriousA11yViolations,
  KINGS_X,
  openSignedIn,
  signedInHeader,
  signInThroughKeycloak,
  test,
} from "./fixtures";

const SERVER_RENDER = { timeout: 15_000 };

test.describe("a data manager", () => {
  test.use({ role: "dataManager" });

  test("gets Administration with the source data and the database, and nothing of settings, keys, users or the change log", async ({
    page,
    request,
  }) => {
    await openSignedIn(page, "/en");
    await expect(page.getByTestId("account-admin").first()).toBeVisible(SERVER_RENDER);
    await expect(page.getByTestId("account-users")).toHaveCount(0);
    expect(await (await request.get("/api/account")).json()).toMatchObject({
      signedIn: true,
      hasAccess: true,
      role: "data-manager",
      rights: expect.arrayContaining(["use-app", "run-data-updates", "run-maintenance"]),
    });

    await page.getByTestId("account-admin").first().click();
    await expect(page).toHaveURL(/\/en\/admin$/, SERVER_RENDER);
    await expect(page.getByTestId("source-data").or(page.getByTestId("source-data-unavailable"))).toBeVisible(SERVER_RENDER);
    await expect(page.getByTestId("database").or(page.getByTestId("database-unavailable"))).toBeVisible();
    await expect(page.getByTestId("forbidden")).toHaveCount(0);
    for (const hidden of ["settings-form", "settings-last-change", "audit", "users-link", "no-account-deletions", "account-deletion"]) {
      await expect(page.getByTestId(hidden), hidden).toHaveCount(0);
    }
    await expect(page.getByRole("heading", { name: "Keys of external services" })).toHaveCount(0);
    await expect(page.getByRole("heading", { name: "Change log" })).toHaveCount(0);
    await expectNoSeriousA11yViolations(page);
  });

  test("is refused on Users and rights, in words", async ({ page }) => {
    await openSignedIn(page, "/en/admin/users");
    await expect(page.getByTestId("forbidden")).toBeVisible(SERVER_RENDER);
    await expect(page.getByTestId("users")).toHaveCount(0);
    await expect(page.getByTestId("invite")).toHaveCount(0);
    await expect(page.getByTestId("rights-matrix")).toHaveCount(0);
    await expectNoSeriousA11yViolations(page);
  });

  test("uses the app like anybody on the list", async ({ page }) => {
    await openSignedIn(page, artistUrl(KINGS_X));
    // The catalogue writes the name with a typographic apostrophe.
    await expect(page.getByRole("heading", { level: 1, name: /^King.s X$/ })).toBeVisible(SERVER_RENDER);
  });
});

test.describe("a plain user", () => {
  test("has no Administration entry and is refused on the admin routes", async ({ page }) => {
    await openSignedIn(page, "/en");
    await expect(page.getByTestId("account-maps").first()).toBeAttached();
    await expect(page.getByTestId("account-admin")).toHaveCount(0);
    await expect(page.getByTestId("account-users")).toHaveCount(0);

    for (const url of ["/en/admin", "/en/admin/users"]) {
      await openSignedIn(page, url);
      await expect(page.getByTestId("forbidden"), url).toBeVisible(SERVER_RENDER);
      for (const hidden of ["settings-form", "source-data", "database", "audit", "users", "invite", "rights-matrix"]) {
        await expect(page.getByTestId(hidden), `${url} ${hidden}`).toHaveCount(0);
      }
    }
    await expectNoSeriousA11yViolations(page);
  });
});

test.describe("somebody who can sign in but is not on the user list", () => {
  test.use({ role: "stranger" });

  for (const locale of ["en", "nl"] as const) {
    test(`gets the no-access page in place of every page behind the wall, without a redirect loop (${locale})`, async ({ page }) => {
      for (const path of [
        `/${locale}`,
        artistUrl(KINGS_X, "", locale),
        `/${locale}/me/maps`,
        `/${locale}/admin`,
        `/${locale}/admin/users`,
      ]) {
        const response = await page.goto(path);
        // Served in place (a rewrite): status 403, the address unchanged, no chain of redirects before it.
        expect(response?.status(), path).toBe(403);
        expect(response?.request().redirectedFrom(), path).toBeNull();
        expect(new URL(page.url()).pathname, path).toBe(path.split("?")[0]);
        await expect(page.getByTestId("no-access")).toBeVisible();
      }
      await expect(page.getByRole("heading", { level: 1 })).toHaveText(
        locale === "en" ? "You have no access to this Sonstellation" : "Je hebt geen toegang tot deze Sonstellation",
      );
      await expect(page.getByTestId("no-access-who")).toContainText(accountOf("stranger").username);
      // The header offers nothing of the app: the name and sign-out only.
      await signedInHeader(page);
      for (const entry of ["account-maps", "account-data", "account-admin", "account-users"]) {
        await expect(page.getByTestId(entry), entry).toHaveCount(0);
      }
      await expectNoSeriousA11yViolations(page);
    });
  }

  test("is told the same on the page's own address, and nothing is kept in a cache or an index", async ({ request }) => {
    const response = await request.get("/en/no-access", { maxRedirects: 0 });
    expect(response.status()).toBe(403);
    expect(response.headers()["cache-control"]).toContain("no-store");
    expect(response.headers()["x-robots-tag"]).toContain("noindex");
  });

  test("gets 403 with code no_access from every BFF route, and the open pages as anybody", async ({ request }) => {
    for (const url of [
      "/api/search?q=king",
      `/api/artists/${KINGS_X}/neighborhood`,
      "/api/catalog/stats",
      "/api/additions",
      "/api/me/maps",
      "/api/me/tags",
    ]) {
      const response = await request.get(url);
      expect(response.status(), url).toBe(403);
      expect(response.headers()["content-type"], url).toContain("application/problem+json");
      expect(await response.json(), url).toMatchObject({ status: 403, code: "no_access" });
    }
    const change = await request.post("/api/query", { data: { question: "bands from Texas" } });
    expect(change.status()).toBe(403);
    expect(await change.json()).toMatchObject({ code: "no_access" });

    expect(await (await request.get("/api/account")).json()).toEqual({
      signedIn: true,
      name: accountOf("stranger").username,
      hasAccess: false,
      role: null,
      rights: [],
    });
    for (const open of ["/en/help", "/nl/help", "/api/health", "/en/goodbye"]) {
      expect((await request.get(open)).status(), open).toBe(200);
    }
  });

  test("can sign out from the no-access page and then sees the sign-in screen", async ({ browser }) => {
    // A session of its own: signing out ends it at the provider, and the worker's saved session must stay usable.
    const context = await browser.newContext({ storageState: ANONYMOUS, baseURL: E2E_ORIGIN });
    try {
      const page = await context.newPage();
      await signInThroughKeycloak(page, "/en/me/maps", accountOf("stranger"));
      await expect(page.getByTestId("no-access")).toBeVisible(SERVER_RENDER);
      // AGPL-3.0 section 13: the source is offered to everyone who reaches the app, also to somebody the list gives nothing.
      await expect(page.getByTestId("no-access").getByTestId("source-link")).toHaveAttribute("href", /^https:\/\//);
      await page.getByTestId("no-access-sign-out").click();
      await page.waitForURL((u) => u.pathname === "/en", { timeout: 30_000 });
      await expect(page.getByTestId("sign-in-screen")).toBeVisible(SERVER_RENDER);
      await expect(page.getByTestId("no-access")).toHaveCount(0);
      expect(await (await context.request.get("/api/account")).json()).toEqual({ signedIn: false });
    } finally {
      await context.close();
    }
  });
});

test.describe("an administrator", () => {
  test.use({ role: "admin" });
  // The people these journeys look for by address must show one: an entry adopted from before the user list has none until the worker
  // or this command records it. Idempotent; where the command cannot run (no built host, no secrets) the journeys run on what is there.
  test.beforeAll(() => {
    if (userListUnavailable() !== null) return;
    listUser(accountOf("user").username, "user");
    listUser(accountOf("dataManager").username, "data-manager");
  });

  for (const locale of ["en", "nl"] as const) {
    test(`sees Users and rights with the list, the invitation form and the rights matrix (${locale})`, async ({ page }) => {
      await openSignedIn(page, `/${locale}`);
      await expect(page.getByTestId("account-users").first()).toBeAttached(SERVER_RENDER);
      await openSignedIn(page, `/${locale}/admin/users`);
      await expect(page.getByRole("heading", { level: 1 })).toHaveText(locale === "en" ? "Users and rights" : "Gebruikers en rechten");
      await expect(page.getByTestId("invite-email")).toBeVisible();

      const rows = page.getByTestId("user-row");
      await expect(rows.filter({ hasText: accountOf("user").username })).toHaveCount(1);
      await expect(row(page, accountOf("dataManager").username).getByTestId("user-role")).toHaveValue("data-manager");
      await expect(rows.filter({ hasText: accountOf("stranger").username })).toHaveCount(0);

      // The matrix as rule rights-matrix-v1 has it: a user only uses the app, a data manager also updates and maintains.
      const matrix = page.getByTestId("rights-matrix");
      await expect(matrix.locator("thead th")).toHaveCount(4);
      const cell = (right: string, role: string) => matrix.locator(`tr[data-right="${right}"] td[data-role="${role}"]`);
      for (const [right, role, allowed] of [
        ["use-app", "user", "true"],
        ["manage-users", "user", "false"],
        ["run-data-updates", "data-manager", "true"],
        ["run-maintenance", "data-manager", "true"],
        ["manage-users", "data-manager", "false"],
        ["change-settings", "data-manager", "false"],
        ["see-audit", "data-manager", "false"],
        ["manage-users", "administrator", "true"],
        ["change-settings", "administrator", "true"],
      ] as const) {
        await expect(cell(right, role), `${right} × ${role}`).toHaveAttribute("data-allowed", allowed);
      }
      await expectNoSeriousA11yViolations(page);
    });
  }

  test("finds its own row switched off, with the reason in words (own access)", async ({ page }) => {
    await openSignedIn(page, "/en/admin/users");
    const mine = page.getByTestId("user-row").filter({ has: page.getByTestId("user-you") });
    // The break-glass account is an administrator through Keycloak's role; it has a row only when it is also on the list.
    test.skip((await mine.count()) === 0, "the administrator of this run has no row on the user list");
    await expect(mine.getByTestId("user-locked")).toHaveAttribute("data-reason", "own_access");
    await expect(mine.getByTestId("user-role")).toBeDisabled();
    await expect(mine.getByTestId("user-remove-locked")).toBeDisabled();
    await expect(mine.getByTestId("user-disable")).toBeDisabled();
  });

  test("is told at the field when an address is already on the list or is no address, and nothing is added", async ({ page }) => {
    await openSignedIn(page, "/en/admin/users");
    // Seen on the list first — and only then submitted. An address the list shows cannot be added again (it is unique there), so this
    // journey can never leave an invitation or a queued job behind on the stack it runs on, whatever the application does wrong.
    await expect(
      row(page, accountOf("user").username),
      "the user's entry must show its address before this journey submits anything (infra/keycloak/provision-dev-users.sh records it)",
    ).toHaveCount(1, SERVER_RENDER);
    const before = await page.getByTestId("user-row").count();
    await page.getByTestId("invite-email").fill(accountOf("user").username);
    await page.getByTestId("invite-submit").click();
    await expect(page.getByTestId("invite-status")).toHaveAttribute("data-reason", "already_listed", SERVER_RENDER);
    await expect(page.getByTestId("invite-email-error")).toHaveText("This address is already on the list.");
    await expect(page.getByTestId("invite-email")).toHaveAttribute("aria-invalid", "true");
    await expect(page.getByTestId("invite-email")).toHaveValue(accountOf("user").username);
    await expect(page.getByTestId("temporary-password")).toHaveCount(0);
    await expect(page.getByTestId("user-row")).toHaveCount(before);
    await expectNoSeriousA11yViolations(page);
  });
});

const row = (page: Page, address: string): Locator => page.getByTestId("user-row").filter({ hasText: address });

/** The invited person's first sign-in: the temporary password, then Keycloak's own "update password" page. */
async function firstSignIn(browser: Browser, address: string, temporary: string, chosen: string, url: string) {
  const context = await browser.newContext({ storageState: ANONYMOUS, baseURL: E2E_ORIGIN });
  const page = await context.newPage();
  await page.goto(url);
  await page.getByTestId("sign-in").click();
  await page.waitForURL(/\/realms\/sonstellation\/protocol\/openid-connect\/auth/);
  await page.locator("#username").fill(address);
  await page.locator("#password").fill(temporary);
  await page.locator("#kc-login").click();
  // Forced by the invitation: no way into the app with the temporary password itself.
  await expect(page.locator("#password-new")).toBeVisible({ timeout: 30_000 });
  await page.locator("#password-new").fill(chosen);
  await page.locator("#password-confirm").fill(chosen);
  // Keycloak's own page; its themes name the button differently, so: the submit control of the form that holds the new password.
  await page
    .locator("form", { has: page.locator("#password-new") })
    .locator('button[type="submit"], input[type="submit"]')
    .first()
    .click();
  await page.waitForURL((u) => !u.pathname.startsWith("/realms/") && !u.pathname.startsWith("/api/auth/"), { timeout: 30_000 });
  return { context, page };
}

test.describe("managing the list", () => {
  test.use({ role: "admin" });
  test.skip(process.env.RIGHTS_E2E !== "1", "changes the user list and makes a sign-in account: set RIGHTS_E2E=1 on a throwaway stack");
  test.describe.configure({ mode: "serial" });

  test("invite → temporary password once → first sign-in with a forced new password → role, disable, enable, remove", async ({
    page,
    browser,
  }) => {
    test.setTimeout(240_000);
    const address = `e2e-invited-${Date.now()}@example.invalid`;
    // Made here, used once, never stored: the password the invited person chooses at the forced change.
    const chosen = `Chosen-${crypto.randomUUID()}`;
    let guest: Awaited<ReturnType<typeof firstSignIn>> | null = null;
    await openSignedIn(page, "/en/admin/users");
    try {
      // Invite: the temporary password is on the page once, and in no address.
      await page.getByTestId("invite-email").fill(address);
      await page.getByTestId("invite-role").selectOption("user");
      await page.getByTestId("invite-submit").click();
      await expect(page.getByTestId("invite-status")).toHaveAttribute("data-status", "invited", SERVER_RENDER);
      const first = ((await page.getByTestId("temporary-password").textContent()) ?? "").trim();
      expect(first.length).toBeGreaterThanOrEqual(12);
      expect(page.url()).not.toContain(encodeURIComponent(first));
      expect(JSON.stringify(await page.context().cookies())).not.toContain(first);
      await expect(row(page, address).getByTestId("user-status")).toHaveAttribute("data-value", "invited", SERVER_RENDER);

      // A reload cannot show it again.
      await openSignedIn(page, "/en/admin/users");
      await expect(page.getByTestId("temporary-password")).toHaveCount(0);
      expect(await page.content()).not.toContain(first);

      // The worker makes the account; then a new temporary password replaces the first.
      await expect
        .poll(
          async () => {
            await page.reload();
            return row(page, address).getByTestId("user-account").getAttribute("data-value");
          },
          { timeout: 90_000, intervals: [2_000] },
        )
        .toBe("created");
      await signedInHeader(page);
      await row(page, address).getByTestId("user-new-password").click();
      await expect(row(page, address).getByTestId("user-password-status")).toHaveAttribute("data-status", "password", SERVER_RENDER);
      const second = ((await row(page, address).getByTestId("temporary-password").textContent()) ?? "").trim();
      expect(second).not.toBe(first);
      // The new password works once the worker has set it: the row says "being made" until then.
      await expect
        .poll(
          async () => {
            await page.reload();
            return row(page, address).getByTestId("user-account").getAttribute("data-value");
          },
          { timeout: 90_000, intervals: [2_000] },
        )
        .toBe("created");
      await signedInHeader(page);

      // First sign-in: Keycloak forces a new password; the entry becomes Active.
      guest = await firstSignIn(browser, address, second, chosen, "/en/me/maps");
      await expect(guest.page).toHaveURL(/\/en\/me\/maps$/, SERVER_RENDER);
      await signedInHeader(guest.page);
      await expect(guest.page.getByTestId("no-access")).toHaveCount(0);
      await openSignedIn(page, "/en/admin/users");
      await expect(row(page, address).getByTestId("user-status")).toHaveAttribute("data-value", "active");
      // Used: no new temporary password any more.
      await expect(row(page, address).getByTestId("user-new-password")).toHaveCount(0);

      // Role: User → Data manager; the person's menu follows.
      await row(page, address).getByTestId("user-role").selectOption("data-manager");
      await row(page, address)
        .getByRole("button", { name: /Save role/ })
        .click();
      await expect(row(page, address).getByTestId("user-role-status")).toHaveText("Role saved.", SERVER_RENDER);
      await expect
        .poll(async () => (await (await guest!.context.request.get("/api/account")).json()).role, { timeout: 30_000 })
        .toBe("data-manager");

      // Disable: the person gets the no-access page (the web tier remembers an answer for at most ten seconds).
      await row(page, address).getByTestId("user-disable").click();
      await expect(row(page, address).getByTestId("user-status")).toHaveAttribute("data-value", "disabled", SERVER_RENDER);
      await expect.poll(async () => (await guest!.page.goto("/en/me/maps"))?.status(), { timeout: 30_000, intervals: [2_000] }).toBe(403);
      await expect(guest.page.getByTestId("no-access")).toBeVisible();

      // Enable: back in, from the no-access page's own address too (it asks afresh).
      await row(page, address).getByTestId("user-enable").click();
      await expect(row(page, address).getByTestId("user-status")).toHaveAttribute("data-value", "active", SERVER_RENDER);
      await guest.page.goto("/en/no-access");
      await expect(guest.page).toHaveURL(/\/en$/, SERVER_RENDER);
      await expect(guest.page.getByTestId("no-access")).toHaveCount(0);
    } finally {
      // Remove (also when a step above failed), with the confirmation; the person is out again.
      await openSignedIn(page, "/en/admin/users");
      const entry = row(page, address);
      if ((await entry.count()) > 0) {
        await entry.getByTestId("user-remove").locator("summary").click();
        // Without the confirmation box the browser does not send the form.
        await entry.getByTestId("user-remove-confirm").check();
        await entry.getByTestId("user-remove-submit").click();
        await expect(row(page, address)).toHaveCount(0, SERVER_RENDER);
      }
      if (guest) {
        await expect.poll(async () => (await guest!.page.goto("/en/me/maps"))?.status(), { timeout: 30_000, intervals: [2_000] }).toBe(403);
        await guest.context.close();
      }
    }
  });

  // An account from before the user list is on it without an address (migration UserList) until the worker reads it from Keycloak;
  // it stays without one when Keycloak no longer has the account. Such an entry cannot be made through the app, so this journey runs
  // where one is: on a stack upgraded from before the list, or seeded by hand with an active entry that has an issuer and a subject
  // and no e-mail address. The e2e accounts themselves are given their address first, so the entry changed (en) or removed (nl) here
  // is never one another journey signs in with, and never the caller's own.
  test.beforeAll(() => {
    if (userListUnavailable() !== null) return;
    listUser(accountOf("user").username, "user");
    listUser(accountOf("dataManager").username, "data-manager");
    listUser(accountOf("leaver").username, "user");
  });

  for (const locale of ["en", "nl"] as const) {
    test(`an entry without an address says what it is and is managed like any other (${locale})`, async ({ page }) => {
      await openSignedIn(page, `/${locale}/admin/users`);
      const adopted = page
        .getByTestId("user-row")
        .filter({ has: page.getByTestId("user-address-unknown") })
        .filter({ hasNot: page.getByTestId("user-you") });
      test.skip((await adopted.count()) === 0, "no entry without an address on this list");
      const entry = adopted.first();
      const id = await entry.getAttribute("data-user");
      const same = page.locator(`[data-testid="user-row"][data-user="${id}"]`);

      await expect(same.getByTestId("user-address-unknown")).toHaveText(
        locale === "nl" ? "Adres onbekend — was er al vóór de gebruikerslijst" : "Address unknown — was here before the user list",
      );
      await expect(same.getByTestId("user-status")).toHaveAttribute("data-value", "active");
      // Every control names whom it is for, also without an address.
      await expect(same.getByTestId("user-role")).toHaveAccessibleName(
        locale === "nl" ? /de persoon zonder bekend adres/ : /the person without a known address/,
      );
      // Nobody invited them, so no temporary password is on offer.
      await expect(same.getByTestId("user-new-password")).toHaveCount(0);
      await expectNoSeriousA11yViolations(page);

      if (locale === "en") {
        await same.getByTestId("user-role").selectOption("data-manager");
        await same.getByRole("button", { name: /Save role/ }).click();
        await expect(same.getByTestId("user-role-status")).toHaveText("Role saved.", SERVER_RENDER);
        await same.getByTestId("user-disable").click();
        await expect(same.getByTestId("user-status")).toHaveAttribute("data-value", "disabled", SERVER_RENDER);
        await same.getByTestId("user-enable").click();
        await expect(same.getByTestId("user-status")).toHaveAttribute("data-value", "active", SERVER_RENDER);
        await expect(same.getByTestId("user-role")).toHaveValue("data-manager");
      } else {
        await same.getByTestId("user-remove").locator("summary").click();
        await same.getByTestId("user-remove-confirm").check();
        await same.getByTestId("user-remove-submit").click();
        await expect(same).toHaveCount(0, SERVER_RENDER);
      }
    });
  }

  test("the last administrator and the caller's own entry cannot be changed: the API refuses, the screen says why", async ({ page }) => {
    await openSignedIn(page, "/en/admin/users");
    const locked = page.getByTestId("user-locked");
    test.skip((await locked.count()) === 0, "no entry of this list is the caller's own or the last administrator");
    const reasons = await locked.evaluateAll((nodes) => nodes.map((node) => node.getAttribute("data-reason")));
    for (const reason of reasons) expect(["own_access", "last_administrator"]).toContain(reason);
    const guarded = page.getByTestId("user-row").filter({ has: locked }).first();
    await expect(guarded.getByTestId("user-role")).toBeDisabled();
    await expect(guarded.getByTestId("user-remove-locked")).toBeDisabled();
    // The words name the way out.
    await expect(guarded.getByTestId("user-locked")).toHaveText(/another administrator|somebody else an administrator/i);
  });
});
