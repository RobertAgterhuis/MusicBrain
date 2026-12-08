// BFF: the catalogue's size for the landing footer (design 01, D-48). Behind the sign-in wall and the access gate like every catalogue
// read (D-60): asked with the caller's own token, kept only by the caller's own browser. A failure is "no counts", never an error a
// visitor could see — the footer then leaves them out.
import { getCatalogStats } from "@/lib/api-server";
import { optionalBearer } from "@/lib/auth/bearer";
import { CATALOG_STATS_MAX_AGE_SECONDS } from "@/lib/catalog-stats";
import { clientIpHeader } from "@/lib/client-ip";

export const dynamic = "force-dynamic";

export async function GET(request: Request): Promise<Response> {
  const stats = await getCatalogStats({ ...clientIpHeader(request.headers), ...(await optionalBearer()) });
  return Response.json(stats, {
    headers: { "Cache-Control": stats === null ? "no-store" : `private, max-age=${CATALOG_STATS_MAX_AGE_SECONDS}` },
  });
}
