// D-60 / D-64 (ADR 0021): rule access-gate-v1 — what the web tier does with a signed-in session, given what the user list says — and the
// helpers the menus and pages use to follow the rights. The API decides; this layer only reads its answer.
import { describe, expect, it } from "vitest";
import {
  accessGate,
  ADMIN_RIGHTS,
  can,
  hasAdminRight,
  NO_ACCESS,
  noAccessLocale,
  parseAccess,
  RIGHTS,
  type Access,
  type GateOutcome,
} from "@/lib/access";
import { classify } from "@/lib/wall";

const user: Access = { hasAccess: true, role: "user", rights: ["use-app"] };
const dataManager: Access = { hasAccess: true, role: "data-manager", rights: ["use-app", "run-data-updates", "run-maintenance"] };
const administrator: Access = { hasAccess: true, role: "administrator", rights: [...RIGHTS] };

describe("parseAccess", () => {
  it("reads the API's answer", () => {
    expect(parseAccess({ hasAccess: true, role: "data-manager", rights: ["use-app", "run-data-updates", "run-maintenance"] })).toEqual(
      dataManager,
    );
    expect(parseAccess({ hasAccess: false, role: null, rights: [] })).toEqual(NO_ACCESS);
  });

  it("keeps only the rights it knows, so a right added tomorrow opens nothing here by accident", () => {
    expect(parseAccess({ hasAccess: true, role: "user", rights: ["use-app", "launch-rockets", 7] })).toEqual(user);
  });

  it("gives nothing to an answer without access, whatever else it claims", () => {
    expect(parseAccess({ hasAccess: false, role: "administrator", rights: ["manage-users"] })).toEqual(NO_ACCESS);
  });

  it.each([
    null,
    "yes",
    [],
    {},
    { hasAccess: "true", role: "user", rights: [] },
    { hasAccess: true, role: "owner", rights: ["use-app"] },
    { hasAccess: true, role: null, rights: ["use-app"] },
    { hasAccess: true, role: "user", rights: "use-app" },
    { hasAccess: true, role: "user" },
  ])("is no answer for %j", (value) => {
    expect(parseAccess(value)).toBeNull();
  });
});

describe("rights", () => {
  it("names every right of rights-matrix-v1, and which of them are administrative", () => {
    expect(RIGHTS).toEqual([
      "use-app",
      "manage-users",
      "change-settings",
      "run-data-updates",
      "run-maintenance",
      "see-audit",
      "handle-deleted-accounts",
    ]);
    expect(ADMIN_RIGHTS).toEqual(RIGHTS.filter((r) => r !== "use-app"));
  });

  it("can: only a right that is in the answer", () => {
    expect(can(dataManager.rights, "run-data-updates")).toBe(true);
    expect(can(dataManager.rights, "manage-users")).toBe(false);
    expect(can([], "use-app")).toBe(false);
  });

  it("hasAdminRight: any right beyond using the app", () => {
    expect(hasAdminRight(user.rights)).toBe(false);
    expect(hasAdminRight(dataManager.rights)).toBe(true);
    expect(hasAdminRight(administrator.rights)).toBe(true);
    expect(hasAdminRight([])).toBe(false);
  });
});

describe("accessGate (rule access-gate-v1)", () => {
  const page = classify("GET", "/en/artist/0383dadf-2a4e-4d10-a46a-e9e041da8eb3");
  const entry = classify("GET", "/nl");
  const bff = classify("GET", "/api/search");
  const action = classify("POST", "/en/admin");
  const unprefixed = classify("GET", "/me/maps");
  const noAccessPage = classify("GET", "/en/no-access");

  it.each<[string, ReturnType<typeof classify>, string, Access | null, GateOutcome]>([
    ["a page with access", page, "/en/artist/x", user, "pass"],
    ["the entry with access", entry, "/nl", administrator, "pass"],
    ["a BFF route with access", bff, "/api/search", dataManager, "pass"],
    ["a server action with access", action, "/en/admin", administrator, "pass"],
    ["a page without access", page, "/en/artist/x", NO_ACCESS, "no-access-page"],
    ["the entry without access", entry, "/nl", NO_ACCESS, "no-access-page"],
    ["a page without a language without access", unprefixed, "/me/maps", NO_ACCESS, "no-access-page"],
    ["a BFF route without access", bff, "/api/search", NO_ACCESS, "forbidden"],
    ["a server action without access", action, "/en/admin", NO_ACCESS, "forbidden"],
    ["a page while the API cannot say", page, "/en/artist/x", null, "unavailable-page"],
    ["a BFF route while the API cannot say", bff, "/api/search", null, "unavailable"],
    ["the no-access page without access", noAccessPage, "/en/no-access", NO_ACCESS, "no-access-page"],
    ["the no-access page with access: nothing to see", noAccessPage, "/en/no-access", user, "to-entry"],
    ["the no-access page while the API cannot say", noAccessPage, "/en/no-access", null, "unavailable-page"],
  ])("%s", (_name, route, pathname, answer, expected) => {
    expect(accessGate(route, pathname, answer)).toBe(expected);
  });

  it("never asks for an open path: help, a shared map, setup, sign-in and sign-out stay as the wall has them", () => {
    for (const [method, pathname] of [
      ["GET", "/en/help"],
      ["GET", "/nl/help/administration"],
      ["GET", "/en/shared/AAAAAAAAAAAAAAAAAAAAAA"],
      ["GET", "/en/setup"],
      ["GET", "/en/goodbye"],
      ["GET", "/api/health"],
      ["GET", "/api/account"],
      ["GET", "/api/auth/login"],
      ["POST", "/api/auth/logout"],
      ["GET", "/favicon.ico"],
    ] as const) {
      const route = classify(method, pathname);
      expect(route.access, pathname).toBe("open");
      expect(accessGate(route, pathname, NO_ACCESS), pathname).toBe("pass");
      expect(accessGate(route, pathname, null), pathname).toBe("pass");
    }
  });

  it("is no way around the wall: the no-access page itself needs a session", () => {
    expect(noAccessPage).toMatchObject({ access: "session", kind: "page" });
    // And only the page as the router serves it is that page: another dress is an ordinary closed path.
    expect(accessGate(classify("GET", "/en/no-access/"), "/en/no-access/", user)).toBe("pass");
    expect(accessGate(classify("POST", "/en/no-access"), "/en/no-access", user)).toBe("pass");
    expect(accessGate(classify("POST", "/en/no-access"), "/en/no-access", NO_ACCESS)).toBe("forbidden");
  });
});

describe("noAccessLocale", () => {
  it.each([
    ["/en/no-access", "en"],
    ["/nl/no-access", "nl"],
    ["/no-access", null],
    ["/en/no-access/x", null],
    ["/de/no-access", null],
    ["/en/admin", null],
  ])("%s → %s", (pathname, expected) => {
    expect(noAccessLocale(pathname)).toBe(expected);
  });
});
