// D-56: the BFF route behind the "still adding data" notice. Anonymous, names only, short-lived, and never an error a visitor could see.
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { GET } from "@/app/api/additions/route";
import { resetAdditionsMemo } from "@/lib/additions-server";

describe("GET /api/additions", () => {
  const original = process.env.SONSTELLATION_API_URL;
  const upstream = vi.fn<(url: string) => Promise<Response>>();

  beforeEach(() => {
    process.env.SONSTELLATION_API_URL = "http://api.test";
    resetAdditionsMemo();
    upstream.mockReset();
    vi.stubGlobal(
      "fetch",
      vi.fn((input: Request | string | URL) => upstream(input instanceof Request ? input.url : String(input))),
    );
  });
  afterEach(() => {
    vi.unstubAllGlobals();
    process.env.SONSTELLATION_API_URL = original;
  });

  const json = (body: unknown, status = 200) =>
    Promise.resolve(new Response(JSON.stringify(body), { status, headers: { "content-type": "application/json" } }));
  const ask = () => GET();

  it("passes on the source names it knows, and nothing else of the answer", async () => {
    upstream.mockImplementation(() => json({ sources: ["wikimedia", "discogs", "somethingnew"], jobs: [{ id: "j", bytesDone: 5 }] }));
    const response = await ask();
    expect(response.status).toBe(200);
    expect(await response.json()).toEqual({ sources: ["wikimedia", "discogs"] });
    expect(response.headers.get("Cache-Control")).toBe("private, max-age=15");
    expect(upstream).toHaveBeenCalledWith("http://api.test/api/v1/catalog/additions");
  });

  it("answers an empty list, never an error, when the API is unset, down, failing or answers nonsense", async () => {
    for (const answer of [
      () => json({ title: "Unavailable" }, 503),
      () => json({ sources: "wikimedia" }),
      () => Promise.reject(new TypeError("fetch failed")),
    ]) {
      resetAdditionsMemo();
      upstream.mockImplementation(answer);
      const response = await ask();
      expect(response.status).toBe(200);
      expect(await response.json()).toEqual({ sources: [] });
      // Not kept by the browser: the next page asks again.
      expect(response.headers.get("Cache-Control")).toBe("no-store");
    }
    resetAdditionsMemo();
    delete process.env.SONSTELLATION_API_URL;
    expect(await (await ask()).json()).toEqual({ sources: [] });
    expect(upstream).toHaveBeenCalledTimes(3);
  });

  it("asks the API at most once per ten seconds for all visitors together, and not longer", async () => {
    vi.useFakeTimers();
    try {
      upstream.mockImplementation(() => json({ sources: ["discogs"] }));
      await ask();
      await ask();
      await Promise.all([ask(), ask()]);
      expect(upstream).toHaveBeenCalledTimes(1);

      upstream.mockImplementation(() => json({ sources: [] }));
      vi.advanceTimersByTime(10_001);
      expect(await (await ask()).json()).toEqual({ sources: [] });
      expect(upstream).toHaveBeenCalledTimes(2);
    } finally {
      vi.useRealTimers();
    }
  });

  it("does not keep a failure: the next request asks again", async () => {
    upstream.mockImplementation(() => json({ title: "Unavailable" }, 503));
    await ask();
    upstream.mockImplementation(() => json({ sources: ["discogs"] }));
    expect(await (await ask()).json()).toEqual({ sources: ["discogs"] });
  });
});
