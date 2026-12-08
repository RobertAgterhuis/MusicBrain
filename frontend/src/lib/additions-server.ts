// D-56, server side of the "still adding data" notice: one read of GET /api/v1/catalog/additions shared by all visitors for ten seconds.
// The answer is the same for everybody with access and holds names only (rule data-additions-v1). null = the API is
// unset, down, slow or answered something else; that is never kept, so the next request asks again. Before setup is completed nothing
// is asked and nothing is kept: "nothing pending" from before Finish must not be what the first page after Finish is told.
import { createSonstellationClient } from "@sonstellation/api-client";
import { parseAdditions, type AdditionSource } from "@/lib/additions";
import { installationPhase } from "@/lib/setup-server";

const MEMO_MS = 10_000;
let memo: { at: number; answer: Promise<AdditionSource[] | null> } | null = null;

/** Forget the shared answer: when Finish succeeds (the setup route), and in tests. */
export function forgetAdditions(): void {
  memo = null;
}

async function read(callerHeaders: Record<string, string>): Promise<AdditionSource[] | null> {
  const base = process.env.SONSTELLATION_API_URL;
  if (!base) return null;
  try {
    const { data } = await createSonstellationClient({ baseUrl: base, cache: "no-store", headers: callerHeaders }).GET(
      "/api/v1/catalog/additions",
      { signal: AbortSignal.timeout(3000) },
    );
    return data && Array.isArray(data.sources) ? parseAdditions(data) : null;
  } catch {
    return null;
  }
}

/**
 * `callerHeaders`: the asking visitor's own token (D-60: the API answers only somebody on the user list). The answer is shared for ten
 * seconds among the visitors who reach this — the proxy lets through only sessions the user list gives access (rule access-gate-v1),
 * and the answer is the same for all of them. A caller the API refuses gets null, which is never kept.
 */
export async function pendingAdditions(
  callerHeaders: Record<string, string> = {},
  now: number = Date.now(),
): Promise<AdditionSource[] | null> {
  // Not completed (or nobody can say): there is no "after setup" yet. Null, so the browser keeps nothing either.
  if ((await installationPhase(now)) !== "completed") return null;
  if (memo && now - memo.at < MEMO_MS) return memo.answer;
  const mine = { at: now, answer: read(callerHeaders) };
  memo = mine;
  void mine.answer.then((sources) => {
    if (sources === null && memo === mine) memo = null;
  });
  return mine.answer;
}
