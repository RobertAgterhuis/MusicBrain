// ADR 0004 §8: sign-out clears the session cookie and ends the Keycloak session (RP-initiated logout). POST only, same origin only:
// a cross-site page cannot sign a visitor out. The answer is a small page that continues to the provider: the CSP rule form-action 'self'
// also covers redirects after a form post, so a 303 to Keycloak would be blocked, and widening form-action is not needed for this.
import * as oidc from "openid-client";
import { NextResponse, type NextRequest } from "next/server";
import { safeReturnTo } from "@/lib/auth/seal";
import { authEnv, oidcConfiguration, readSession, writeSession } from "@/lib/auth/session";
import { problem } from "@/lib/bff";

export const dynamic = "force-dynamic";

export async function POST(request: NextRequest): Promise<Response> {
  const env = authEnv();
  if (!env) return problem(503, "Sign-in is not configured.");
  if (request.headers.get("origin") !== env.publicUrl.origin) return problem(403, "Cross-site sign-out refused.");

  const form = await request.formData().catch(() => null);
  const returnTo = new URL(safeReturnTo(form?.get("returnTo")?.toString(), "/"), env.publicUrl);
  const session = await readSession(request.cookies, env);
  let target: URL = returnTo;
  if (session?.idToken) {
    try {
      target = oidc.buildEndSessionUrl(await oidcConfiguration(), {
        id_token_hint: session.idToken,
        post_logout_redirect_uri: returnTo.href,
      });
    } catch {
      target = returnTo;
    }
  }

  const href = escapeHtml(target.href);
  const response = new NextResponse(
    `<!doctype html><html lang="en"><head><meta charset="utf-8"><meta http-equiv="refresh" content="0;url=${href}">` +
      `<title>Signing out</title></head><body><p><a href="${href}">Continue signing out</a></p></body></html>`,
    { status: 200, headers: { "Content-Type": "text/html; charset=utf-8", "Cache-Control": "no-store" } },
  );
  await writeSession(response.cookies, env, null);
  return response;
}

function escapeHtml(value: string): string {
  return value.replace(/&/g, "&amp;").replace(/"/g, "&quot;").replace(/</g, "&lt;").replace(/>/g, "&gt;");
}
