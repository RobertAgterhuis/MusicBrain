import { describe, expect, it } from "vitest";
import { capUsedPercent, cleanKey, isOwnKeyCode, ownAiAction, ownAiOutcome, ownKeyHref, parseCap } from "@/lib/own-ai";

describe("AI and your key (D-57)", () => {
  it("knows the refusals that are settled on the key page or by signing in", () => {
    for (const code of ["sign_in_required", "no_key", "key_other_endpoint", "key_refused", "cap_reached"]) {
      expect(isOwnKeyCode(code)).toBe(true);
    }
    expect(isOwnKeyCode("quota_exceeded")).toBe(false);
    expect(isOwnKeyCode("provider_unavailable")).toBe(false);
    expect(isOwnKeyCode("global_cap_reached")).toBe(false);
    expect(isOwnKeyCode(null)).toBe(false);
  });

  it("sends a refusal to the key, the cap or the sign-in — never off this site", () => {
    expect(ownKeyHref("no_key", "en", "/en/path")).toBe("/en/me/ai#key");
    expect(ownKeyHref("key_other_endpoint", "nl", "/nl/ask")).toBe("/nl/me/ai#key");
    expect(ownKeyHref("key_refused", "en", "/en/ask")).toBe("/en/me/ai#key");
    expect(ownKeyHref("cap_reached", "en", "/en/ask")).toBe("/en/me/ai#cap");
    expect(ownKeyHref("sign_in_required", "en", "/en/path?from=a&to=b")).toBe("/api/auth/login?returnTo=%2Fen%2Fpath%3Ffrom%3Da%26to%3Db");
    for (const hostile of ["//evil.test/x", "https://evil.test", "/\\evil.test", "javascript:alert(1)", "/en/a b", ""]) {
      expect(ownKeyHref("sign_in_required", "en", hostile)).toBe("/api/auth/login?returnTo=%2Fen%2Fme%2Fai");
    }
  });

  it("accepts a key of 1 to 500 visible ASCII characters and drops the whitespace around a pasted one", () => {
    expect(cleanKey("  sk-test-123\n")).toBe("sk-test-123");
    expect(cleanKey("k")).toBe("k");
    expect(cleanKey("k".repeat(500))).toHaveLength(500);
    expect(cleanKey("k".repeat(501))).toBeNull();
    expect(cleanKey("")).toBeNull();
    expect(cleanKey("   ")).toBeNull();
    expect(cleanKey("two words")).toBeNull();
    expect(cleanKey("tab\tinside")).toBeNull();
    expect(cleanKey("sléutel")).toBeNull();
    expect(cleanKey("line\nbreak")).toBeNull();
    expect(cleanKey(undefined)).toBeNull();
    expect(cleanKey(new Blob(["x"]))).toBeNull();
  });

  it("reads a cap in either notation, in whole cents, from 0 to 1,000 euro", () => {
    expect(parseCap("5")).toBe(5);
    expect(parseCap("7,50")).toBe(7.5);
    expect(parseCap(" 7.5 ")).toBe(7.5);
    expect(parseCap("0")).toBe(0);
    expect(parseCap("1000")).toBe(1000);
    expect(parseCap("1000.01")).toBeNull();
    expect(parseCap("1.234")).toBeNull();
    expect(parseCap("-1")).toBeNull();
    expect(parseCap("1e3")).toBeNull();
    expect(parseCap("")).toBeNull();
    expect(parseCap("ten")).toBeNull();
    expect(parseCap(null)).toBeNull();
  });

  it("turns a form into one action, or into the outcome to show", () => {
    expect(ownAiAction("setKey", " sk-x ", undefined)).toEqual({ kind: "setKey", key: "sk-x" });
    expect(ownAiAction("setKey", "", undefined)).toBe("keyInvalid");
    expect(ownAiAction("setKey", "a b", undefined)).toBe("keyInvalid");
    expect(ownAiAction("removeKey", "ignored", "ignored")).toEqual({ kind: "removeKey" });
    expect(ownAiAction("setCap", undefined, "12,5")).toEqual({ kind: "setCap", cap: 12.5 });
    expect(ownAiAction("setCap", undefined, "lots")).toBe("capInvalid");
    expect(ownAiAction("testKey", "sk-x", "1")).toBe("failed");
    expect(ownAiAction(undefined, undefined, undefined)).toBe("failed");
  });

  it("shows only outcomes it knows", () => {
    for (const outcome of ["keySaved", "keyRemoved", "capSaved", "keyInvalid", "capInvalid", "failed", "signedOut"]) {
      expect(ownAiOutcome(outcome)).toBe(outcome);
    }
    expect(ownAiOutcome("<script>")).toBeNull();
    expect(ownAiOutcome(undefined)).toBeNull();
  });

  it("fills the meter from the cap, and a cap of zero is full", () => {
    expect(capUsedPercent(0, 5)).toBe(0);
    expect(capUsedPercent(1.25, 5)).toBe(25);
    expect(capUsedPercent(9, 5)).toBe(100);
    expect(capUsedPercent(0, 0)).toBe(100);
    expect(capUsedPercent(-1, 5)).toBe(0);
    expect(capUsedPercent(Number.NaN, 5)).toBe(0);
  });
});
