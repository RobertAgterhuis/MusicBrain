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
import { apiClient } from "@/lib/api-server";
import { problem } from "@/lib/bff";
import { clientIpHeader } from "@/lib/client-ip";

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

  // FR-090: the account exists from the first sign-in (the API creates it from the token's issuer and subject). Best effort: a slow or
  // unavailable API never blocks sign-in, because every personal call creates the account too.
  await ensureAccount(tokens.access_token, request.headers);

  const response = NextResponse.redirect(new URL(tx.returnTo, env.publicUrl), 303);
  response.headers.set("Cache-Control", "no-store");
  response.cookies.set(loginCookie(env), "", cookieOptions(env, 0));
  await writeSession(response.cookies, env, sessionFrom(tokens));
  return response;
}

async function ensureAccount(token: string, headers: Headers): Promise<void> {
  try {
    const { response } = await apiClient({ ...clientIpHeader(headers), Authorization: `Bearer ${token}` }).GET("/api/v1/me", {
      signal: AbortSignal.timeout(3000),
    });
    // 403: the user list gives this person nothing (D-60) — no account is made, and the proxy shows them the no-access page.
    if (!response.ok && response.status !== 403) console.warn(`Account check after sign-in answered ${response.status}.`);
  } catch {
    console.warn("Account check after sign-in failed; the first personal call will create the account.");
  }
}
