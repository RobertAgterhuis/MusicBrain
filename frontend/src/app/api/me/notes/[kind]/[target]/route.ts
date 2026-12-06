// BFF: FR-092 — the visitor's own note on an artist, release group or relation (GET, PUT, DELETE; GET ?history=1 for the versions).
// Same-origin only, never cached; the API validates (note-v1) and checks ownership (owner-access-v1, RLS).
import { problem } from "@/lib/bff";
import { actionToken, meApi } from "@/lib/me-server";
import { isSameSiteRequest } from "@/lib/narration";
import { noteBody, noteTarget } from "@/lib/notes";

export const dynamic = "force-dynamic";

type Context = { params: Promise<{ kind: string; target: string }> };
const NO_STORE = { "Cache-Control": "private, no-store" };
const PASS = new Set([200, 204, 400, 401, 404, 409]);

async function prepare(request: Request, context: Context) {
  if (!isSameSiteRequest(request.headers)) return { error: problem(403, "Only from this site.") };
  const { kind, target } = await context.params;
  const t = noteTarget(kind, target);
  if (!t) return { error: problem(404, "Unknown note target") };
  const token = await actionToken();
  if (!token) return { error: problem(401, "Sign in to keep notes") };
  return { api: await meApi(token), path: { kind: t.kind, target: t.target } };
}

async function relay(response: Response, data: unknown): Promise<Response> {
  const status = PASS.has(response.status) ? response.status : 502;
  if (status === 204) return new Response(null, { status, headers: NO_STORE });
  if (status === 200) return Response.json(data, { headers: NO_STORE });
  return problem(status, status === 409 ? "The note changed meanwhile" : status === 400 ? "Invalid note" : "Note unavailable");
}

export async function GET(request: Request, context: Context): Promise<Response> {
  const p = await prepare(request, context);
  if ("error" in p) return p.error!;
  try {
    const params = { params: { path: p.path } };
    const result =
      new URL(request.url).searchParams.get("history") === "1"
        ? await p.api.GET("/api/v1/me/notes/{kind}/{target}/history", params)
        : await p.api.GET("/api/v1/me/notes/{kind}/{target}", params);
    return relay(result.response, result.data);
  } catch {
    return problem(502, "Note unavailable");
  }
}

export async function PUT(request: Request, context: Context): Promise<Response> {
  const p = await prepare(request, context);
  if ("error" in p) return p.error!;
  const body = noteBody(await request.json().catch(() => null));
  if (!body) return problem(400, "Invalid note");
  try {
    const { data, response } = await p.api.PUT("/api/v1/me/notes/{kind}/{target}", { params: { path: p.path }, body });
    return relay(response, data);
  } catch {
    return problem(502, "Note unavailable");
  }
}

export async function DELETE(request: Request, context: Context): Promise<Response> {
  const p = await prepare(request, context);
  if ("error" in p) return p.error!;
  const version = Number(new URL(request.url).searchParams.get("version"));
  if (!Number.isInteger(version) || version < 1) return problem(400, "The version you loaded is required");
  try {
    const { response } = await p.api.DELETE("/api/v1/me/notes/{kind}/{target}", { params: { path: p.path, query: { version } } });
    return relay(response, null);
  } catch {
    return problem(502, "Note unavailable");
  }
}
