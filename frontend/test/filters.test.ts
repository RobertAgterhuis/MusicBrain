// FR-021 / FR-070: neighbour filters in the URL and the era picker.
import { describe, expect, it } from "vitest";
import { era } from "@/lib/filters";
import { activeFilterCount, artistHref, loadArtistView, NO_FILTERS } from "@/state/url-state";

const DT = "28503ab7-8bf2-4666-a7bd-2644bfc7cb1d";

describe("filters in the URL", () => {
  it("parses types, genre, country and era into canonical form", async () => {
    const v = await loadArtistView(
      new URLSearchParams({ types: "credit,member_of,bogus", genre: "metal,rock,vaporwave", country: "us,GB,xx1,GB", era: "1960-1979" }),
    );

    expect(v.types).toEqual(["member_of", "credit"]);
    expect(v.genre).toEqual(["rock", "metal"]);
    expect(v.country).toEqual(["GB", "US"]);
    expect(v.era).toEqual({ from: 1960, to: 1979 });
  });

  it.each(["1979-1960", "1960", "0999-1979", "1960-2101", "1960-79"])("refuses era %s", async (raw) => {
    expect((await loadArtistView(new URLSearchParams({ era: raw }))).era).toBeNull();
  });

  it("drops filters with no valid value and caps countries at ten", async () => {
    const v = await loadArtistView(new URLSearchParams({ genre: "vaporwave", country: "AA,AB,AC,AD,AE,AF,AG,AH,AI,AJ,AK" }));
    expect(v.genre).toBeNull();
    expect(v.country).toHaveLength(10);
  });

  it("writes one URL per selection, whatever the order of choosing", () => {
    const a = artistHref(DT, { genre: ["metal", "rock"], country: ["US", "GB"], era: { from: 1960, to: 1979 } });
    const b = artistHref(DT, { country: ["GB", "US"], genre: ["rock", "metal"], era: { from: 1960, to: 1979 } });
    expect(a).toBe(b);
    expect(a).toBe(`/artist/${DT}?genre=rock,metal&country=GB,US&era=1960-1979`);
  });

  it("leaves empty filters out of the URL", () => {
    expect(artistHref(DT, { ...NO_FILTERS, genre: [], country: [] })).toBe(`/artist/${DT}`);
  });

  it("counts active filters (types as one)", () => {
    expect(activeFilterCount(NO_FILTERS)).toBe(0);
    expect(
      activeFilterCount({ types: ["credit", "member_of"], genre: ["rock"], country: ["GB", "US"], era: { from: 1960, to: 1969 } }),
    ).toBe(5);
  });
});

describe("era picker", () => {
  it("opens a missing end to the API's limit", () => {
    expect(era(1960, null, "from")).toEqual({ from: 1960, to: 2100 });
    expect(era(null, 1979, "to")).toEqual({ from: 1000, to: 1979 });
    expect(era(null, null, "to")).toBeNull();
  });

  it("moves the other end along when the changed end crosses it", () => {
    expect(era(1990, 1979, "from")).toEqual({ from: 1990, to: 1999 });
    expect(era(1990, 1979, "to")).toEqual({ from: 1970, to: 1979 });
  });
});
