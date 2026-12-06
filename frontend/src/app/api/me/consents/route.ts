// FR-111: give or withdraw AI consent for one scope. A plain form post from the "AI and your notes" page (works without JavaScript), same
// origin only, at most 4 KB; then back to that page with the outcome. Withdrawing also deletes the narrations made with the visitor's data.
import { hasLocale } from "next-intl";
import type { NextRequest } from "next/server";
import { routing } from "@/i18n/routing";
import { authEnv } from "@/lib/auth/session";
import { problem } from "@/lib/bff";
import { consentAction } from "@/lib/consent";
import { NO_STORE } from "@/lib/me-bff";
import { actionToken, meApi } from "@/lib/me-server";

const MAX_FORM = 4096;

export const dynamic = "force-dynamic";

export async function POST(request: NextRequest): Promise<Response> {
  const env = authEnv();
  if (!env) return problem(503, "Sign-in is not configured.");
  if (request.headers.get("origin") !== env.publicUrl.origin) return problem(403, "Only from this site.");
  if (!(Number(request.headers.get("content-length") ?? MAX_FORM + 1) <= MAX_FORM)) return problem(413, "Too large");
  const form = await request.formData().catch(() => null);
  const asked = form?.get("locale");
  const locale = typeof asked === "string" && hasLocale(routing.locales, asked) ? asked : routing.defaultLocale;
  const back = (outcome: string) =>
    new Response(null, { status: 303, headers: { ...NO_STORE, Location: `/${locale}/me/ai?consent=${outcome}` } });

  const action = consentAction(form?.get("scope"), form?.get("action"));
  if (!action) return back("failed");
  const token = await actionToken();
  if (!token) return back("signedOut");
  try {
    const api = await meApi(token);
    const params = { params: { path: { scope: action.scope } } };
    const { response } = action.grant
      ? await api.PUT("/api/v1/me/consents/{scope}", params)
      : await api.DELETE("/api/v1/me/consents/{scope}", params);
    return back(response.status === 200 ? (action.grant ? "granted" : "revoked") : "failed");
  } catch {
    return back("failed");
  }
}
