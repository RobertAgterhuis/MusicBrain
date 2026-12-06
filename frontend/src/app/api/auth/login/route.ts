// ADR 0004 / D-29: start of the authorisation-code flow with PKCE, state and nonce kept in a short-lived sealed cookie.
import * as oidc from "openid-client";
import { NextResponse } from "next/server";
import { uiLocaleFor } from "@/lib/auth/account";
import { safeReturnTo } from "@/lib/auth/seal";
import { authEnv, authFailure, callbackUrl, oidcConfiguration, writeLogin } from "@/lib/auth/session";
import { problem } from "@/lib/bff";

export const dynamic = "force-dynamic";

export async function GET(request: Request): Promise<Response> {
  const env = authEnv();
  if (!env) return problem(503, "Sign-in is not configured.");
  const returnTo = safeReturnTo(new URL(request.url).searchParams.get("returnTo"), "/");
  let config: oidc.Configuration;
  try {
    config = await oidcConfiguration();
  } catch (error) {
    console.warn(authFailure("discovery", error));
    return problem(503, "The sign-in service is not reachable.");
  }

  const verifier = oidc.randomPKCECodeVerifier();
  const state = oidc.randomState();
  const nonce = oidc.randomNonce();
  const target = oidc.buildAuthorizationUrl(config, {
    redirect_uri: callbackUrl(env).href,
    scope: "openid profile",
    code_challenge: await oidc.calculatePKCECodeChallenge(verifier),
    code_challenge_method: "S256",
    state,
    nonce,
    // D-06: Keycloak's login pages in the language of the page sign-in started from.
    ui_locales: uiLocaleFor(returnTo),
  });
  const response = NextResponse.redirect(target, 302);
  response.headers.set("Cache-Control", "no-store");
  await writeLogin(response.cookies, env, { verifier, state, nonce, returnTo });
  return response;
}
