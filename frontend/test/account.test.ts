// FR-090: what the header may learn about the session, and the login page language (D-06).
import { describe, expect, it } from "vitest";
import { NO_ACCESS } from "@/lib/access";
import { accountStatus, isAccountStatus, uiLocaleFor } from "@/lib/auth/account";
import { ADMIN_ROLE } from "@/lib/auth/seal";
import type { Session } from "@/lib/auth/session";

const session = (roles: string[], name: string | null = "someone@example.invalid"): Session => ({
  sub: "sub-1",
  name,
  roles,
  accessToken: "secret-access-token",
  accessExpiresAt: 2_000_000_000,
  refreshToken: "secret-refresh-token",
  idToken: "secret-id-token",
});

describe("accountStatus", () => {
  it("says signed out without a session", () => {
    expect(accountStatus(null)).toEqual({ signedIn: false });
  });

  it("gives the name and what the user list gives, never a token", () => {
    const access = { hasAccess: true, role: "data-manager" as const, rights: ["use-app" as const, "run-data-updates" as const] };
    const status = accountStatus(session([]), access);
    expect(status).toEqual({ signedIn: true, name: "someone@example.invalid", ...access });
    expect(JSON.stringify(status)).not.toContain("secret");
    expect(accountStatus(session([], null), NO_ACCESS)).toEqual({ signedIn: true, name: null, hasAccess: false, role: null, rights: [] });
  });

  it("shows a signed-in visitor as somebody without rights while the API cannot say", () => {
    expect(accountStatus(session([]), null)).toEqual({
      signedIn: true,
      name: "someone@example.invalid",
      hasAccess: false,
      role: null,
      rights: [],
    });
  });

  it("takes nothing from a role in the token: the user list decides (D-60)", () => {
    expect(accountStatus(session([ADMIN_ROLE]), NO_ACCESS)).toMatchObject({ hasAccess: false, role: null, rights: [] });
    expect(accountStatus(session([ADMIN_ROLE]))).toMatchObject({ hasAccess: false, rights: [] });
  });
});

describe("uiLocaleFor", () => {
  it.each([
    ["/nl", "nl"],
    ["/nl/artist/abc", "nl"],
    ["/nl?x=1", "nl"],
    ["/en/path", "en"],
    ["/", "en"],
    ["/nlx", "en"],
    ["/en/nl", "en"],
  ])("%s → %s", (returnTo, expected) => {
    expect(uiLocaleFor(returnTo)).toBe(expected);
  });
});

describe("isAccountStatus", () => {
  it.each([
    [{ signedIn: false }, true],
    [{ signedIn: true, name: "a", hasAccess: false, role: null, rights: [] }, true],
    [{ signedIn: true, name: null, hasAccess: true, role: "administrator", rights: ["use-app", "manage-users"] }, true],
    [{ signedIn: true, name: 1, hasAccess: true, role: "user", rights: ["use-app"] }, false],
    [{ signedIn: true, name: "a", hasAccess: true, role: "owner", rights: ["use-app"] }, false],
    [{ signedIn: true, name: "a", hasAccess: true, role: "user", rights: ["use-app", "launch-rockets"] }, false],
    [{ signedIn: true, name: "a", hasAccess: false, role: "user", rights: [] }, false],
    [{ signedIn: true, name: "a", isAdmin: true }, false],
    [{ signedIn: true, name: "a" }, false],
    [{ signedIn: "yes" }, false],
    [null, false],
    ["signedIn", false],
  ])("%j → %s", (value, expected) => {
    expect(isAccountStatus(value)).toBe(expected);
  });
});
