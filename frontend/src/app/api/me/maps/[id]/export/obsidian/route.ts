// FR-096: download one of the visitor's maps as an Obsidian vault. A plain form post (works without JavaScript): the ZIP comes back as an
// attachment; on any failure the browser goes back to the map with a message. Same-origin only, signed in, never cached.
import { hasLocale } from "next-intl";
import { routing } from "@/i18n/routing";
import { problem } from "@/lib/bff";
import { NO_STORE } from "@/lib/me-bff";
import { actionToken, MAP_ID, meApi } from "@/lib/me-server";
import { isSameSiteRequest } from "@/lib/narration";
import { vaultFileName } from "@/lib/vault";

const MAX_FORM = 4096;

export async function POST(request: Request, { params }: { params: Promise<{ id: string }> }) {
  const { id } = await params;
  if (!isSameSiteRequest(request.headers)) return problem(403, "Only from this site.");
  if (!MAP_ID.test(id)) return problem(404, "No such map");
  // Sign-in and size first: the form has two tiny fields, so nothing large is ever read (security review of slice 3.5).
  const token = await actionToken();
  if (Number(request.headers.get("content-length") ?? MAX_FORM + 1) > MAX_FORM) return problem(413, "Too large");
  const form = await request.formData().catch(() => null);
  const asked = form?.get("locale");
  const locale = typeof asked === "string" && hasLocale(routing.locales, asked) ? asked : routing.defaultLocale;
  const back = (outcome: string) =>
    new Response(null, { status: 303, headers: { ...NO_STORE, Location: `/${locale}/map/${id.toLowerCase()}?export=${outcome}` } });
  if (!token) return back("signedOut");
  const { response, data } = await (
    await meApi(token)
  ).POST("/api/v1/me/maps/{mapId}/export/obsidian", {
    params: { path: { mapId: id }, query: { locale, exportedAt: form?.get("reproducible") !== "on" } },
    parseAs: "arrayBuffer",
  });
  if (response.status !== 200 || !(data instanceof ArrayBuffer)) return back(response.status === 404 ? "notFound" : "failed");
  return new Response(data, {
    status: 200,
    headers: {
      ...NO_STORE,
      "Content-Type": "application/zip",
      "Content-Disposition": `attachment; filename="${vaultFileName(response.headers.get("content-disposition"))}"`,
      "X-Content-Type-Options": "nosniff",
    },
  });
}
