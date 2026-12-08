// BFF: a natural-language question or an edited interpreted query (FR-080). Same-origin only; the body is capped and checked for its
// shape, then sent to the API, which reads and validates the query again before anything runs. The visitor's token goes along: a
// question is worked out with the asker's own AI key (D-57); without a token the API refuses a question and still runs an edited query.
// Answers are never cached.
import { apiBaseUrl } from "@/lib/api-server";
import { optionalBearer } from "@/lib/auth/bearer";
import { forwardHeaders, problem, readBodyCapped } from "@/lib/bff";
import { isSameSiteRequest } from "@/lib/narration";
import { MAX_QUERY_BYTES, queryBody, queryRefusal } from "@/lib/query";

export const dynamic = "force-dynamic";

const NO_STORE = { "Cache-Control": "no-store" };

export async function POST(request: Request): Promise<Response> {
  if (!isSameSiteRequest(request.headers)) return problem(403, "Questions are only asked from this site.");
  const text = await readBodyCapped(request, MAX_QUERY_BYTES);
  if (text === null) return problem(413, "Too large");
  let raw: unknown;
  try {
    raw = JSON.parse(text);
  } catch {
    return problem(400, "Invalid", "Send JSON.");
  }
  const body = queryBody(raw);
  if (typeof body === "string") return problem(400, "Invalid", body);

  let upstream: Response;
  try {
    upstream = await fetch(`${apiBaseUrl()}/api/v1/query`, {
      method: "POST",
      headers: { ...forwardHeaders(request), ...(await optionalBearer()), "Content-Type": "application/json", Accept: "application/json" },
      body: JSON.stringify(body),
      cache: "no-store",
      signal: request.signal,
    });
  } catch {
    return problem(502, "Questions unavailable");
  }

  if (upstream.status === 200) return Response.json(await upstream.json(), { headers: NO_STORE });
  // Known refusals keep their code (own key, cap, quota, provider) so the page can say what happened; everything else is generic.
  const detail: unknown = await upstream.json().catch(() => null);
  const code = typeof detail === "object" && detail !== null && "code" in detail ? (detail as { code: unknown }).code : null;
  const known = queryRefusal(upstream.status, code);
  if (known !== null) {
    return Response.json({ status: upstream.status, title: "Unavailable", code: known }, { status: upstream.status, headers: NO_STORE });
  }
  return problem(upstream.status === 400 ? 400 : 502, upstream.status === 400 ? "Invalid" : "Questions unavailable");
}
