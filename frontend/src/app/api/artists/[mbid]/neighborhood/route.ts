// BFF: neighbourhood of an artist (FR-002, FR-013) with conditional requests passed through (If-None-Match → ETag / 304).
import { apiClient } from "@/lib/api-server";
import { optionalBearer } from "@/lib/auth/bearer";
import { forwardHeaders, intParam, mapUpstreamStatus, problem } from "@/lib/bff";
import { LENSES, normaliseMbid, type Lens } from "@/state/url-state";

export const dynamic = "force-dynamic";

export async function GET(request: Request, ctx: { params: Promise<{ mbid: string }> }): Promise<Response> {
  const mbid = normaliseMbid((await ctx.params).mbid);
  if (!mbid) return problem(400, "Invalid artist id", "mbid must be a MusicBrainz id (UUID).");
  const url = new URL(request.url);
  const rawLens = url.searchParams.get("lens") ?? "people";
  if (!(LENSES as readonly string[]).includes(rawLens)) return problem(400, "Invalid lens", "lens must be people, sound or credits.");
  const depth = intParam(url.searchParams.get("depth"), 1, 2, 1);
  if (depth === null) return problem(400, "Invalid depth", "depth must be 1 or 2.");
  const limit = intParam(url.searchParams.get("limit"), 1, 200, 40);
  if (limit === null) return problem(400, "Invalid limit", "limit must be an integer from 1 to 200.");

  const { data, response } = await apiClient().GET("/api/v1/artists/{mbid}/neighborhood", {
    params: { path: { mbid }, query: { depth, lens: rawLens as Lens, limit } },
    // D-60: the catalogue answers only somebody on the user list — the caller's own token goes along.
    headers: { ...forwardHeaders(request), ...(await optionalBearer()) },
    signal: request.signal,
  });
  const etag = response.headers.get("etag");
  const headers: Record<string, string> = { "Cache-Control": "private, no-cache" };
  if (etag) headers.ETag = etag;
  if (response.status === 304) return new Response(null, { status: 304, headers });
  if (!data) {
    const status = mapUpstreamStatus(response.status);
    return problem(status === 200 ? 502 : status, status === 404 ? "Artist not found" : "Neighbourhood failed");
  }
  return Response.json(data, { headers });
}
