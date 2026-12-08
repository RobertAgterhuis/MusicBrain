import { describe, expect, it } from "vitest";
import { internalIssuerOrigin, toInternalUrl } from "@/lib/auth/session";

const issuer = new URL("http://localhost:8081/realms/sonstellation");
const internal = new URL("http://keycloak:8080");

describe("AUTH_KEYCLOAK_INTERNAL_URL (slice 4.2)", () => {
  it("sends server-side calls to the issuer's origin to the internal origin, path and query kept", () => {
    expect(toInternalUrl("http://localhost:8081/realms/sonstellation/.well-known/openid-configuration", issuer, internal)).toBe(
      "http://keycloak:8080/realms/sonstellation/.well-known/openid-configuration",
    );
    expect(toInternalUrl("http://localhost:8081/realms/sonstellation/protocol/openid-connect/token?x=1", issuer, internal)).toBe(
      "http://keycloak:8080/realms/sonstellation/protocol/openid-connect/token?x=1",
    );
  });

  it("leaves every other origin alone, and everything without an internal origin", () => {
    expect(toInternalUrl("http://keycloak:8080/realms/sonstellation/protocol/openid-connect/certs", issuer, internal)).toBe(
      "http://keycloak:8080/realms/sonstellation/protocol/openid-connect/certs",
    );
    expect(toInternalUrl("http://localhost:8082/x", issuer, internal)).toBe("http://localhost:8082/x");
    expect(toInternalUrl("https://evil.example/realms/sonstellation", issuer, internal)).toBe("https://evil.example/realms/sonstellation");
    expect(toInternalUrl("http://localhost:8081/x", issuer, null)).toBe("http://localhost:8081/x");
  });

  it("accepts only a plain origin", () => {
    expect(internalIssuerOrigin(undefined)).toBeNull();
    expect(internalIssuerOrigin("")).toBeNull();
    expect(internalIssuerOrigin("http://keycloak:8080")?.host).toBe("keycloak:8080");
    expect(() => internalIssuerOrigin("http://keycloak:8080/realms")).toThrow(/origin/);
    expect(() => internalIssuerOrigin("http://user:pw@keycloak:8080")).toThrow(/origin/);
    expect(() => internalIssuerOrigin("file:///etc/passwd")).toThrow(/origin/);
  });
});
