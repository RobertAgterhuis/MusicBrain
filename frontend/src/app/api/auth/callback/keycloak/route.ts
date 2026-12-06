// ADR 0004 / D-29: the provider sends the browser back here with a code; we exchange it (PKCE, state and nonce checked by openid-client),
// seal the tokens into the session cookie and continue to where sign-in started. Errors never echo provider details to the browser.
import * as oidc from "openid-client";
import { NextResponse, type NextRequest } from "next/server";
import {
  authEnv,
  authFailure,
  callbackUrl,
  cookieOptions,
  loginCookie,
  oidcConfiguration,
  readLogin,
  sessionFrom,
  writeSession,
} from "@/lib/auth/session";
import { problem } from "@/lib/bff";

export const dynamic = "force-dynamic";

export async function GET(request: NextRequest): Promise<Response> {
  const env = authEnv();
  if (!env) return problem(503, "Sign-in is not configured.");
  const tx = await readLogin(request.cookies, env);
  if (!tx) return problem(400, "Sign-in expired or was started elsewhere. Please sign in again.");

  // The provider redirected to callbackUrl(env); rebuild that URL with the received query, whatever host the request arrived on.
  const current = callbackUrl(env);
  current.search = new URL(request.url).search;
  let tokens: Awaited<ReturnType<typeof oidc.authorizationCodeGrant>>;
  try {
    tokens = await oidc.authorizationCodeGrant(await oidcConfiguration(), current, {
      pkceCodeVerifier: tx.verifier,
      expectedState: tx.state,
      expectedNonce: tx.nonce,
      idTokenExpected: true,
    });
  } catch (error) {
    console.warn(authFailure("code exchange", error));
    const failed = problem(400, "Sign-in failed. Please try again.");
    failed.headers.append(
      "Set-Cookie",
      `${loginCookie(env)}=; Path=/; Max-Age=0; HttpOnly; SameSite=Lax${env.publicUrl.protocol === "https:" ? "; Secure" : ""}`,
    );
    return failed;
  }

  const response = NextResponse.redirect(new URL(tx.returnTo, env.publicUrl), 303);
  response.headers.set("Cache-Control", "no-store");
  response.cookies.set(loginCookie(env), "", cookieOptions(env, 0));
  await writeSession(response.cookies, env, sessionFrom(tokens));
  return response;
}
