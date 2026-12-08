// Slice 4.9: a journey that needs somebody (back) on the installation's user list asks the developer command for it — the same one
// infra/keycloak/provision-dev-users.sh uses, refused outside Development — instead of editing a table. It finds the Keycloak account by
// its address through the invitations client, so it needs the built ingest host, ConnectionStrings__Sonstellation and
// SONSTELLATION_INVITATIONS_CLIENT_SECRET from .env, and a realm that has that client (infra/setup/add-invitations-client).
//
// The command is idempotent and also records the address on an entry of that account that has none (an account adopted from before the
// user list, rule list-address-v1) — so a journey that needs to find somebody by address on the screen calls it first.
import { spawnSync } from "node:child_process";
import { existsSync } from "node:fs";
import path from "node:path";

const INGEST = path.resolve(__dirname, "../../backend/src/Sonstellation.Ingest/bin/Release/net11.0/Sonstellation.Ingest.dll");

/** Why the user list cannot be reached from here, or null when it can. */
export function userListUnavailable(): string | null {
  if (!existsSync(INGEST)) return "needs the built ingest host (dotnet build backend/Sonstellation.slnx -c Release)";
  const missing = ["ConnectionStrings__Sonstellation", "SONSTELLATION_INVITATIONS_CLIENT_SECRET"].filter((name) => !process.env[name]);
  return missing.length > 0 ? `needs ${missing.join(", ")} from .env` : null;
}

/**
 * Where the developer command reaches Keycloak. A name that is set to nothing counts as not set (`||`, not `??`): a developer's .env may
 * hold `KEYCLOAK_PORT=`, and "http://localhost:" would be port 80 — whatever answers there.
 */
export function keycloakAdminUrl(env: Record<string, string | undefined> = process.env): string {
  return env.Keycloak__AdminUrl || `http://localhost:${env.KEYCLOAK_PORT || "8081"}`;
}

/** Puts the Keycloak account with this address on the user list with a role; an entry that exists keeps its role unless this one is higher. */
export function listUser(address: string, role: "user" | "data-manager" | "administrator"): void {
  const run = spawnSync("dotnet", [INGEST, "list-user", address, role], {
    encoding: "utf8",
    timeout: 120_000,
    env: {
      ...process.env,
      DOTNET_ENVIRONMENT: "Development",
      Keycloak__AdminUrl: keycloakAdminUrl(),
      Keycloak__InvitationsClientSecret: process.env.SONSTELLATION_INVITATIONS_CLIENT_SECRET,
    },
  });
  if (run.status !== 0) throw new Error(`list-user ${address} ${role} failed (${run.status}): ${run.stderr || run.stdout}`);
}
