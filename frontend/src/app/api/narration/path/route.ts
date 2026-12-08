// BFF: grounded narration of a route (FR-052, AI-07), streamed as server-sent events. The browser calls this same-origin route (CSP
// connect-src 'self'); the API stays private. The stream is passed through untouched: the API has already validated every segment.
// The visitor's token goes along: a new story runs on the asker's own AI key and cap (D-57). Without a token the API only serves a
// story told before and otherwise refuses with sign_in_required; no key is ever held or added here.
import { apiBaseUrl } from "@/lib/api-server";
import { optionalBearer } from "@/lib/auth/bearer";
import { forwardHeaders, mapUpstreamStatus, problem } from "@/lib/bff";
import { isSameSiteRequest, narrationQuery } from "@/lib/narration";

export const dynamic = "force-dynamic";

export async function GET(request: Request): Promise<Response> {
  if (!isSameSiteRequest(request.headers)) return problem(403, "Narration is only started from this site.");
  const query = narrationQuery(new URL(request.url).searchParams);
  if (typeof query === "string") return problem(400, "Invalid route", query);

  let upstream: Response;
  try {
    upstream = await fetch(`${apiBaseUrl()}/api/v1/narration/path?${query}`, {
      headers: { ...forwardHeaders(request), ...(await optionalBearer()), Accept: "text/event-stream" },
      cache: "no-store",
      // The browser leaving cancels the upstream call, so the API stops the model and settles the ledger.
      signal: request.signal,
    });
  } catch {
    return problem(502, "Narration unavailable");
  }

  if (upstream.status !== 200 || !upstream.body || !upstream.headers.get("content-type")?.startsWith("text/event-stream")) {
    await upstream.body?.cancel();
    const status = mapUpstreamStatus(upstream.status);
    return problem(status === 200 ? 502 : status, status === 404 ? "Artist not found" : "Narration failed");
  }

  return new Response(upstream.body, {
    headers: {
      "Content-Type": "text/event-stream; charset=utf-8",
      // no-transform: Next's response compression would otherwise buffer the stream until it ends.
      "Cache-Control": "no-store, no-transform",
      "X-Accel-Buffering": "no",
    },
  });
}
