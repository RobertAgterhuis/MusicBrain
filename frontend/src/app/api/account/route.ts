// FR-090: the header asks who is signed in. The name comes from the sealed session cookie; what the header may offer comes from the user
// list (D-60: GET /api/v1/access with the session's own token, remembered briefly — lib/access-server.ts). No token in the answer; the
// static landing page stays static because the header asks from the browser. Open to anyone (rule sign-in-wall-v1): without a session
// the answer is "signed out" and the API is not asked.
import { NextResponse } from "next/server";
import { accessFor } from "@/lib/access-server";
import { accountStatus } from "@/lib/auth/account";
import { accessToken, getSession } from "@/lib/auth/session";
import { clientIpHeader } from "@/lib/client-ip";

export const dynamic = "force-dynamic";

export async function GET(request: Request): Promise<Response> {
  const session = await getSession();
  const token = accessToken(session);
  const access = token ? await accessFor(token, clientIpHeader(request.headers)) : null;
  return NextResponse.json(accountStatus(session, access), { headers: { "Cache-Control": "private, no-store" } });
}
