// BFF for the first-run setup screen (D-49, D-52; ADR 0018 "Slice 4.2" and "Review of 4.2"): the browser's only way to the API's setup
// endpoints. Only straight from this computer under a loopback name (setup-access-v3, setup-host-v2), changes only from the page's own
// origin (setup-origin-v2), bodies at most 4 KB, never cached. A refusal is a 404, as in the API: there is nothing to discover. The API
// checks everything again.
import type { NextRequest } from "next/server";
import { problem, readBodyCapped } from "@/lib/bff";
import { clientIpHeader } from "@/lib/client-ip";
import { forgetAdditions } from "@/lib/additions-server";
import { forgetOpenPhase, isLocalSetupRequest, isTrustedSetupChange } from "@/lib/setup-server";

export const dynamic = "force-dynamic";

const MAX_BODY = 4096;
const NO_STORE = { "Cache-Control": "no-store" };
/** The setup operations the browser may call, by method and path under /api/setup/. */
const OPERATIONS = new Set([
  "GET progress",
  "POST probe",
  "POST start",
  "PUT wikimedia-contact",
  "PUT keys/anthropic",
  "POST admin",
  "POST finish",
]);
/** Upstream statuses passed on with their body; everything else becomes 502 so internals never leak. */
const PASS = new Set([200, 202, 204, 400, 404, 409, 429]);

type Context = { params: Promise<{ op: string[] }> };

async function handle(request: NextRequest, context: Context): Promise<Response> {
  const op = (await context.params).op.join("/");
  if (!OPERATIONS.has(`${request.method} ${op}`)) return problem(404, "Not found");
  if (!isLocalSetupRequest(request.headers)) return problem(404, "Not found");
  const changes = request.method !== "GET";
  if (changes && !isTrustedSetupChange(request.headers)) return problem(404, "Not found");

  const base = process.env.SONSTELLATION_API_URL;
  if (!base) return problem(503, "The API is not configured.");
  let body: string | undefined;
  if (changes) {
    const text = await readBodyCapped(request, MAX_BODY);
    if (text === null) return problem(413, "Too large");
    body = text === "" ? "{}" : text;
  }

  let upstream: Response;
  try {
    upstream = await fetch(new URL(`/api/v1/setup/${op}`, base), {
      method: request.method,
      headers: {
        ...clientIpHeader(request.headers),
        ...(changes ? { "Content-Type": "application/json" } : {}),
        Accept: "application/json",
      },
      body,
      cache: "no-store",
      redirect: "manual",
      signal: AbortSignal.timeout(10_000),
    });
  } catch {
    return problem(502, "The API is not reachable.");
  }

  if (!PASS.has(upstream.status)) return problem(502, "Setup is unavailable.");
  if (upstream.status === 204) {
    // D-56: setup was finished through this process. The next page must know it at once, and be told what is still being added.
    if (op === "finish") {
      forgetOpenPhase();
      forgetAdditions();
    }
    return new Response(null, { status: 204, headers: NO_STORE });
  }
  const text = await upstream.text();
  return new Response(text || null, {
    status: upstream.status,
    headers: { ...NO_STORE, "Content-Type": upstream.headers.get("content-type") ?? "application/json" },
  });
}

export const GET = handle;
export const POST = handle;
export const PUT = handle;
