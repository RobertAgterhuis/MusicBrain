// FR-070 / FR-015 / NFR-02: URL state encode/decode and trail rules.
import { describe, expect, it } from "vitest";
import {
  artistHref,
  layoutSeed,
  loadArtistView,
  NO_FILTERS,
  MAX_TRAIL,
  normaliseMbid,
  trailAfterTravel,
  trailBefore,
} from "@/state/url-state";
import { DOUG, JELLY_JAM, KINGS_X, TY } from "./fixtures/neighborhood";

describe("url state", () => {
  it("normalises MBIDs and rejects anything else", () => {
    expect(normaliseMbid(` ${KINGS_X.toUpperCase()} `)).toBe(KINGS_X);
    expect(normaliseMbid("kings-x")).toBeNull();
    expect(normaliseMbid("c8f5272e-8a94-4807-9099-70181e92fc4")).toBeNull();
    expect(normaliseMbid(null)).toBeNull();
  });

  it("decodes defaults when the query is empty", () => {
    expect(loadArtistView("https://x.test/en/artist/a")).toEqual({
      lens: "people",
      trail: [],
      at: null,
      surprise: null,
      view: null,
      ...NO_FILTERS,
    });
  });

  it("decodes lens and trail, dropping invalid ids and duplicates", () => {
    const state = loadArtistView(`https://x.test/en/artist/a?lens=credits&trail=${DOUG},nonsense,${TY},${DOUG}`);
    expect(state).toEqual({ lens: "credits", trail: [TY, DOUG], at: null, surprise: null, view: null, ...NO_FILTERS });
  });

  it("falls back to the default lens for an unknown lens", () => {
    expect(loadArtistView("https://x.test/?lens=telepathy").lens).toBe("people");
  });

  it("keeps at most MAX_TRAIL crumbs (the newest)", () => {
    const ids = Array.from({ length: MAX_TRAIL + 3 }, (_, i) => `00000000-0000-4000-8000-${String(i).padStart(12, "0")}`);
    const state = loadArtistView(`https://x.test/?trail=${ids.join(",")}`);
    expect(state.trail).toEqual(ids.slice(-MAX_TRAIL));
  });

  it("encodes the default lens and an empty trail as a bare path", () => {
    expect(artistHref(KINGS_X)).toBe(`/artist/${KINGS_X}`);
    expect(artistHref(KINGS_X, { lens: "people", trail: [] })).toBe(`/artist/${KINGS_X}`);
  });

  it("round-trips lens and trail", () => {
    const href = artistHref(JELLY_JAM, { lens: "sound", trail: [KINGS_X, TY] });
    expect(href.startsWith(`/artist/${JELLY_JAM}?`)).toBe(true);
    expect(loadArtistView(`https://x.test${href}`)).toEqual({
      lens: "sound",
      trail: [KINGS_X, TY],
      at: null,
      surprise: null,
      view: null,
      ...NO_FILTERS,
    });
  });

  it("keeps the list view (FR-100) as ?view=list, last in the query, and drops unknown views", () => {
    expect(loadArtistView(`https://x.test/?view=list`).view).toBe("list");
    expect(loadArtistView(`https://x.test/?view=grid`).view).toBeNull();
    expect(artistHref(KINGS_X, { lens: "sound", at: 1990, view: "list" })).toBe(`/artist/${KINGS_X}?lens=sound&at=1990&view=list`);
    expect(artistHref(KINGS_X, { view: null })).toBe(`/artist/${KINGS_X}`);
  });

  it("appends the old centre when travelling forward", () => {
    expect(trailAfterTravel([], KINGS_X, TY)).toEqual([KINGS_X]);
    expect(trailAfterTravel([KINGS_X], TY, JELLY_JAM)).toEqual([KINGS_X, TY]);
  });

  it("cuts the trail when travelling back to a crumb", () => {
    expect(trailAfterTravel([KINGS_X, TY], JELLY_JAM, KINGS_X)).toEqual([]);
    expect(trailAfterTravel([KINGS_X, TY], JELLY_JAM, TY)).toEqual([KINGS_X]);
    expect(trailBefore([KINGS_X, TY, DOUG], 2)).toEqual([KINGS_X, TY]);
  });

  it("derives the layout seed only from centre, lens and data version", () => {
    expect(layoutSeed(KINGS_X, "people", "v1")).toBe(layoutSeed(KINGS_X, "people", "v1"));
    expect(layoutSeed(KINGS_X, "people", "v1")).not.toBe(layoutSeed(KINGS_X, "sound", "v1"));
    expect(layoutSeed(KINGS_X, "people", "v1")).not.toBe(layoutSeed(KINGS_X, "people", "v2"));
  });
});
