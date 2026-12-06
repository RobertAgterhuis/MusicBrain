// FR-050 / FR-051 / FR-070 / NFR-02: path URL state and the left-to-right route layout.
import { describe, expect, it } from "vitest";
import { loadPathView, MAX_PATH_ROUTES, PATH_TYPES, pathHref, selectedRoute, toggleVia } from "@/state/url-state";
import { pathLayout, toPathSkyGraph } from "@/sky/path-layout";
import { KINGS_X, TY, DOUG } from "./fixtures/neighborhood";

describe("path url state", () => {
  it("defaults to every relation type and no artists", () => {
    expect(loadPathView("https://x.test/en/path")).toEqual({ from: null, to: null, via: [...PATH_TYPES], writers: false, route: 1 });
  });

  it("round-trips start, destination and a narrowed selection in a canonical order", () => {
    const href = pathHref({ from: KINGS_X, to: TY, via: ["credit", "member_of"] });
    expect(href).toBe(`/path?from=${KINGS_X}&to=${TY}&via=member_of,credit`);
    expect(loadPathView(`https://x.test/en${href}`)).toEqual({
      from: KINGS_X,
      to: TY,
      via: ["member_of", "credit"],
      writers: false,
      route: 1,
    });
  });

  it("leaves via out when every type is on, so one route has one URL", () => {
    expect(pathHref({ from: KINGS_X, via: [...PATH_TYPES] })).toBe(`/path?from=${KINGS_X}`);
  });

  it("drops invalid artists and unknown types; an empty selection falls back to every type", () => {
    expect(loadPathView("https://x.test/en/path?from=kings-x&via=best_friends")).toEqual({
      from: null,
      to: null,
      via: [...PATH_TYPES],
      writers: false,
      route: 1,
    });
    expect(loadPathView(`https://x.test/en/path?to=${TY.toUpperCase()}&via=credit,credit,nope`)).toEqual({
      from: null,
      to: TY,
      via: ["credit"],
      writers: false,
      route: 1,
    });
  });

  it("keeps writer credits out unless writers=true, and puts the choice in the URL only when on (D-33)", () => {
    expect(pathHref({ from: KINGS_X, to: TY, writers: true })).toBe(`/path?from=${KINGS_X}&to=${TY}&writers=true`);
    expect(pathHref({ from: KINGS_X, to: TY, writers: false })).toBe(`/path?from=${KINGS_X}&to=${TY}`);
    expect(loadPathView(`https://x.test/en/path?from=${KINGS_X}&writers=true`).writers).toBe(true);
    expect(loadPathView(`https://x.test/en/path?from=${KINGS_X}&writers=yes`).writers).toBe(false);
  });

  it("puts the shown route in the URL only when it is not route 1, last in the canonical order (design 04, FR-070)", () => {
    expect(pathHref({ from: KINGS_X, to: TY, route: 1 })).toBe(`/path?from=${KINGS_X}&to=${TY}`);
    const href = pathHref({ route: 3, writers: true, via: ["credit"], to: TY, from: KINGS_X });
    expect(href).toBe(`/path?from=${KINGS_X}&to=${TY}&via=credit&writers=true&route=3`);
    expect(loadPathView(`https://x.test/en${href}`)).toEqual({ from: KINGS_X, to: TY, via: ["credit"], writers: true, route: 3 });
  });

  it("reads an invalid or out-of-range route as route 1, and never writes one", () => {
    for (const bad of ["0", "-1", "5", "2.5", "02", "two", "", "99", "1e1"]) {
      expect(loadPathView(`https://x.test/en/path?from=${KINGS_X}&route=${bad}`).route).toBe(1);
    }
    expect(loadPathView(`https://x.test/en/path?route=${MAX_PATH_ROUTES}`).route).toBe(MAX_PATH_ROUTES);
    for (const bad of [0, 5, 2.5, Number.NaN]) expect(pathHref({ from: KINGS_X, route: bad })).toBe(`/path?from=${KINGS_X}`);
  });

  it("shows route 1 when the asked route was not returned", () => {
    expect(selectedRoute(3, 4)).toBe(3);
    expect(selectedRoute(4, 4)).toBe(4);
    expect(selectedRoute(3, 2)).toBe(1);
    expect(selectedRoute(0, 2)).toBe(1);
    expect(selectedRoute(1.5, 2)).toBe(1);
  });

  it("toggles a type on and off but never switches off the last one", () => {
    expect(toggleVia(["member_of", "credit"], "credit")).toEqual(["member_of"]);
    expect(toggleVia(["credit"], "member_of")).toEqual(["member_of", "credit"]);
    expect(toggleVia(["credit"], "credit")).toEqual(["credit"]);
  });
});

describe("path layout", () => {
  const ids = [KINGS_X, TY, DOUG];

  it("runs left to right in walking order with the ends on one baseline below the title (path-layout-v3)", () => {
    const layout = pathLayout(ids);
    expect(layout.ids).toEqual(ids);
    const x = [0, 1, 2].map((i) => layout.xyz[i * 3]!);
    expect(x[0]).toBeLessThan(x[1]!);
    expect(x[1]).toBeLessThan(x[2]!);
    expect(layout.xyz[1]).toBeLessThan(0);
    expect(layout.xyz[7]).toBe(layout.xyz[1]);
    expect(layout.xyz[4]).not.toBe(layout.xyz[1]);
    expect(Math.max(...x.map(Math.abs))).toBeCloseTo(0.8, 5);
  });

  it("is a pure function of the ids (NFR-02)", () => {
    expect(pathLayout(ids).hash).toBe(pathLayout([...ids]).hash);
    expect(pathLayout(ids).hash).not.toBe(pathLayout([DOUG, TY, KINGS_X]).hash);
    expect(Array.from(pathLayout(ids).xyz)).toEqual(Array.from(pathLayout(ids).xyz));
  });

  it("draws the start as the centre, the others as neighbours and every hop as the golden route (design 04)", () => {
    const node = (mbid: string, name: string) => ({
      mbid,
      name,
      kind: "group",
      disambiguation: null,
      country: null,
      lifeSpan: { begin: null, end: null, ended: false },
      genreFamily: null,
      prominence: "0.5",
    });
    const relation = (id: string, from: string, to: string) => ({
      id,
      type: "member_of",
      role: null,
      from,
      to,
      period: { begin: null, end: null, ended: false },
      source: "MusicBrainz",
      license: "CC0-1.0",
      confidence: "1",
      derived: false,
      evidenceRelationIds: [],
    });
    const graph = toPathSkyGraph({
      nodes: [node(KINGS_X, "King's X"), node(TY, "Ty Tabor"), node(DOUG, "Doug Pinnick")],
      hops: [
        { index: 0, relation: relation("r1", TY, KINGS_X) },
        { index: 1, relation: relation("r2", DOUG, KINGS_X) },
      ],
    });
    expect(graph.centre).toBe(KINGS_X);
    expect(graph.nodes.map((n) => n.role)).toEqual(["centre", "neighbour", "neighbour"]);
    expect(graph.edges.every((e) => e.style === "route" && e.confidence === 1)).toBe(true);
    expect(graph.nodes[1]!.prominence).toBe(0.5);
  });
});
