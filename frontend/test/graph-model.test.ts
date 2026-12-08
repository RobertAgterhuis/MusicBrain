// FR-011 / FR-010 / FR-013 / FR-003: graph model and relation grouping.
import { describe, expect, it } from "vitest";
import { connectedCount, focusSequence, groupRelations, hiddenCounts } from "@/lib/relations";
import { CLUSTER_PREFIX, toSkyGraph, TRAIL_EDGE_ID, withLineupMarks } from "@/sky/graph-model";
import { centre, DOUG, DREAM_THEATER, KINGS_X, neighborhood, TY } from "./fixtures/neighborhood";

describe("toSkyGraph", () => {
  it("styles edges by type and hides credits outside the credits lens", () => {
    const people = toSkyGraph({ centre, neighborhood, lens: "people", previous: null });
    expect(people.edges.find((e) => e.id === "e1")?.style).toBe("solid");
    expect(people.edges.find((e) => e.id === "e4")?.style).toBe("branching");
    expect(people.edges.some((e) => e.type === "credit")).toBe(false);
    const credits = toSkyGraph({ centre, neighborhood, lens: "credits", previous: null });
    expect(credits.edges.find((e) => e.type === "credit")?.style).toBe("thin");
  });

  it("adds a +N more cluster node per hidden relation type", () => {
    const g = toSkyGraph({ centre, neighborhood, lens: "people", previous: null });
    const cluster = g.nodes.find((n) => n.id === `${CLUSTER_PREFIX}collaboration`);
    expect(cluster?.cluster).toEqual({ relationType: "collaboration", hiddenCount: 23 });
  });

  it("marks the previous centre and draws the golden trail to it", () => {
    const g = toSkyGraph({ centre, neighborhood, lens: "people", previous: { mbid: TY, name: "Ty Tabor" } });
    expect(g.nodes.find((n) => n.id === TY)?.role).toBe("previous");
    expect(g.edges.find((e) => e.id === TRAIL_EDGE_ID)).toMatchObject({ from: TY, to: KINGS_X, style: "trail" });
  });

  it("adds the previous centre as a ghost star when it is not in the neighbourhood", () => {
    const g = toSkyGraph({ centre, neighborhood, lens: "people", previous: { mbid: DREAM_THEATER, name: "Dream Theater" } });
    expect(g.nodes.find((n) => n.id === DREAM_THEATER)).toMatchObject({ role: "previous", label: "Dream Theater" });
  });
});

describe("groupRelations", () => {
  it("groups edges touching the centre by type and direction, members first", () => {
    const groups = groupRelations(neighborhood, KINGS_X);
    expect(groups.map((g) => g.key)).toEqual(["member_of_in", "side_project_in", "credit_in"]);
    const members = groups[0]!.rows.map((r) => r.other.name);
    expect(members).toEqual(["Doug Pinnick", "Ty Tabor", "Jerry Gaskill"]);
    expect(connectedCount(groups)).toBe(5);
  });

  it("uses the outgoing direction from a person's point of view", () => {
    const groups = groupRelations(neighborhood, DOUG);
    expect(groups.map((g) => g.key)).toEqual(["member_of_out"]);
    expect(groups[0]!.rows.map((r) => r.other.name)).toEqual(["King’s X", "KXM"]);
  });

  it("reports hidden counts", () => {
    expect(hiddenCounts(neighborhood)).toEqual([{ type: "collaboration", count: 23 }]);
  });
});

describe("focusSequence (FR-101)", () => {
  it("lists every connected artist once, in list-view order", () => {
    const groups = groupRelations(neighborhood, KINGS_X);
    const seq = focusSequence(groups);
    const listOrder = groups.flatMap((g) => g.rows.map((r) => r.other.mbid));
    expect(seq.map((s) => s.row.other.mbid)).toEqual([...new Set(listOrder)]);
    expect(seq.length).toBe(connectedCount(groups));
    expect(focusSequence(groupRelations(neighborhood, KINGS_X))).toEqual(seq);
  });
});

describe("toSkyGraph under the time slider (FR-030)", () => {
  it("marks only the relations the API lists as date unknown", () => {
    const marked = neighborhood.edges[0]!.id;
    const graph = toSkyGraph({
      centre,
      neighborhood: { ...neighborhood, at: 1994, dateUnknownEdges: [marked.toUpperCase()] },
      lens: "people",
      previous: null,
    });

    expect(graph.edges.filter((e) => e.dateUnknown).map((e) => e.id)).toEqual([marked]);
  });
});

describe("withLineupMarks (design 05)", () => {
  const g = toSkyGraph({ centre, neighborhood, lens: "people", previous: null });

  it("rings members who join or leave, never the centre, and joining wins", () => {
    const marked = withLineupMarks(g, { joinIds: [TY.toUpperCase(), g.centre], leaveIds: [DOUG, TY] });
    expect(marked.nodes.find((n) => n.id === TY)?.mark).toBe("joins");
    expect(marked.nodes.find((n) => n.id === DOUG)?.mark).toBe("leaves");
    expect(marked.nodes.find((n) => n.id === g.centre)?.mark).toBeUndefined();
    expect(marked.edges).toBe(g.edges);
  });

  it("returns the same graph when nothing changes", () => {
    expect(withLineupMarks(g, null)).toBe(g);
    expect(withLineupMarks(g, { joinIds: [], leaveIds: [] })).toBe(g);
  });
});
