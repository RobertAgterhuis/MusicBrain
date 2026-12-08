// The visitor's access token for an API call that answers with or without one (narration, NL questions): with a session the model call
// runs on that user's own AI key, cap and quota (D-57); without one the API makes no model call. Refreshes a token about to expire.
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
