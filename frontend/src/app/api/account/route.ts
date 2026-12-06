// FR-090: the header asks who is signed in. Read from the sealed session cookie only (no API call, no token in the answer); the static
// landing page stays static because the header asks from the browser.
import { NextResponse } from "next/server";
import { accountStatus } from "@/lib/auth/account";
import { getSession } from "@/lib/auth/session";

export const dynamic = "force-dynamic";

export async function GET(): Promise<Response> {
  return NextResponse.json(accountStatus(await getSession()), { headers: { "Cache-Control": "private, no-store" } });
}
