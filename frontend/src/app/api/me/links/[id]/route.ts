// BFF: FR-093 — rename (PUT) or delete (DELETE) one of the visitor's personal links.
import { problem } from "@/lib/bff";
import { labelBody, uuid } from "@/lib/marks";
import { relay, signedInApi } from "@/lib/me-bff";

export const dynamic = "force-dynamic";

type Context = { params: Promise<{ id: string }> };

export async function PUT(request: Request, context: Context): Promise<Response> {
  const g = await signedInApi(request, "links");
  if ("error" in g) return g.error;
  const id = uuid((await context.params).id);
  const body = labelBody(await request.json().catch(() => null));
  if (!id) return problem(404, "Unknown link");
  if (!body) return problem(400, "Invalid label");
  try {
    const { error, response } = await g.api.PUT("/api/v1/me/links/{linkId}", { params: { path: { linkId: id } }, body });
    return relay(response, null, error, "Links");
  } catch {
    return problem(502, "Links unavailable");
  }
}

export async function DELETE(request: Request, context: Context): Promise<Response> {
  const g = await signedInApi(request, "links");
  if ("error" in g) return g.error;
  const id = uuid((await context.params).id);
  if (!id) return problem(404, "Unknown link");
  try {
    const { error, response } = await g.api.DELETE("/api/v1/me/links/{linkId}", { params: { path: { linkId: id } } });
    return relay(response, null, error, "Links");
  } catch {
    return problem(502, "Links unavailable");
  }
}
