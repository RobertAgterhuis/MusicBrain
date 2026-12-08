// BFF: artist typeahead (FR-001). The browser calls this same-origin route (CSP connect-src 'self'); the API stays private.
import { apiClient } from "@/lib/api-server";
import { optionalBearer } from "@/lib/auth/bearer";
import { forwardHeaders, intParam, mapUpstreamStatus, problem, searchText } from "@/lib/bff";

export const dynamic = "force-dynamic";

export async function GET(request: Request): Promise<Response> {
  const url = new URL(request.url);
  const q = searchText(url.searchParams.get("q"));
  if (q === null) return problem(400, "Invalid search text", "q must be 1–100 characters.");
  const limit = intParam(url.searchParams.get("limit"), 1, 20, 8);
  if (limit === null) return problem(400, "Invalid limit", "limit must be an integer from 1 to 20.");

  const { data, response } = await apiClient().GET("/api/v1/search", {
    params: { query: { q, limit } },
    // D-60: the catalogue answers only somebody on the user list — the caller's own token goes along.
    headers: { ...forwardHeaders(request), ...(await optionalBearer()) },
    signal: request.signal,
  });
  if (!data) {
    const status = mapUpstreamStatus(response.status);
    return problem(status === 200 ? 502 : status, "Search failed");
  }
  return Response.json(data, { headers: { "Cache-Control": "private, max-age=30" } });
}
