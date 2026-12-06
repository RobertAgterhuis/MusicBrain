// FR-093 / FR-094: BFF body shapes, the map filter and personal links as sky edges (never sourced, both ends required).
import { describe, expect, it } from "vitest";
import { keeps, labelBody, linkBody, markFilter, marksBody, uuid } from "@/lib/marks";
import { personalEdges } from "@/lib/personal-edges";
import { toMapSkyGraph } from "@/sky/map-layout";

const A = "07b8e8a3-3d0c-4b63-9a13-e5a10a6a6b0f";
const B = "9ccfbc94-a4f4-42f7-b6f5-d903ab77cccb";
const C = "c8f5272e-8a94-4807-9099-70181e92fc46";

describe("BFF shapes", () => {
  it("accepts UUIDs only, lower-cased", () => {
    expect(uuid(A.toUpperCase())).toBe(A);
    expect(uuid("../admin")).toBeNull();
    expect(uuid(1)).toBeNull();
  });

  it("checks link, label and marks bodies", () => {
    expect(linkBody({ from: A, to: B, label: "x" })).toEqual({ from: A, to: B, label: "x" });
    expect(linkBody({ from: A, to: "nope", label: "x" })).toBeNull();
    expect(linkBody({ from: A, to: B, label: "x".repeat(121) })).toBeNull();
    expect(linkBody(null)).toBeNull();
    expect(labelBody({ label: "kin" })).toEqual({ label: "kin" });
    expect(labelBody({ label: 3 })).toBeNull();
    expect(marksBody({ favourite: true, tags: ["a"] })).toEqual({ favourite: true, tags: ["a"] });
    expect(marksBody({ favourite: "yes", tags: [] })).toBeNull();
    expect(marksBody({ favourite: true, tags: [1] })).toBeNull();
    expect(marksBody({ favourite: true, tags: Array.from({ length: 41 }, () => "t") })).toBeNull();
  });
});

describe("map filter (FR-094)", () => {
  it("parses favourites or one tag and matches tags case-insensitively", () => {
    expect(markFilter("favourites", undefined)).toEqual({ only: "favourites" });
    expect(markFilter(undefined, " Desert ")).toEqual({ tag: "Desert" });
    expect(markFilter(undefined, "x".repeat(41))).toBeNull();
    expect(markFilter("other", undefined)).toBeNull();
    expect(keeps(null, false, [])).toBe(true);
    expect(keeps({ only: "favourites" }, true, [])).toBe(true);
    expect(keeps({ only: "favourites" }, false, ["a"])).toBe(false);
    expect(keeps({ tag: "desert" }, false, ["Desert"])).toBe(true);
    expect(keeps({ tag: "desert" }, true, ["live"])).toBe(false);
  });
});

describe("personal edges (FR-093)", () => {
  it("draws only links with both ends in view, styled personal, without a source", () => {
    const edges = personalEdges(
      [
        { id: "1", from: A.toUpperCase(), to: B, label: "twins" },
        { id: "2", from: A, to: C, label: "off screen" },
      ],
      new Set([A, B]),
    );
    expect(edges).toHaveLength(1);
    expect(edges[0]).toMatchObject({
      id: "personal:1",
      from: A,
      to: B,
      style: "personal",
      personal: true,
      role: "twins",
      source: "personal",
      license: "",
    });
  });

  it("adds them to the map sky without changing the nodes", () => {
    const artist = (mbid: string, name: string) => ({
      mbid,
      name,
      kind: "group",
      disambiguation: null,
      country: null,
      lifeSpan: { begin: null, end: null, ended: false },
      genreFamily: null,
      prominence: 0.5,
    });
    const graph = toMapSkyGraph([artist(A, "Alpha"), artist(B, "Beta")], [], [{ from: B, to: A, label: "kin" }]);
    expect(graph.nodes.map((n) => n.id)).toEqual([A, B]);
    expect(graph.edges).toEqual([expect.objectContaining({ id: `personal:${B}:${A}`, style: "personal", role: "kin" })]);
  });
});
