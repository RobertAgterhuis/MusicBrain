// D-60: which sections of the admin screen a role's rights show, and the change log's action names.
import { describe, expect, it } from "vitest";
import { RIGHTS } from "@/lib/access";
import { ADMIN_SECTIONS, AUDIT_ACTIONS, adminSections, isAuditAction, SECTION_RIGHT } from "@/lib/admin-sections";
import { refusalTarget } from "@/lib/api-server";
import en from "../messages/en.json";
import nl from "../messages/nl.json";

describe("adminSections", () => {
  it("shows a user nothing", () => {
    expect(adminSections(["use-app"])).toEqual([]);
    expect(adminSections([])).toEqual([]);
  });

  it("shows a data manager the source data and the database, and nothing of settings, keys, users or the change log", () => {
    expect(adminSections(["use-app", "run-data-updates", "run-maintenance"])).toEqual(["sourceData", "database"]);
  });

  it("shows an administrator everything, in the screen's order", () => {
    expect(adminSections(RIGHTS)).toEqual([...ADMIN_SECTIONS]);
  });

  it("gives every section one right and uses every administrative right", () => {
    expect(Object.keys(SECTION_RIGHT).sort()).toEqual([...ADMIN_SECTIONS].sort());
    expect(Object.values(SECTION_RIGHT).sort()).toEqual(RIGHTS.filter((right) => right !== "use-app").sort());
  });

  it("ignores a right it does not know", () => {
    expect(adminSections(["launch-rockets", "see-audit"])).toEqual(["audit"]);
  });
});

describe("audit actions", () => {
  it("have words in both languages, the user list's actions included", () => {
    for (const messages of [en, nl]) {
      expect(Object.keys(messages.admin.audit.actions).sort()).toEqual([...AUDIT_ACTIONS].sort());
    }
    for (const action of ["user_invited", "user_role_changed", "user_disabled", "user_enabled", "user_removed", "user_first_sign_in"]) {
      expect(isAuditAction(action)).toBe(true);
    }
    expect(isAuditAction("user_password_reissued")).toBe(true);
    expect(isAuditAction("user_adopted")).toBe(true);
    expect(isAuditAction("user_address_recorded")).toBe(true);
  });

  it("does not pretend to know an action it has no words for", () => {
    expect(isAuditAction("something_new")).toBe(false);
    expect(isAuditAction("")).toBe(false);
  });
});

describe("refusalTarget", () => {
  it("leads a page the API refuses (403) to the no-access page and one without a session it accepts (401) to the entry", () => {
    expect(refusalTarget(403, "nl")).toBe("/nl/no-access");
    expect(refusalTarget(401, "en")).toBe("/en");
  });

  it.each([200, 304, 400, 404, 429, 500, 503])("leaves %s alone", (status) => {
    expect(refusalTarget(status, "en")).toBeNull();
  });
});
