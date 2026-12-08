// Slice 4.9: a journey that needs somebody (back) on the installation's user list asks the developer command for it — the same one
// infra/keycloak/provision-dev-users.sh uses, refused outside Development — instead of editing a table. It finds the Keycloak account by
// its address through the invitations client, so it needs the built ingest host, ConnectionStrings__Sonstellation and
// SONSTELLATION_INVITATIONS_CLIENT_SECRET from .env, and a realm that has that client (infra/setup/add-invitations-client).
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

/** Puts the Keycloak account with this address on the user list with a role; an entry that exists stays as it is. */
export function listUser(address: string, role: "user" | "data-manager" | "administrator"): void {
  const run = spawnSync("dotnet", [INGEST, "list-user", address, role], {
    encoding: "utf8",
    timeout: 120_000,
    env: {
      ...process.env,
      DOTNET_ENVIRONMENT: "Development",
      Keycloak__AdminUrl: process.env.Keycloak__AdminUrl ?? `http://localhost:${process.env.KEYCLOAK_PORT ?? "8081"}`,
      Keycloak__InvitationsClientSecret: process.env.SONSTELLATION_INVITATIONS_CLIENT_SECRET,
    },
  });
  if (run.status !== 0) throw new Error(`list-user ${address} ${role} failed (${run.status}): ${run.stderr || run.stdout}`);
}
