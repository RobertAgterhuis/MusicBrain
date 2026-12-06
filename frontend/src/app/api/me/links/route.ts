// BFF: FR-093 — the visitor's personal links touching an artist (GET ?artist=) and creating one (POST).
import { problem } from "@/lib/bff";
import { linkBody, uuid } from "@/lib/marks";
import { relay, signedInApi } from "@/lib/me-bff";

export const dynamic = "force-dynamic";

export async function GET(request: Request): Promise<Response> {
  const g = await signedInApi(request, "links");
  if ("error" in g) return g.error;
  const artist = uuid(new URL(request.url).searchParams.get("artist"));
  if (!artist) return problem(400, "Invalid artist");
  try {
    const { data, error, response } = await g.api.GET("/api/v1/me/links", { params: { query: { artist } } });
    return relay(response, data, error, "Links");
  } catch {
    return problem(502, "Links unavailable");
  }
}

export async function POST(request: Request): Promise<Response> {
  const g = await signedInApi(request, "links");
  if ("error" in g) return g.error;
  const body = linkBody(await request.json().catch(() => null));
  if (!body) return problem(400, "Invalid link");
  try {
    const { data, error, response } = await g.api.POST("/api/v1/me/links", { body });
    return relay(response, data, error, "Links");
  } catch {
    return problem(502, "Links unavailable");
  }
}
