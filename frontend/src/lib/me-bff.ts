// BFF helpers for the visitor's own data (FR-092..FR-094): same-origin only, a signed-in session required, never cached, and only known
// API statuses passed on with generic text.
import { problem } from "@/lib/bff";
import { actionToken, meApi } from "@/lib/me-server";
import { isSameSiteRequest } from "@/lib/narration";

export const NO_STORE = { "Cache-Control": "private, no-store" };
const PASS = new Set([200, 201, 204, 400, 401, 404, 409]);

type Api = Awaited<ReturnType<typeof meApi>>;

export async function signedInApi(request: Request, what: string): Promise<{ api: Api } | { error: Response }> {
  if (!isSameSiteRequest(request.headers)) return { error: problem(403, "Only from this site.") };
  const token = await actionToken();
  if (!token) return { error: problem(401, `Sign in to keep ${what}`) };
  return { api: await meApi(token) };
}

/** Passes the API's answer on: data for 200/201, nothing for 204, a generic problem otherwise (field errors kept for 400). */
export function relay(response: Response, data: unknown, error: unknown, what: string): Response {
  const status = PASS.has(response.status) ? response.status : 502;
  if (status === 204) return new Response(null, { status, headers: NO_STORE });
  if (status === 200 || status === 201) return Response.json(data ?? null, { status, headers: NO_STORE });
  if (status === 400 && typeof error === "object" && error !== null && "errors" in error) {
    return Response.json({ status, title: "Invalid", errors: (error as { errors: unknown }).errors }, { status, headers: NO_STORE });
  }
  return problem(status, status === 409 ? "Already there" : status === 400 ? "Invalid" : `${what} unavailable`);
}
