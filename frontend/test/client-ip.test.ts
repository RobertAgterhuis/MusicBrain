import { describe, expect, it } from "vitest";
import { trustedClientIp } from "@/lib/client-ip";
import { assertProxyConfig, trustedProxyHops } from "@/lib/proxy-config";

describe("trustedProxyHops", () => {
  it("defaults to 0 and rejects anything but a single digit", () => {
    expect(trustedProxyHops(undefined)).toBe(0);
    expect(trustedProxyHops("")).toBe(0);
    expect(trustedProxyHops("-1")).toBe(0);
    expect(trustedProxyHops("12")).toBe(0);
    expect(trustedProxyHops("1")).toBe(1);
    expect(trustedProxyHops("9")).toBe(5);
  });
});

describe("trustedClientIp (NFR-05)", () => {
  it("forwards nothing without a trusted proxy, whatever the caller sends", () => {
    expect(trustedClientIp("1.2.3.4", 0)).toBeNull();
  });

  it("takes the entry the outermost trusted proxy appended and ignores caller-supplied entries to its left", () => {
    expect(trustedClientIp("6.6.6.6, 203.0.113.7", 1)).toBe("203.0.113.7");
    expect(trustedClientIp("6.6.6.6, 203.0.113.7, 10.0.0.2", 2)).toBe("203.0.113.7");
    expect(trustedClientIp("2001:db8::1", 1)).toBe("2001:db8::1");
  });

  it("rejects chains shorter than the trusted hops, non-IP entries and oversized headers", () => {
    expect(trustedClientIp("203.0.113.7", 2)).toBeNull();
    expect(trustedClientIp("evil, not-an-ip", 1)).toBeNull();
    expect(trustedClientIp(null, 1)).toBeNull();
    expect(trustedClientIp(`${"1.1.1.1,".repeat(80)}2.2.2.2`, 1)).toBeNull();
  });
});

describe("assertProxyConfig", () => {
  it("requires an explicit, valid value in production only", () => {
    expect(() => assertProxyConfig({ NODE_ENV: "production" })).toThrow(/SONSTELLATION_TRUSTED_PROXY_HOPS/);
    expect(() => assertProxyConfig({ NODE_ENV: "production", SONSTELLATION_TRUSTED_PROXY_HOPS: "x" })).toThrow();
    expect(() => assertProxyConfig({ NODE_ENV: "production", SONSTELLATION_TRUSTED_PROXY_HOPS: "0" })).not.toThrow();
    expect(() => assertProxyConfig({ NODE_ENV: "development" })).not.toThrow();
  });
});
