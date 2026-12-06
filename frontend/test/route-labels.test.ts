import { describe, expect, it } from "vitest";
import { routeLabelIndexes, routeRelationHops } from "@/lib/route-labels";

const r = (...ids: string[]) => ({ nodes: ids.map((mbid) => ({ mbid })) });

describe("route-label-v1", () => {
  it("names a route by its first artist that no other route has at that position", () => {
    // Bo Diddley → QOTSA shape: all routes share the first stop and differ later.
    const routes = [r("a", "g", "x", "m", "z"), r("a", "g", "y", "m", "z"), r("a", "g", "x", "n", "z"), r("a", "g", "y", "n", "z")];
    // x and y are each shared by one other route; m and n too — no unique artist, so the first differing position names them.
    expect(routeLabelIndexes(routes)).toEqual([2, 2, 2, 2]);
    expect(routeLabelIndexes([r("a", "g", "x", "z"), r("a", "g", "y", "z")])).toEqual([2, 2]);
    expect(routeLabelIndexes([r("a", "g", "x", "m", "z"), r("a", "g", "x", "n", "z"), r("a", "h", "x", "n", "z")])).toEqual([3, 1, 1]);
  });

  it("falls back to the first artist between the ends, and gives no name to a direct route", () => {
    expect(routeLabelIndexes([r("a", "g", "z")])).toEqual([1]);
    expect(routeLabelIndexes([r("a", "g", "z"), r("a", "g", "z")])).toEqual([1, 1]);
    expect(routeLabelIndexes([r("a", "z")])).toEqual([null]);
  });
});

describe("route-label-v1 relation hops", () => {
  const hop = (type: string, role: string | null = null) => ({ relation: { type, role } });
  const route = (ids: string[], hops: ReturnType<typeof hop>[]) => ({ nodes: ids.map((mbid) => ({ mbid })), hops });

  it("names the hop where routes over the same artists differ", () => {
    const routes = [
      route(["a", "d", "z"], [hop("credit", "producer"), hop("member_of")]),
      route(["a", "d", "z"], [hop("credit", "performer"), hop("member_of")]),
      route(["a", "e", "z"], [hop("credit", "producer"), hop("member_of")]),
    ];
    expect(routeRelationHops(routes)).toEqual([0, 0, null]);
  });

  it("returns null when no other route shares the artists", () => {
    expect(routeRelationHops([route(["a", "z"], [hop("member_of")])])).toEqual([null]);
  });
});
