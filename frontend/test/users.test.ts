// D-60: the screen "Users and rights" — how the API's answers are named for the screen, and which controls a row offers.
import { describe, expect, it } from "vitest";
import {
  accountMessage,
  invalidFields,
  isRole,
  matrixRows,
  rowControls,
  statusOf,
  typedAddress,
  userRefusal,
  type ListedUser,
} from "@/lib/users";
import en from "../messages/en.json";
import nl from "../messages/nl.json";

const entry = (over: Partial<ListedUser> = {}): ListedUser => ({
  id: "0193c4b2-0000-7000-8000-0000000000aa",
  email: "ann@example.org",
  status: "active",
  role: "user",
  account: "created",
  accountError: null,
  invitedBy: "admin@example.org",
  createdAt: "2026-12-08T09:00:00Z",
  activatedAt: "2026-12-08T10:00:00Z",
  isYou: false,
  isLastAdministrator: false,
  ...over,
});

describe("userRefusal", () => {
  it.each([
    [409, { code: "already_listed" }, "already_listed"],
    [409, { code: "own_access" }, "own_access"],
    [409, { code: "last_administrator" }, "last_administrator"],
    [409, { code: "not_applicable" }, "not_applicable"],
    [409, { code: "something_new" }, "error"],
    [409, null, "error"],
    [409, "last_administrator", "error"],
    [400, { errors: { email: ["invalid"] } }, "invalid"],
    [404, null, "gone"],
    [401, null, "signedOut"],
    [403, { code: "right_required" }, "forbidden"],
    [500, null, "error"],
    [502, { code: "own_access" }, "error"],
  ])("%s %j → %s", (status, body, expected) => {
    expect(userRefusal(status, body)).toBe(expected);
  });
});

describe("invalidFields", () => {
  it("names the fields of a validation problem, whatever their case", () => {
    expect(invalidFields({ errors: { email: ["invalid"], Role: ["invalid"] } })).toEqual(["email", "role"]);
  });

  it.each([null, "x", {}, { errors: null }, { errors: "email" }])("is empty for %j", (body) => {
    expect(invalidFields(body)).toEqual([]);
  });
});

describe("typedAddress", () => {
  it("trims what was typed and leaves the judging to the API", () => {
    expect(typedAddress("  Ann@Example.org ")).toBe("Ann@Example.org");
  });

  it.each(["", "   ", "ann", "a@", null, undefined, 7, `${"a".repeat(250)}@example.org`])("asks nobody about %j", (raw) => {
    expect(typedAddress(raw)).toBeNull();
  });
});

describe("isRole / statusOf", () => {
  it("know the three roles and the three statuses, nothing else", () => {
    expect(["user", "data-manager", "administrator", "owner", "", null].map(isRole)).toEqual([true, true, true, false, false, false]);
    expect(["invited", "active", "disabled", "archived"].map((status) => statusOf({ status }))).toEqual([
      "invited",
      "active",
      "disabled",
      null,
    ]);
  });
});

describe("accountMessage", () => {
  it.each([
    ["none", null, "none"],
    ["pending", null, "pending"],
    ["created", null, "created"],
    ["linked", null, "linked"],
    ["failed", "account_not_verified", "failed.account_not_verified"],
    ["failed", "already_listed", "failed.already_listed"],
    ["failed", "password_policy", "failed.password_policy"],
    ["failed", "identity_refused", "failed.identity_refused"],
    ["failed", "identity_unavailable", "failed.identity_unavailable"],
    ["failed", "payload_expired", "failed.payload_expired"],
    ["failed", "configuration_missing", "failed.configuration_missing"],
    ["failed", "something_new", "failed.other"],
    ["failed", null, "failed.other"],
    ["exploded", null, "unknown"],
  ])("%s / %s → %s", (account, accountError, expected) => {
    expect(accountMessage({ account, accountError })).toBe(expected);
  });

  it("has words in both languages for every id it can answer", () => {
    const ids = ["none", "pending", "created", "linked", "unknown"];
    const failures = [
      "account_not_verified",
      "already_listed",
      "password_policy",
      "identity_refused",
      "identity_unavailable",
      "payload_expired",
      "configuration_missing",
      "other",
    ];
    for (const messages of [en, nl]) {
      const account = messages.users.account as Record<string, unknown>;
      for (const id of ids) expect(typeof account[id], id).toBe("string");
      for (const id of failures) expect(typeof (account.failed as Record<string, unknown>)[id], id).toBe("string");
    }
  });
});

describe("rowControls", () => {
  it("offers disable for an active entry, enable for a disabled one, neither for an invitation", () => {
    expect(rowControls(entry(), true)).toEqual({ locked: null, canDisable: true, canEnable: false, canReissue: false });
    expect(rowControls(entry({ status: "disabled" }), true)).toMatchObject({ canDisable: false, canEnable: true });
    expect(rowControls(entry({ status: "invited", activatedAt: null }), true)).toMatchObject({ canDisable: false, canEnable: false });
  });

  it("switches the caller's own row off, and says why", () => {
    expect(rowControls(entry({ isYou: true, role: "administrator" }), true)).toMatchObject({
      locked: "own_access",
      canDisable: false,
      canEnable: false,
    });
  });

  it("switches the last administrator's row off, and says why — the caller's own row keeps its own reason", () => {
    expect(rowControls(entry({ isLastAdministrator: true, role: "administrator" }), true).locked).toBe("last_administrator");
    expect(rowControls(entry({ isYou: true, isLastAdministrator: true, role: "administrator" }), true).locked).toBe("own_access");
  });

  it("offers a new temporary password only for an unused invitation with an address whose account the worker makes", () => {
    const invitation = entry({ status: "invited", activatedAt: null, account: "created" });
    expect(rowControls(invitation, true).canReissue).toBe(true);
    expect(rowControls({ ...invitation, account: "failed", accountError: "identity_unavailable" }, true).canReissue).toBe(true);
    expect(rowControls({ ...invitation, account: "pending" }, true).canReissue).toBe(true);
    // The provider's own sign-up: there is no password to issue.
    expect(rowControls(invitation, false).canReissue).toBe(false);
    // An existing account was linked: its owner keeps the password they chose.
    expect(rowControls({ ...invitation, account: "linked" }, true).canReissue).toBe(false);
    expect(rowControls({ ...invitation, email: null }, true).canReissue).toBe(false);
    expect(rowControls(entry({ status: "active" }), true).canReissue).toBe(false);
    expect(rowControls(entry({ status: "disabled" }), true).canReissue).toBe(false);
  });
});

describe("matrixRows", () => {
  const list = {
    matrix: [
      { role: "user", rights: ["use-app"] },
      { role: "data-manager", rights: ["use-app", "run-data-updates", "run-maintenance"] },
      { role: "administrator", rights: ["use-app", "manage-users", "change-settings", "run-data-updates", "run-maintenance", "see-audit"] },
    ],
    allRights: ["use-app", "manage-users", "change-settings", "run-data-updates", "run-maintenance", "see-audit"],
  };

  it("turns the API's table into rows of rights and columns of roles, in the API's order", () => {
    const { roles, rows } = matrixRows(list);
    expect(roles).toEqual(["user", "data-manager", "administrator"]);
    expect(rows.map((row) => [row.right, ...row.allowed])).toEqual([
      ["use-app", true, true, true],
      ["manage-users", false, false, true],
      ["change-settings", false, false, true],
      ["run-data-updates", false, true, true],
      ["run-maintenance", false, true, true],
      ["see-audit", false, false, true],
    ]);
  });

  it("shows nothing it has no words for, and never a tick the API did not give", () => {
    const { roles, rows } = matrixRows({
      matrix: [...list.matrix, { role: "owner", rights: ["use-app", "launch-rockets"] }],
      allRights: [...list.allRights, "launch-rockets"],
    });
    expect(roles).toEqual(["user", "data-manager", "administrator"]);
    expect(rows.map((row) => row.right)).not.toContain("launch-rockets");
    expect(matrixRows({ matrix: [{ role: "user", rights: [] }], allRights: ["manage-users"] }).rows).toEqual([
      { right: "manage-users", allowed: [false] },
    ]);
  });

  it("has a name for every role and right in both languages", () => {
    for (const messages of [en, nl]) {
      for (const role of ["user", "data-manager", "administrator"]) {
        expect(typeof (messages.users.roles as Record<string, unknown>)[role], role).toBe("string");
      }
      for (const right of list.allRights.concat("handle-deleted-accounts")) {
        expect(typeof (messages.users.rights as Record<string, unknown>)[right], right).toBe("string");
      }
    }
  });
});
