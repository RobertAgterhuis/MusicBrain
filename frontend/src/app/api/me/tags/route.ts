// BFF: FR-094 — the visitor's tags with counts (suggestions in the tag editor).
import { problem } from "@/lib/bff";
import { relay, signedInApi } from "@/lib/me-bff";

export const dynamic = "force-dynamic";

export async function GET(request: Request): Promise<Response> {
  const g = await signedInApi(request, "tags");
  if ("error" in g) return g.error;
  try {
    const { data, error, response } = await g.api.GET("/api/v1/me/tags");
    return relay(response, data, error, "Tags");
  } catch {
    return problem(502, "Tags unavailable");
  }
}
