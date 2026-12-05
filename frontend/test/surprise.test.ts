// FR-060: the surprise URL — seed parsing (one spelling per seed), the seeded link and the fresh seed range.
import { describe, expect, it } from "vitest";
import { artistHref, loadArtistView, loadSurpriseView, MAX_SEED, randomSeed, surpriseHref } from "@/state/url-state";
import { KINGS_X, TY } from "./fixtures/neighborhood";

describe("surprise url", () => {
  it("round-trips start, seed and lens", () => {
    const href = surpriseHref({ from: KINGS_X, seed: 1979, lens: "sound" });
    expect(loadSurpriseView(`https://x.test${href}`)).toEqual({ from: KINGS_X, seed: 1979, lens: "sound" });
  });

  it("leaves out the seed and the default lens when there are none", () => {
    expect(surpriseHref({ from: KINGS_X })).toBe(`/surprise?from=${KINGS_X}`);
  });

  it.each(["-1", "01979", "1e3", "1.5", " 7", "9007199254740992", "12345678901234567"])("refuses the seed %j", (seed) => {
    expect(loadSurpriseView(`https://x.test/surprise?from=${KINGS_X}&seed=${encodeURIComponent(seed)}`).seed).toBeNull();
  });

  it.each(["0", "1979", String(MAX_SEED)])("accepts the seed %s", (seed) => {
    expect(loadSurpriseView(`https://x.test/surprise?from=${KINGS_X}&seed=${seed}`).seed).toBe(Number(seed));
  });

  it("draws fresh seeds inside the safe integer range", () => {
    const seeds = Array.from({ length: 200 }, randomSeed);
    for (const seed of seeds) {
      expect(Number.isSafeInteger(seed)).toBe(true);
      expect(seed).toBeGreaterThanOrEqual(0);
    }
    expect(new Set(seeds).size).toBeGreaterThan(195);
  });

  it("carries the seed onto the artist it lands on", () => {
    const href = artistHref(TY, { trail: [KINGS_X], surprise: 42 });
    expect(loadArtistView(`https://x.test${href}`)).toMatchObject({ trail: [KINGS_X], surprise: 42 });
  });
});
