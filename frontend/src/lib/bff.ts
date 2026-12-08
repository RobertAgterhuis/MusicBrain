// Backend-for-frontend helpers (CSP connect-src 'self'): validation at the boundary and a narrow mapping of upstream answers.
// No business logic: the API ranks, filters and decides; this layer only checks shapes and passes answers through.
import { clientIpHeader } from "@/lib/client-ip";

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

/**
 * Upstream statuses passed through as-is; everything else becomes 502 so internals never leak to the browser. 401 and 403 are the API's
 * own "not you" (D-60: no session it accepts, or the user list gives the caller nothing) — the browser is told as much, in generic words.
 */
const PASS_THROUGH = new Set([200, 304, 400, 401, 403, 404, 429]);

export function mapUpstreamStatus(status: number): number {
  return PASS_THROUGH.has(status) ? status : 502;
}

/**
 * Headers forwarded to the API: conditional requests (ETag) and, for rate limiting (NFR-05), only the client address the trusted proxy
 * chain vouches for (see client-ip.ts) — never the caller's X-Forwarded-For as sent.
 */
export function forwardHeaders(request: Request): Record<string, string> {
  const out: Record<string, string> = { ...clientIpHeader(request.headers) };
  const inm = request.headers.get("if-none-match");
  if (inm && inm.length <= 256) out["If-None-Match"] = inm;
  return out;
}

/**
 * The request body as text, read as a stream and given up as soon as it passes `max` bytes (a missing or lying Content-Length cannot make
 * the server buffer more). Null when too large or not valid UTF-8.
 */
export async function readBodyCapped(request: Request, max: number): Promise<string | null> {
  const bytes = await readBytesCapped(request, max);
  if (bytes === null) return null;
  try {
    return new TextDecoder("utf-8", { fatal: true }).decode(bytes);
  } catch {
    return null;
  }
}

/** The request body as bytes, read as a stream and given up as soon as it passes `max` bytes. Null when too large. */
export async function readBytesCapped(request: Request, max: number): Promise<Uint8Array | null> {
  const declared = request.headers.get("content-length");
  if (declared !== null && !(Number(declared) <= max)) return null;
  if (!request.body) return new Uint8Array(0);
  const reader = request.body.getReader();
  const chunks: Uint8Array[] = [];
  let total = 0;
  for (;;) {
    const { done, value } = await reader.read();
    if (done) break;
    total += value.byteLength;
    if (total > max) {
      await reader.cancel();
      return null;
    }
    chunks.push(value);
  }
  const bytes = new Uint8Array(total);
  let offset = 0;
  for (const c of chunks) {
    bytes.set(c, offset);
    offset += c.byteLength;
  }
  return bytes;
}
