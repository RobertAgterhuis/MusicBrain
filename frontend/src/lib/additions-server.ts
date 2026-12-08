// D-56, server side of the "still adding data" notice: one read of GET /api/v1/catalog/additions shared by all visitors for ten seconds.
// The answer is the same for everybody and holds names only (rule data-additions-v1), so no visitor header is sent. null = the API is
// unset, down, slow or answered something else; that is never kept, so the next request asks again.
import { createSonstellationClient } from "@sonstellation/api-client";
import { parseAdditions, type AdditionSource } from "@/lib/additions";

const MEMO_MS = 10_000;
let memo: { at: number; answer: Promise<AdditionSource[] | null> } | null = null;

/** Tests only: forget the shared answer. */
export function resetAdditionsMemo(): void {
  memo = null;
}

async function read(): Promise<AdditionSource[] | null> {
  const base = process.env.SONSTELLATION_API_URL;
  if (!base) return null;
  try {
    const { data } = await createSonstellationClient({ baseUrl: base, cache: "no-store" }).GET("/api/v1/catalog/additions", {
      signal: AbortSignal.timeout(3000),
    });
    return data && Array.isArray(data.sources) ? parseAdditions(data) : null;
  } catch {
    return null;
  }
}

export function pendingAdditions(now: number = Date.now()): Promise<AdditionSource[] | null> {
  if (memo && now - memo.at < MEMO_MS) return memo.answer;
  const mine = { at: now, answer: read() };
  memo = mine;
  void mine.answer.then((sources) => {
    if (sources === null && memo === mine) memo = null;
  });
  return mine.answer;
}
