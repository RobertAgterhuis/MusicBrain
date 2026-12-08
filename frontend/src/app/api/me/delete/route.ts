// NFR-06: "delete my account". A plain form post from the account page, same origin only, with the confirmation box ticked. The API removes
// every row the visitor owns (and queues the sign-in account for an administrator, D-42); then the session ends like a sign-out and the
// browser lands on the goodbye page. Any failure goes back to the account page with a message.
import { hasLocale } from "next-intl";
import type { NextRequest } from "next/server";
import { routing } from "@/i18n/routing";
import { authEnv } from "@/lib/auth/session";
import { endSessionPage } from "@/lib/auth/sign-out";
import { problem } from "@/lib/bff";
import { NO_STORE } from "@/lib/me-bff";
import { actionToken, meApi } from "@/lib/me-server";
import { deleteRefusal } from "@/lib/users";

const MAX_FORM = 4096;

export const dynamic = "force-dynamic";

export async function POST(request: NextRequest): Promise<Response> {
  const env = authEnv();
  if (!env) return problem(503, "Sign-in is not configured.");
  if (request.headers.get("origin") !== env.publicUrl.origin) return problem(403, "Only from this site.");
  const token = await actionToken();
  if (Number(request.headers.get("content-length") ?? MAX_FORM + 1) > MAX_FORM) return problem(413, "Too large");
  const form = await request.formData().catch(() => null);
  const asked = form?.get("locale");
  const locale = typeof asked === "string" && hasLocale(routing.locales, asked) ? asked : routing.defaultLocale;
  const back = (outcome: string) =>
    new Response(null, { status: 303, headers: { ...NO_STORE, Location: `/${locale}/me/account?delete=${outcome}` } });

  if (!token) return back("signedOut");
  if (form?.get("confirm") !== "on") return back("unconfirmed");
  const { response, error } = await (await meApi(token)).DELETE("/api/v1/me", {});
  // D-60: the only administrator cannot delete their account — nothing was deleted; the page says what to do first.
  if (response.status === 409) return back(deleteRefusal(error));
  if (response.status !== 204) return back("failed");
  return endSessionPage(request, env, new URL(`/${locale}/goodbye`, env.publicUrl));
}
