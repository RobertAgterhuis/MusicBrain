// FR-091 / D-41: validation at the personal BFF boundary and the deterministic map layout (NFR-02).
import { describe, expect, it } from "vitest";
import { addToMap, mapName, trailStep, withArtist } from "@/lib/maps";
import { isShareToken } from "@/lib/me-server";
import { MAP_LAYOUT_VERSION, mapLayout, toMapSkyGraph } from "@/sky/map-layout";

const A = "c8f5272e-8a94-4807-9099-70181e92fc46";
const B = "9ccfbc94-a4f4-42f7-b6f5-d903ab77cccb";

describe("trailStep", () => {
  it("accepts an artist, a lens and an optional plausible year", () => {
    expect(trailStep({ artist: A.toUpperCase(), lens: "people", year: null })).toEqual({ artist: A, lens: "people", year: null });
    expect(trailStep({ artist: A, lens: "credits", year: 1968 })).toEqual({ artist: A, lens: "credits", year: 1968 });
  });

  it.each([
    [{ artist: "nope", lens: "people" }],
    [{ artist: A, lens: "facts" }],
    [{ artist: A, lens: "people", year: 999 }],
    [{ artist: A, lens: "people", year: 1968.5 }],
    [{ artist: A, lens: "people", year: "1968" }],
    [null],
    [[A]],
  ])("refuses %j", (body) => expect(trailStep(body)).toBeNull());
});

describe("mapName and addToMap", () => {
  it("trims names, removes control characters and keeps them within 1..100", () => {
    expect(mapName("  Desert\u0007 rock ")).toBe("Desert  rock");
    expect(mapName("   ")).toBeNull();
    expect(mapName("x".repeat(101))).toBeNull();
    expect(mapName(42)).toBeNull();
  });

  it("adds to an existing map by id or to a new map by name", () => {
    const id = "0193C4B2-0000-7000-8000-0000000000AA";
    expect(addToMap({ artist: A, mapId: id })).toEqual({ artist: A, mapId: id.toLowerCase() });
    expect(addToMap({ artist: A, name: " New " })).toEqual({ artist: A, name: "New" });
    expect(addToMap({ artist: A, mapId: "../admin" })).toBeNull();
    expect(addToMap({ artist: "x", name: "New" })).toBeNull();
  });

  it("appends an artist once", () => {
    expect(withArtist([A.toUpperCase()], B)).toEqual([A, B]);
    expect(withArtist([A, B], A)).toEqual([A, B]);
  });
});

describe("isShareToken", () => {
  it("accepts exactly the 22-character base64url form of 16 bytes", () => {
    expect(isShareToken("AAAAAAAAAAAAAAAAAAAAAA")).toBe(true);
    expect(isShareToken("abcdefghijklmnopqrstu_")).toBe(false); // last character cannot carry 16 bytes
    expect(isShareToken("AAAAAAAAAAAAAAAAAAAAA")).toBe(false);
    expect(isShareToken("AAAAAAAAAAAAAAAAAAAA/A")).toBe(false);
  });
});

describe("map-layout-v1", () => {
  it("is a pure function of the ordered ids with the first artist in the middle", () => {
    const one = mapLayout([A, B]);
    const two = mapLayout([A, B]);
    expect(Array.from(one.xyz)).toEqual(Array.from(two.xyz));
    expect(one.hash).toBe(two.hash);
    expect(one.hash.startsWith(`${MAP_LAYOUT_VERSION}:`)).toBe(true);
    expect([one.xyz[0], one.xyz[1]]).toEqual([0, 0]);
    expect(mapLayout([B, A]).hash).not.toBe(one.hash);
  });

  it("draws only relations between artists on the map", () => {
    const artist = (mbid: string, name: string) => ({ mbid, name, kind: "group", genreFamily: null, prominence: 0.5 }) as never;
    const relation = (id: string, from: string, to: string) =>
      ({
        id,
        type: "member_of",
        role: null,
        from,
        to,
        period: { begin: null, end: null, ended: false },
        source: "musicbrainz",
        license: "cc0",
        confidence: 1,
        derived: false,
        evidenceRelationIds: [],
      }) as never;
    const graph = toMapSkyGraph([artist(A, "King's X"), artist(B, "Melvins")], [relation("r1", A, B), relation("r2", A, "elsewhere")]);
    expect(graph.centre).toBe(A);
    expect(graph.edges.map((e) => e.id)).toEqual(["r1"]);
    expect(graph.edges[0]!.style).toBe("solid");
  });
});
