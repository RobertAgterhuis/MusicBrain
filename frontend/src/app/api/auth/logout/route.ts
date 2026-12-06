// ADR 0004 §8: sign-out clears the session cookie and ends the Keycloak session (RP-initiated logout). POST only, same origin only:
// a cross-site page cannot sign a visitor out. The answer is a small page that continues to the provider (lib/auth/sign-out.ts).
import type { NextRequest } from "next/server";
import { safeReturnTo } from "@/lib/auth/seal";
import { authEnv } from "@/lib/auth/session";
import { endSessionPage } from "@/lib/auth/sign-out";
import { problem } from "@/lib/bff";

export const dynamic = "force-dynamic";

export async function POST(request: NextRequest): Promise<Response> {
  const env = authEnv();
  if (!env) return problem(503, "Sign-in is not configured.");
  if (request.headers.get("origin") !== env.publicUrl.origin) return problem(403, "Cross-site sign-out refused.");

  const form = await request.formData().catch(() => null);
  return endSessionPage(request, env, new URL(safeReturnTo(form?.get("returnTo")?.toString(), "/"), env.publicUrl));
}
