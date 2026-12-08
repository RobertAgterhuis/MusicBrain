// BFF (D-56): which sources are still being imported after setup was finished, for the notice on every page. Anonymous and names only.
// A failure is an empty list: a visitor never sees an error here, and the administrator has the "Source data" card.
import { pendingAdditions } from "@/lib/additions-server";

export const dynamic = "force-dynamic";

export async function GET(): Promise<Response> {
  const sources = await pendingAdditions();
  return Response.json({ sources: sources ?? [] }, { headers: { "Cache-Control": sources === null ? "no-store" : "private, max-age=15" } });
}
