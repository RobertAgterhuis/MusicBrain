// BFF: FR-091 — a signed-in visit to an artist page becomes a trail step (rule trail-session-v1 in the API). Signed out: nothing is recorded
// and nothing is sent. Same-origin only; the answer carries no data.
import { problem } from "@/lib/bff";
import { trailStep } from "@/lib/maps";
import { actionToken, meApi } from "@/lib/me-server";
import { isSameSiteRequest } from "@/lib/narration";

export const dynamic = "force-dynamic";

export async function POST(request: Request): Promise<Response> {
  if (!isSameSiteRequest(request.headers)) return problem(403, "Trail steps are only recorded from this site.");
  const step = trailStep(await request.json().catch(() => null));
  if (!step) return problem(400, "Invalid trail step");
  const token = await actionToken();
  if (!token) return new Response(null, { status: 204, headers: { "Cache-Control": "no-store" } });
  try {
    const { response } = await (await meApi(token)).POST("/api/v1/me/trail/steps", { body: step });
    const status = response.status === 200 ? 204 : response.status === 401 ? 401 : response.status === 400 ? 400 : 502;
    return status === 204
      ? new Response(null, { status, headers: { "Cache-Control": "no-store" } })
      : problem(status, "Trail step not recorded");
  } catch {
    return problem(502, "Trail step not recorded");
  }
}
