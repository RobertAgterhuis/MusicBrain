// BFF: FR-091 "Add to map" on the artist page — the visitor's maps (names only) and adding the current artist to one of them or to a new
// map. Same-origin only, never cached; the API checks ownership and validates.
import { problem } from "@/lib/bff";
import { addToMap, withArtist } from "@/lib/maps";
import { actionToken, meApi } from "@/lib/me-server";
import { isSameSiteRequest } from "@/lib/narration";

export const dynamic = "force-dynamic";

const NO_STORE = { "Cache-Control": "private, no-store" };

export async function GET(request: Request): Promise<Response> {
  if (!isSameSiteRequest(request.headers)) return problem(403, "Only from this site.");
  const token = await actionToken();
  if (!token) return problem(401, "Sign in to keep maps");
  try {
    const { data, response } = await (await meApi(token)).GET("/api/v1/me/maps");
    if (!data) return problem(response.status === 401 ? 401 : 502, "Maps unavailable");
    return Response.json(
      data.map((m) => ({ id: m.id, name: m.name, nodeCount: m.nodeCount })),
      { headers: NO_STORE },
    );
  } catch {
    return problem(502, "Maps unavailable");
  }
}

export async function POST(request: Request): Promise<Response> {
  if (!isSameSiteRequest(request.headers)) return problem(403, "Only from this site.");
  const add = addToMap(await request.json().catch(() => null));
  if (!add) return problem(400, "Invalid request");
  const token = await actionToken();
  if (!token) return problem(401, "Sign in to keep maps");
  try {
    const api = await meApi(token);
    if ("name" in add) {
      const { data, response } = await api.POST("/api/v1/me/maps", {
        body: { name: add.name, description: null, artists: [add.artist], version: null },
      });
      return data
        ? Response.json({ mapId: data.id }, { status: 201, headers: NO_STORE })
        : problem(statusOf(response.status), "Map not created");
    }

    const current = await api.GET("/api/v1/me/maps/{mapId}", { params: { path: { mapId: add.mapId } } });
    if (!current.data) return problem(statusOf(current.response.status), "Map not found");
    const map = current.data;
    const { response } = await api.PUT("/api/v1/me/maps/{mapId}", {
      params: { path: { mapId: add.mapId } },
      body: {
        name: map.name,
        description: map.description,
        artists: withArtist(
          map.artists.map((a) => a.mbid),
          add.artist,
        ),
        version: map.version,
      },
    });
    return response.status === 204
      ? Response.json({ mapId: add.mapId }, { headers: NO_STORE })
      : problem(statusOf(response.status), "Map not changed");
  } catch {
    return problem(502, "Map not changed");
  }
}

function statusOf(status: number): number {
  return [400, 401, 404, 409].includes(status) ? status : 502;
}
