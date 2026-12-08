// D-58 / ADR 0004 amendment "Sign-in wall": keeping a session fresh in the proxy, for every request behind the wall.
//
// The realm rotates refresh tokens (a used one is revoked). A page fires several BFF calls and prefetches at once; if each refreshed on
// its own, all but one would be refused. So this process refreshes once per refresh token, and every request that still carries the old
// cookie gets the session that refresh produced — for as long as the old access token could still be in use. One process serves the
// self-hosted installation; with several instances behind a balancer each has its own memory and the rule falls back to "a refused
// refresh keeps a still-valid session" (refreshOrKeep, ADR 0004 §8).
//
// What is remembered is a session (tokens) per refresh token, in memory only, for at most SHARED_REFRESH_SECONDS, at most MAX_REMEMBERED.
import { accessToken, needsRefresh, REFRESH_MARGIN_SECONDS, refreshResult, type RefreshResult, type Session } from "@/lib/auth/session";

/** How long a refresh is remembered: longer than the refresh margin, so an old cookie that arrives later carries an expired access token. */
export const SHARED_REFRESH_SECONDS = 90;
const MAX_REMEMBERED = 2000;

type Remembered = { until: number; result: Promise<RefreshResult> };
const remembered = new Map<string, Remembered>();
let purgedAt = 0;

/** Tests only. */
export function resetSessionUpkeep(): void {
  remembered.clear();
  purgedAt = 0;
}

function purge(now: number): void {
  if (now - purgedAt < 1000) return;
  purgedAt = now;
  for (const [key, entry] of remembered) if (entry.until <= now) remembered.delete(key);
}

type Refresh = (session: Session) => Promise<RefreshResult>;

function shared(session: Session, key: string, now: number, refresh: Refresh): Promise<RefreshResult> {
  purge(now);
  const known = remembered.get(key);
  if (known && known.until > now) return known.result;
  const result = refresh(session).catch((): RefreshResult => ({ kind: "unavailable" }));
  if (known || remembered.size < MAX_REMEMBERED) {
    const entry: Remembered = { until: now + SHARED_REFRESH_SECONDS * 1000, result };
    remembered.set(key, entry);
    void result.then((settled) => {
      if (remembered.get(key) !== entry) return;
      // Not asked: the next request asks again. Refreshed: remembered only while the new session is itself outside the margin.
      if (settled.kind === "unavailable") remembered.delete(key);
      else if (settled.kind === "ok")
        entry.until = Math.min(entry.until, (settled.session.accessExpiresAt - REFRESH_MARGIN_SECONDS) * 1000);
    });
  }
  return result;
}

/**
 * The session a request goes on with, and what to do with the cookie: `new` — write the refreshed session; `clear` — the session has
 * ended; `none` — leave the cookie as it is (also when the provider could not be asked: the session may be good when it is back).
 * A refresh that fails keeps a session whose access token is still valid; once that has expired there is no session.
 */
export type Upkeep = { session: Session | null; write: "new" | "clear" | "none" };

export async function upkeep(session: Session, now: number = Date.now(), refresh: Refresh = refreshResult): Promise<Upkeep> {
  if (!needsRefresh(session, now)) return { session, write: "none" };
  const result: RefreshResult = session.refreshToken ? await shared(session, session.refreshToken, now, refresh) : { kind: "refused" };
  if (result.kind === "ok" && accessToken(result.session, now)) return { session: result.session, write: "new" };
  if (accessToken(session, now)) return { session, write: "none" };
  return { session: null, write: result.kind === "refused" ? "clear" : "none" };
}
