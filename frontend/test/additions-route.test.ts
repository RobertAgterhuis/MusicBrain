// D-56: the BFF route behind the "still adding data" notice. Anonymous, names only, short-lived, and never an error a visitor could see.
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { GET } from "@/app/api/additions/route";
import { forgetAdditions } from "@/lib/additions-server";
import { resetInstallationPhaseCache } from "@/lib/setup-server";

// The caller's token comes from the session cookie (lib/auth/bearer.ts); here a fixed one stands in for it.
vi.mock("@/lib/auth/bearer", () => ({ optionalBearer: async () => ({ Authorization: "Bearer token-a" }) }));

describe("GET /api/additions", () => {
  const original = process.env.SONSTELLATION_API_URL;
  const additions = vi.fn<(request?: Request) => Promise<Response>>();
  let phase: string | null = "completed";

  const json = (body: unknown, status = 200) =>
    Promise.resolve(new Response(JSON.stringify(body), { status, headers: { "content-type": "application/json" } }));

  beforeEach(() => {
    process.env.SONSTELLATION_API_URL = "http://api.test";
    phase = "completed";
    resetInstallationPhaseCache();
    forgetAdditions();
    additions.mockReset();
    vi.stubGlobal(
      "fetch",
      vi.fn((input: Request | string | URL) => {
        const url = input instanceof Request ? input.url : String(input);
        if (url === "http://api.test/api/v1/setup/status") return phase === null ? json({ title: "Starting" }, 503) : json({ phase });
        if (url === "http://api.test/api/v1/catalog/additions") return additions(input instanceof Request ? input : undefined);
        return json({ title: "Not found" }, 404);
      }),
    );
  });
  afterEach(() => {
    vi.unstubAllGlobals();
    process.env.SONSTELLATION_API_URL = original;
  });

  const ask = () => GET();

  it("passes on the source names it knows, and nothing else of the answer", async () => {
    additions.mockImplementation(() => json({ sources: ["wikimedia", "discogs", "somethingnew"], jobs: [{ id: "j", bytesDone: 5 }] }));
    const response = await ask();
    expect(response.status).toBe(200);
    expect(await response.json()).toEqual({ sources: ["wikimedia", "discogs"] });
    expect(response.headers.get("Cache-Control")).toBe("private, max-age=15");
  });

  it("asks the API with the caller's own token (D-60: the API answers only somebody on the user list)", async () => {
    additions.mockImplementation(() => json({ sources: ["discogs"] }));
    await ask();
    expect(additions.mock.calls[0]![0]?.headers.get("authorization")).toBe("Bearer token-a");
  });

  it("keeps nothing of a caller the API refuses: the next caller is asked about again", async () => {
    additions.mockImplementation(() => json({ title: "Forbidden", code: "no_access" }, 403));
    const refused = await ask();
    expect(await refused.json()).toEqual({ sources: [] });
    expect(refused.headers.get("Cache-Control")).toBe("no-store");
    additions.mockImplementation(() => json({ sources: ["discogs"] }));
    expect(await (await ask()).json()).toEqual({ sources: ["discogs"] });
  });

  it("answers an empty list, never an error, when the API is unset, down, failing or answers nonsense", async () => {
    for (const answer of [
      () => json({ title: "Unavailable" }, 503),
      () => json({ sources: "wikimedia" }),
      () => Promise.reject(new TypeError("fetch failed")),
    ]) {
      forgetAdditions();
      additions.mockImplementation(answer);
      const response = await ask();
      expect(response.status).toBe(200);
      expect(await response.json()).toEqual({ sources: [] });
      // Not kept by the browser: the next page asks again.
      expect(response.headers.get("Cache-Control")).toBe("no-store");
    }
    expect(additions).toHaveBeenCalledTimes(3);
    forgetAdditions();
    resetInstallationPhaseCache();
    delete process.env.SONSTELLATION_API_URL;
    const unset = await ask();
    expect(await unset.json()).toEqual({ sources: [] });
    expect(unset.headers.get("Cache-Control")).toBe("no-store");
    expect(additions).toHaveBeenCalledTimes(3);
  });

  it("asks the API at most once per ten seconds for all visitors together, and not longer", async () => {
    vi.useFakeTimers();
    try {
      additions.mockImplementation(() => json({ sources: ["discogs"] }));
      await ask();
      await ask();
      await Promise.all([ask(), ask()]);
      expect(additions).toHaveBeenCalledTimes(1);

      additions.mockImplementation(() => json({ sources: [] }));
      vi.advanceTimersByTime(10_001);
      expect(await (await ask()).json()).toEqual({ sources: [] });
      expect(additions).toHaveBeenCalledTimes(2);
    } finally {
      vi.useRealTimers();
    }
  });

  it("does not keep a failure: the next request asks again", async () => {
    additions.mockImplementation(() => json({ title: "Unavailable" }, 503));
    await ask();
    additions.mockImplementation(() => json({ sources: ["discogs"] }));
    expect(await (await ask()).json()).toEqual({ sources: ["discogs"] });
  });

  it("keeps nothing from before setup was finished: the first page after Finish gets the sources", async () => {
    // Found by the setup journey: the setup page itself asked, "nothing" was kept for ten seconds, and the administrator's first page
    // after Finish showed no notice.
    additions.mockImplementation(() => json({ sources: [] }));
    for (const open of ["not_started", "in_progress", null]) {
      phase = open;
      resetInstallationPhaseCache();
      const response = await ask();
      expect(await response.json()).toEqual({ sources: [] });
      expect(response.headers.get("Cache-Control")).toBe("no-store");
    }
    expect(additions).not.toHaveBeenCalled(); // before completion nothing is "still being added after setup": the API is not even asked

    phase = "completed";
    resetInstallationPhaseCache(); // what the setup route does when Finish succeeds
    additions.mockImplementation(() => json({ sources: ["discogs"] }));
    expect(await (await ask()).json()).toEqual({ sources: ["discogs"] });
  });
});
