"use server";

// FR-091 / D-41 server actions for the owner's maps (Next.js checks that they come from this site's own pages). Each one refreshes the
// session when needed and calls the API with the owner's token; the API checks ownership (owner-access-v1, RLS) and validates.
import { revalidatePath } from "next/cache";
import { redirect } from "next/navigation";
import { mapName, MAX_MAP_DESCRIPTION } from "@/lib/maps";
import { actionToken, MAP_ID, meApi } from "@/lib/me-server";

export type MapActionState = { status: "idle" | "saved" | "invalid" | "conflict" | "signedOut" | "notFound" | "error" };

const LOCALE = /^(en|nl)$/;

function field(form: FormData, name: string): string {
  const value = form.get(name);
  return typeof value === "string" ? value : "";
}

function ids(form: FormData) {
  const mapId = field(form, "mapId").toLowerCase();
  const locale = field(form, "locale");
  return MAP_ID.test(mapId) && LOCALE.test(locale) ? { mapId, locale } : null;
}

function outcome(status: number): MapActionState {
  if (status === 204 || status === 200) return { status: "saved" };
  if (status === 400) return { status: "invalid" };
  if (status === 401) return { status: "signedOut" };
  if (status === 404) return { status: "notFound" };
  if (status === 409) return { status: "conflict" };
  return { status: "error" };
}

/** Rename / describe, or remove one artist: the whole map is sent back with the version it was loaded at (a stale one answers 409). */
export async function saveMap(_: MapActionState, form: FormData): Promise<MapActionState> {
  const target = ids(form);
  if (!target) return { status: "invalid" };
  const token = await actionToken();
  if (!token) return { status: "signedOut" };
  const api = await meApi(token);
  const current = await api.GET("/api/v1/me/maps/{mapId}", { params: { path: { mapId: target.mapId } } });
  if (!current.data) return outcome(current.response.status);
  const version = Number(field(form, "version"));
  const remove = field(form, "remove").toLowerCase();
  const name = form.has("name") ? mapName(field(form, "name")) : current.data.name;
  const description = form.has("description") ? field(form, "description").trim() : (current.data.description ?? "");
  if (!name || description.length > MAX_MAP_DESCRIPTION || !Number.isInteger(version)) return { status: "invalid" };
  const { response } = await api.PUT("/api/v1/me/maps/{mapId}", {
    params: { path: { mapId: target.mapId } },
    body: {
      name,
      description: description || null,
      artists: current.data.artists.map((a) => a.mbid.toLowerCase()).filter((a) => a !== remove),
      version,
    },
  });
  revalidatePath(`/${target.locale}/map/${target.mapId}`);
  return outcome(response.status);
}

export async function shareMap(_: MapActionState, form: FormData): Promise<MapActionState> {
  const target = ids(form);
  if (!target) return { status: "invalid" };
  const token = await actionToken();
  if (!token) return { status: "signedOut" };
  const api = await meApi(token);
  const { response } =
    field(form, "share") === "off"
      ? await api.DELETE("/api/v1/me/maps/{mapId}/share", { params: { path: { mapId: target.mapId } } })
      : await api.PUT("/api/v1/me/maps/{mapId}/share", { params: { path: { mapId: target.mapId } } });
  revalidatePath(`/${target.locale}/map/${target.mapId}`);
  return outcome(response.status);
}

export async function deleteMap(_: MapActionState, form: FormData): Promise<MapActionState> {
  const target = ids(form);
  if (!target) return { status: "invalid" };
  const token = await actionToken();
  if (!token) return { status: "signedOut" };
  const { response } = await (await meApi(token)).DELETE("/api/v1/me/maps/{mapId}", { params: { path: { mapId: target.mapId } } });
  if (response.status !== 204) return outcome(response.status);
  revalidatePath(`/${target.locale}/me/maps`);
  redirect(`/${target.locale}/me/maps`);
}

/** Keep a trail as a map and open it. */
export async function keepTrail(_: MapActionState, form: FormData): Promise<MapActionState> {
  const trailId = field(form, "trailId").toLowerCase();
  const locale = field(form, "locale");
  const name = mapName(field(form, "name"));
  if (!MAP_ID.test(trailId) || !LOCALE.test(locale) || !name) return { status: "invalid" };
  const token = await actionToken();
  if (!token) return { status: "signedOut" };
  const { data, response } = await (
    await meApi(token)
  ).POST("/api/v1/me/trails/{trailId}/keep", {
    params: { path: { trailId } },
    body: { name, description: null },
  });
  if (!data) return outcome(response.status);
  redirect(`/${locale}/map/${data.id}`);
}
