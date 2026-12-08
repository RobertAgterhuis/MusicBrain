// D-60 / D-64 (ADR 0021), server side of rule access-gate-v1: asks the API what the user list gives the session's token
// (GET /api/v1/access) and remembers the answer briefly.
//
// Remembered per access token, in this process's memory only, for ACCESS_MEMO_SECONDS: a page load fires a burst of BFF calls and
// prefetches, and each would otherwise cost a round trip before it starts. Ten seconds is long enough for that burst and short enough
// that "disabled" is seen on the next click; it is no security boundary either way — the API checks the list itself on every call, so
// within those seconds a disabled person gets the app's frame and 403s, never data. A new token (sign-in, refresh) is a new key, so
// nothing is carried from one session to another. Only a definite answer is kept: "could not ask" is asked again by the next request.
import { createSonstellationClient } from "@sonstellation/api-client";
import { NO_ACCESS, parseAccess, type Access } from "@/lib/access";

export const ACCESS_MEMO_SECONDS = 10;
const TIMEOUT_MS = 3000;
const MAX_REMEMBERED = 2000;

type Remembered = { until: number; answer: Promise<Access | null> };
const remembered = new Map<string, Remembered>();
let purgedAt = 0;

/** Tests only. */
export function resetAccessMemo(): void {
  remembered.clear();
  purgedAt = 0;
}

function purge(now: number): void {
  if (now - purgedAt < 1000) return;
  purgedAt = now;
  for (const [key, entry] of remembered) if (entry.until <= now) remembered.delete(key);
}

/**
 * One question to the API. 200 is the answer. 401 — the API does not accept a token the web tier holds a session for — is "no access":
 * the person gets the page with the sign-out button rather than a loop between sign-in and the app. Anything else is null.
 */
async function ask(token: string, extraHeaders: Record<string, string>): Promise<{ access: Access | null; definite: boolean }> {
  const base = process.env.SONSTELLATION_API_URL;
  if (!base) return { access: null, definite: false };
  try {
    const { data, response } = await createSonstellationClient({
      baseUrl: base,
      cache: "no-store",
      headers: { ...extraHeaders, Authorization: `Bearer ${token}` },
    }).GET("/api/v1/access", { signal: AbortSignal.timeout(TIMEOUT_MS) });
    // A 401 is no statement of the user list: shown as "no access", asked again next time.
    if (response.status === 401) return { access: NO_ACCESS, definite: false };
    const access = response.status === 200 ? parseAccess(data) : null;
    return { access, definite: access !== null };
  } catch {
    return { access: null, definite: false };
  }
}

export type AccessOptions = {
  /** Ask now, whatever is remembered (the no-access page itself: the truth decides who sees it). The new answer is remembered. */
  fresh?: boolean;
  now?: number;
};

/**
 * What the user list gives the caller with this access token; null when the API could not say. `extraHeaders` carries the visitor's
 * vouched address, so the question is charged to the visitor's own rate-limit partition (NFR-05).
 */
export function accessFor(token: string, extraHeaders: Record<string, string> = {}, options: AccessOptions = {}): Promise<Access | null> {
  const now = options.now ?? Date.now();
  purge(now);
  const known = remembered.get(token);
  if (!options.fresh && known && known.until > now) return known.answer;
  const asked = ask(token, extraHeaders);
  const answer = asked.then((settled) => settled.access);
  if (known || remembered.size < MAX_REMEMBERED) {
    const entry: Remembered = { until: now + ACCESS_MEMO_SECONDS * 1000, answer };
    remembered.set(token, entry);
    void asked.then((settled) => {
      if (!settled.definite && remembered.get(token) === entry) remembered.delete(token);
    });
  }
  return answer;
}
