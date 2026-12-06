// FR-090: what the header may learn about the session, and the login page language (D-06).
import { describe, expect, it } from "vitest";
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

  it("gives the name and the admin flag, never a token", () => {
    const status = accountStatus(session(["sonstellation-admin"]));
    expect(status).toEqual({ signedIn: true, name: "someone@example.invalid", isAdmin: true });
    expect(JSON.stringify(status)).not.toContain("secret");
    expect(accountStatus(session(["offline_access"], null))).toEqual({ signedIn: true, name: null, isAdmin: false });
  });
});

it("uses the same admin role as the session module", () => {
  expect(accountStatus(session([ADMIN_ROLE]))).toMatchObject({ isAdmin: true });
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
    [{ signedIn: true, name: "a", isAdmin: false }, true],
    [{ signedIn: true, name: null, isAdmin: true }, true],
    [{ signedIn: true, name: 1, isAdmin: true }, false],
    [{ signedIn: true, name: "a" }, false],
    [{ signedIn: "yes" }, false],
    [null, false],
    ["signedIn", false],
  ])("%j → %s", (value, expected) => {
    expect(isAccountStatus(value)).toBe(expected);
  });
});
