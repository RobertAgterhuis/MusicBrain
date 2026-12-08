// The e2e helper that runs the developer command list-user: where it looks for Keycloak. Found on a developer stack whose .env held
// `KEYCLOAK_PORT=` (set, empty): the address became "http://localhost:" — port 80 — and the 404 from there read as a refused secret.
import { describe, expect, it } from "vitest";
import { keycloakAdminUrl } from "../e2e/user-list";

describe("keycloakAdminUrl", () => {
  it("is the default port when nothing is set", () => {
    expect(keycloakAdminUrl({})).toBe("http://localhost:8081");
  });

  it("takes a name that is set to nothing for not set", () => {
    expect(keycloakAdminUrl({ KEYCLOAK_PORT: "" })).toBe("http://localhost:8081");
    expect(keycloakAdminUrl({ Keycloak__AdminUrl: "", KEYCLOAK_PORT: "" })).toBe("http://localhost:8081");
    expect(keycloakAdminUrl({ Keycloak__AdminUrl: "", KEYCLOAK_PORT: "48081" })).toBe("http://localhost:48081");
  });

  it("uses the port, and the whole address before the port when one is given", () => {
    expect(keycloakAdminUrl({ KEYCLOAK_PORT: "48081" })).toBe("http://localhost:48081");
    expect(keycloakAdminUrl({ Keycloak__AdminUrl: "http://keycloak.test:9000", KEYCLOAK_PORT: "48081" })).toBe("http://keycloak.test:9000");
  });
});
