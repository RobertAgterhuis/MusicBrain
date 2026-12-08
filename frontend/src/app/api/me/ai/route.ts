// D-57: set, replace or remove the visitor's own AI key, or set their monthly cap. A plain form post from the "AI and your key" page
// (works without JavaScript), same origin only, at most 4 KB; then back to that page with the outcome. The key goes straight on to the
// API, which stores it encrypted for this account alone; it is never logged, never echoed and never part of the redirect.
import { hasLocale } from "next-intl";
import type { NextRequest } from "next/server";
import { routing } from "@/i18n/routing";
import { authEnv } from "@/lib/auth/session";
import { problem } from "@/lib/bff";
import { NO_STORE } from "@/lib/me-bff";
import { actionToken, meApi } from "@/lib/me-server";
import { ownAiAction, type OwnAiOutcome } from "@/lib/own-ai";

const MAX_FORM = 4096;

export const dynamic = "force-dynamic";

export async function POST(request: NextRequest): Promise<Response> {
  const env = authEnv();
  if (!env) return problem(503, "Sign-in is not configured.");
  // The Origin header is required and must be this site: a form on another site cannot plant a key (or remove one) in a visitor's account.
  if (request.headers.get("origin") !== env.publicUrl.origin) return problem(403, "Only from this site.");
  const site = request.headers.get("sec-fetch-site");
  if (site !== null && site !== "same-origin") return problem(403, "Only from this site.");
  if (!(Number(request.headers.get("content-length") ?? MAX_FORM + 1) <= MAX_FORM)) return problem(413, "Too large");
  const form = await request.formData().catch(() => null);
  const asked = form?.get("locale");
  const locale = typeof asked === "string" && hasLocale(routing.locales, asked) ? asked : routing.defaultLocale;
  const back = (outcome: OwnAiOutcome, anchor: "key" | "cap") =>
    new Response(null, { status: 303, headers: { ...NO_STORE, Location: `/${locale}/me/ai?ai=${outcome}#${anchor}` } });

  const action = ownAiAction(form?.get("action"), form?.get("key"), form?.get("cap"));
  const anchor = form?.get("action") === "setCap" ? "cap" : "key";
  if (typeof action === "string") return back(action, anchor);
  const token = await actionToken();
  if (!token) return back("signedOut", anchor);
  try {
    const api = await meApi(token);
    switch (action.kind) {
      case "setKey": {
        const { response } = await api.PUT("/api/v1/me/ai/key", { body: { key: action.key } });
        return back(response.status === 200 ? "keySaved" : response.status === 400 ? "keyInvalid" : failure(response.status), "key");
      }
      case "removeKey": {
        const { response } = await api.DELETE("/api/v1/me/ai/key", {});
        return back(response.status === 200 ? "keyRemoved" : failure(response.status), "key");
      }
      case "setCap": {
        const { response } = await api.PUT("/api/v1/me/ai/cap", { body: { monthlyCapEur: action.cap } });
        return back(response.status === 200 ? "capSaved" : response.status === 400 ? "capInvalid" : failure(response.status), "cap");
      }
    }
  } catch {
    return back("failed", anchor);
  }
}

function failure(status: number): OwnAiOutcome {
  return status === 401 ? "signedOut" : "failed";
}
