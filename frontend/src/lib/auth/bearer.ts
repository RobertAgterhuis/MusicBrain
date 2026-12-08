// The caller's access token as an Authorization header for a server-side call to the API. Since D-60 / D-64 (ADR 0021) the API answers
// nothing but health, shared maps and setup without one: the user list is the gate, also for the catalogue. With the token the call also
// runs on that user's own AI key, cap and quota (D-57). Without a session the header is left out and the API answers 401 — the sign-in
// wall (lib/wall.ts) lets nobody without a session get this far, except on the open pages, which need no token.
import { cookies } from "next/headers";
import { accessToken, authEnv, getSession, needsRefresh, readSession, refreshOrKeep, writeSession } from "@/lib/auth/session";

const header = (token: string | null): Record<string, string> => (token ? { Authorization: `Bearer ${token}` } : {});

/** For route handlers and server actions, which may write cookies: refreshes a token that is about to expire. */
export async function optionalBearer(): Promise<Record<string, string>> {
  const env = authEnv();
  if (!env) return {};
  const jar = await cookies();
  let session = await readSession(jar, env);
  if (session && needsRefresh(session)) {
    session = await refreshOrKeep(session);
    await writeSession(jar, env, session);
  }

  return header(accessToken(session));
}

/** For server components, which cannot write cookies: the session as the proxy left it (it refreshes a token about to expire first). */
export async function pageBearer(): Promise<Record<string, string>> {
  return header(accessToken(await getSession()));
}
