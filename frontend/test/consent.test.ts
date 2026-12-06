import { describe, expect, it } from "vitest";
import { consentAction, consentOutcome, isConsentScope } from "@/lib/consent";

describe("consent form handling (FR-111)", () => {
  it("knows exactly the two scopes", () => {
    expect(isConsentScope("notes")).toBe(true);
    expect(isConsentScope("personalLinks")).toBe(true);
    expect(isConsentScope("Notes")).toBe(false);
    expect(isConsentScope(null)).toBe(false);
  });

  it("turns a form's scope and action into one call, or nothing", () => {
    expect(consentAction("notes", "grant")).toEqual({ scope: "notes", grant: true });
    expect(consentAction("personalLinks", "revoke")).toEqual({ scope: "personalLinks", grant: false });
    expect(consentAction("notes", "toggle")).toBeNull();
    expect(consentAction("everything", "grant")).toBeNull();
    expect(consentAction(undefined, undefined)).toBeNull();
  });

  it("shows only outcomes it knows", () => {
    expect(consentOutcome("granted")).toBe("granted");
    expect(consentOutcome("revoked")).toBe("revoked");
    expect(consentOutcome("failed")).toBe("failed");
    expect(consentOutcome("signedOut")).toBe("signedOut");
    expect(consentOutcome("<script>")).toBeNull();
    expect(consentOutcome(undefined)).toBeNull();
  });
});
