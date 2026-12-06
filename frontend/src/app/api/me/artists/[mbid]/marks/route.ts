// BFF: FR-094 — the visitor's favourite flag and tags on an artist (GET, PUT replaces both).
import { problem } from "@/lib/bff";
import { marksBody, uuid } from "@/lib/marks";
import { relay, signedInApi } from "@/lib/me-bff";

export const dynamic = "force-dynamic";

type Context = { params: Promise<{ mbid: string }> };

export async function GET(request: Request, context: Context): Promise<Response> {
  const g = await signedInApi(request, "tags");
  if ("error" in g) return g.error;
  const mbid = uuid((await context.params).mbid);
  if (!mbid) return problem(404, "Unknown artist");
  try {
    const { data, error, response } = await g.api.GET("/api/v1/me/artists/{mbid}/marks", { params: { path: { mbid } } });
    return relay(response, data, error, "Tags");
  } catch {
    return problem(502, "Tags unavailable");
  }
}

export async function PUT(request: Request, context: Context): Promise<Response> {
  const g = await signedInApi(request, "tags");
  if ("error" in g) return g.error;
  const mbid = uuid((await context.params).mbid);
  const body = marksBody(await request.json().catch(() => null));
  if (!mbid) return problem(404, "Unknown artist");
  if (!body) return problem(400, "Invalid tags");
  try {
    const { data, error, response } = await g.api.PUT("/api/v1/me/artists/{mbid}/marks", { params: { path: { mbid } }, body });
    return relay(response, data, error, "Tags");
  } catch {
    return problem(502, "Tags unavailable");
  }
}
