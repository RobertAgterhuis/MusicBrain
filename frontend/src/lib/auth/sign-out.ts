// ADR 0004 §8: the end of a session — the session cookie cleared and a small page that continues to the provider's end-session endpoint
// (RP-initiated logout). The CSP rule form-action 'self' also covers redirects after a form post, so a 303 to Keycloak would be blocked.
import * as oidc from "openid-client";
import { NextResponse, type NextRequest } from "next/server";
import { oidcConfiguration, readSession, writeSession, type AuthEnv } from "@/lib/auth/session";

export async function endSessionPage(request: NextRequest, env: AuthEnv, returnTo: URL): Promise<NextResponse> {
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
