// Backend-for-frontend helpers (CSP connect-src 'self'): validation at the boundary and a narrow mapping of upstream answers.
// No business logic: the API ranks, filters and decides; this layer only checks shapes and passes answers through.

/** Parses an optional integer query parameter within [min, max]; returns `fallback` when absent and null when invalid. */
export function intParam(raw: string | null, min: number, max: number, fallback: number): number | null {
  if (raw === null || raw === "") return fallback;
  if (!/^\d{1,4}$/.test(raw)) return null;
  const n = Number(raw);
  return n >= min && n <= max ? n : null;
}

export const MAX_QUERY_LENGTH = 100;

/** The search text as the API should see it: trimmed, 1..100 characters, no control characters. Null when invalid. */
export function searchText(raw: string | null): string | null {
  if (raw === null) return null;
  const q = raw.replace(/[\u0000-\u001f\u007f]/g, " ").trim();
  return q.length >= 1 && q.length <= MAX_QUERY_LENGTH ? q : null;
}

export function problem(status: number, title: string, detail?: string): Response {
  return Response.json(
    { type: "about:blank", title, status, ...(detail ? { detail } : {}) },
    { status, headers: { "Content-Type": "application/problem+json", "Cache-Control": "no-store" } },
  );
}

/** Upstream statuses passed through as-is; everything else becomes 502 so internals never leak to the browser. */
const PASS_THROUGH = new Set([200, 304, 400, 404, 429]);

export function mapUpstreamStatus(status: number): number {
  return PASS_THROUGH.has(status) ? status : 502;
}

/** Headers forwarded to the API: conditional requests (ETag) and the client's forwarding chain for rate limiting (NFR-05). */
export function forwardHeaders(request: Request): Record<string, string> {
  const out: Record<string, string> = {};
  const inm = request.headers.get("if-none-match");
  if (inm && inm.length <= 256) out["If-None-Match"] = inm;
  const xff = request.headers.get("x-forwarded-for");
  if (xff && xff.length <= 512) out["X-Forwarded-For"] = xff;
  return out;
}
