// infra/keycloak/realm-sonstellation.json is what every installation imports: its texts name nothing of a developer's machine (the
// owner's real install showed "the Playwright port 3100" in the production realm), and stay within Keycloak's 255 characters per
// description (a longer one fails the realm import).
import { readFileSync } from "node:fs";
import { fileURLToPath } from "node:url";
import { describe, expect, it } from "vitest";

const realm = JSON.parse(
  readFileSync(fileURLToPath(new URL("../../infra/keycloak/realm-sonstellation.json", import.meta.url)), "utf8"),
) as {
  clients: { clientId: string; description?: string }[];
  roles: { realm: { name: string; description?: string }[] };
};

describe("the realm every installation imports", () => {
  const described = [
    ...realm.clients.map((c) => ({ name: c.clientId, description: c.description })),
    ...realm.roles.realm.map((r) => ({ name: r.name, description: r.description })),
  ].filter((d): d is { name: string; description: string } => typeof d.description === "string");

  it("describes the clients the app uses", () => {
    expect(described.map((d) => d.name)).toEqual(expect.arrayContaining(["sonstellation-web", "sonstellation-setup"]));
  });

  it.each(described)("$name: at most 255 characters, no developer port, host or test tool", ({ description }) => {
    expect(description.length).toBeLessThanOrEqual(255);
    expect(description).not.toMatch(/(?<!ADR )\b\d{4,5}\b/); // a port; "ADR 0004" is a document
    expect(description).not.toMatch(/localhost|127\.0\.0\.1|playwright|provision-dev-users/i);
  });
});
