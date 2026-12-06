// NFR-06: "download my data" — a plain form post from the account page; the ZIP comes back as an attachment and the page stays. Same-origin
// only, signed in, never cached; any failure goes back to the account page with a message.
import { hasLocale } from "next-intl";
import { routing } from "@/i18n/routing";
import { problem } from "@/lib/bff";
import { NO_STORE } from "@/lib/me-bff";
import { actionToken, meApi } from "@/lib/me-server";
import { isSameSiteRequest } from "@/lib/narration";

const MAX_FORM = 4096;

export async function POST(request: Request): Promise<Response> {
  if (!isSameSiteRequest(request.headers)) return problem(403, "Only from this site.");
  const token = await actionToken();
  if (Number(request.headers.get("content-length") ?? MAX_FORM + 1) > MAX_FORM) return problem(413, "Too large");
  const form = await request.formData().catch(() => null);
  const asked = form?.get("locale");
  const locale = typeof asked === "string" && hasLocale(routing.locales, asked) ? asked : routing.defaultLocale;
  const back = (outcome: string) =>
    new Response(null, { status: 303, headers: { ...NO_STORE, Location: `/${locale}/me/account?export=${outcome}` } });

  if (!token) return back("signedOut");
  const { response, data } = await (await meApi(token)).POST("/api/v1/me/export", { parseAs: "arrayBuffer" });
  if (response.status !== 200 || !(data instanceof ArrayBuffer)) return back("failed");
  return new Response(data, {
    status: 200,
    headers: {
      ...NO_STORE,
      "Content-Type": "application/zip",
      "Content-Disposition": 'attachment; filename="sonstellation-my-data.zip"',
      "X-Content-Type-Options": "nosniff",
    },
  });
}
