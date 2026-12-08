// Before a run (D-58: the suite runs signed in): forget the sessions an earlier run saved, so every worker signs in afresh (fixtures.ts),
// and say once when signed-in journeys cannot run here. Saved sessions live in e2e/.auth (git-ignored): sealed cookies, never a password.
import { rmSync } from "node:fs";
import { AUTH_DIR, signInUnavailable } from "./fixtures";

export default function globalSetup(): void {
  rmSync(AUTH_DIR, { recursive: true, force: true });
  const unavailable = signInUnavailable();
  if (unavailable) console.log(`Signed-in journeys are skipped: ${unavailable}.`);
}
