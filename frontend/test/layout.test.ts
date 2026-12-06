// NFR-02: the seeded layout is a pure function of graph + seed (same URL → same positions).
import { describe, expect, it } from "vitest";
import { toSkyGraph } from "@/sky/graph-model";
import { computeSkyLayout } from "@/sky/layout";
import type { SkyGraph } from "@/sky/port";
import { centre, KINGS_X, neighborhood } from "./fixtures/neighborhood";

const graph = toSkyGraph({ centre, neighborhood, lens: "people", previous: null });
const shuffled = (g: SkyGraph): SkyGraph => ({ ...g, nodes: [...g.nodes].reverse(), edges: [...g.edges].reverse() });
const pos = (l: ReturnType<typeof computeSkyLayout>, id: string) => {
  const i = l.ids.indexOf(id);
  return [l.xyz[i * 3], l.xyz[i * 3 + 1], l.xyz[i * 3 + 2]];
};

describe("sky layout", () => {
  it("gives identical positions and hash for the same graph and seed", () => {
    const a = computeSkyLayout(graph, 1979);
    const b = computeSkyLayout(graph, 1979);
    expect(b.hash).toBe(a.hash);
    expect(Array.from(b.xyz)).toEqual(Array.from(a.xyz));
  });

  it("does not depend on the order of nodes and edges", () => {
    expect(computeSkyLayout(shuffled(graph), 1979).hash).toBe(computeSkyLayout(graph, 1979).hash);
  });

  it("changes with the seed", () => {
    expect(computeSkyLayout(graph, 1980).hash).not.toBe(computeSkyLayout(graph, 1979).hash);
  });

  it("places every node, pins the centre at the origin and stays within unit radius", () => {
    const l = computeSkyLayout(graph, 42);
    expect([...l.ids].sort()).toEqual(graph.nodes.map((n) => n.id).sort());
    expect(pos(l, KINGS_X)).toEqual([0, 0, 0]);
    for (const id of l.ids) {
      const [x, y] = pos(l, id) as [number, number, number];
      expect(Math.hypot(x, y)).toBeLessThanOrEqual(1.0001);
      expect(Number.isFinite(x) && Number.isFinite(y)).toBe(true);
    }
  });

  it("puts members in front of side projects (depth by relation type)", () => {
    const l = computeSkyLayout(graph, 7);
    const member = graph.nodes.find((n) => n.label === "Jerry Gaskill")!;
    const project = graph.nodes.find((n) => n.label === "KXM")!;
    expect(pos(l, member.id)[2]!).toBeGreaterThan(pos(l, project.id)[2]!);
  });

  it("sky-layout-v2: members on the inner ring, side projects further out (D-47, design 02)", () => {
    for (const seed of [1, 7, 1979]) {
      const l = computeSkyLayout(graph, seed);
      const r = (label: string) => {
        const p = pos(l, graph.nodes.find((n) => n.label === label)!.id);
        return Math.hypot(p[0]!, p[1]!);
      };
      expect(r("Jerry Gaskill")).toBeLessThan(r("KXM"));
      expect(r("Jerry Gaskill")).toBeGreaterThan(0.3);
    }
  });
});
