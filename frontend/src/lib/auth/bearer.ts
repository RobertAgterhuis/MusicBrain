// The visitor's access token for an API call that also works anonymously (narration, NL questions): with a session the quota is per
// user, without one the API charges the visitor's address bucket (NFR-08). Refreshes a token that is about to expire.
import { cookies } from "next/headers";
import { accessToken, authEnv, needsRefresh, readSession, refreshOrKeep, writeSession } from "@/lib/auth/session";

export async function optionalBearer(): Promise<Record<string, string>> {
  const env = authEnv();
  if (!env) return {};
  const jar = await cookies();
  let session = await readSession(jar, env);
  if (session && needsRefresh(session)) {
    session = await refreshOrKeep(session);
    await writeSession(jar, env, session);
  }

  const token = accessToken(session);
  return token ? { Authorization: `Bearer ${token}` } : {};
}
