// BFF (D-56): which sources are still being imported after setup was finished, for the notice on every page. Names only; behind the
// sign-in wall and the access gate, asked with the caller's own token (D-60). A failure is an empty list: a visitor never sees an error
// here, and whoever may update the data has the "Source data" card.
import { pendingAdditions } from "@/lib/additions-server";
import { optionalBearer } from "@/lib/auth/bearer";

export const dynamic = "force-dynamic";

export async function GET(): Promise<Response> {
  const sources = await pendingAdditions(await optionalBearer());
  return Response.json({ sources: sources ?? [] }, { headers: { "Cache-Control": sources === null ? "no-store" : "private, max-age=15" } });
}
