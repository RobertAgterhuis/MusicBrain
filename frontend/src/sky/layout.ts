// Seeded, deterministic sky layout (NFR-02, ADR 0005 §3 / ADR 0016): graphology + ForceAtlas2 with a fixed iteration count,
// initial positions from a seeded PRNG keyed by node id (so input order never matters), the centre pinned at the origin,
// depth (z) by relation type as in the v3 prototype. Runs in a Web Worker in the browser and directly in unit tests.
import Graph from "graphology";
import forceAtlas2 from "graphology-layout-forceatlas2";
import { DEPTH_BY_TYPE, primaryTypeOf } from "./graph-model";
import type { SkyGraph, SkyLayout } from "./port";
import { fnv1a, prng } from "./prng";

export { prng };

export const LAYOUT_VERSION = "sky-layout-v1";
const ITERATIONS = 400;
/** Positions are quantised so last-bit float differences between engines cannot change the view or the hash. */
const QUANTUM = 1e4;

const quantise = (v: number) => Math.round(v * QUANTUM) / QUANTUM;

export function computeSkyLayout(graph: SkyGraph, seed: number): SkyLayout {
  const ids = graph.nodes.map((n) => n.id).sort();
  const g = new Graph({ type: "undirected", multi: false, allowSelfLoops: false });
  for (const id of ids) {
    const rnd = prng((seed ^ fnv1a(id)) >>> 0);
    const pinned = id === graph.centre;
    g.addNode(id, pinned ? { x: 0, y: 0, fixed: true } : { x: rnd() * 200 - 100, y: rnd() * 200 - 100 });
  }
  const sortedEdges = [...graph.edges].sort((a, b) => (a.id < b.id ? -1 : a.id > b.id ? 1 : 0));
  for (const e of sortedEdges) {
    if (e.from === e.to || !g.hasNode(e.from) || !g.hasNode(e.to)) continue;
    const [s, t] = e.from < e.to ? [e.from, e.to] : [e.to, e.from];
    if (g.hasEdge(s, t)) g.updateEdgeAttribute(s, t, "weight", (w: number | undefined) => (w ?? 1) + 1);
    else g.addEdge(s, t, { weight: 1 });
  }
  // Every star hangs in the sky of the centre: clusters and stray nodes get a tether to it.
  for (const id of ids) {
    if (id === graph.centre || !g.hasNode(graph.centre)) continue;
    const [s, t] = id < graph.centre ? [id, graph.centre] : [graph.centre, id];
    if (!g.hasEdge(s, t) && g.degree(id) === 0) g.addEdge(s, t, { weight: 1 });
  }

  if (g.order > 1) {
    forceAtlas2.assign(g, {
      iterations: ITERATIONS,
      settings: { ...forceAtlas2.inferSettings(g), barnesHutOptimize: false, gravity: 1, scalingRatio: 12, adjustSizes: false },
    });
  }

  let maxR = 0;
  g.forEachNode((_id, a) => {
    maxR = Math.max(maxR, Math.hypot(a.x as number, a.y as number));
  });
  const xyz = new Float32Array(ids.length * 3);
  ids.forEach((id, i) => {
    const a = g.getNodeAttributes(id);
    const rnd = prng((seed ^ fnv1a(`z:${id}`)) >>> 0);
    const type = id === graph.centre ? null : primaryTypeOf(graph, id);
    const z = id === graph.centre ? 0 : (type ? (DEPTH_BY_TYPE[type] ?? 0) : 0) + (rnd() - 0.5) * 0.08;
    xyz[i * 3] = quantise(maxR > 0 ? (a.x as number) / maxR : 0);
    xyz[i * 3 + 1] = quantise(maxR > 0 ? (a.y as number) / maxR : 0);
    xyz[i * 3 + 2] = quantise(z);
  });
  return { ids, xyz, hash: layoutHash(ids, xyz) };
}

/** FNV-1a over the ids and the quantised positions: the e2e test compares it across page loads. */
export function layoutHash(ids: readonly string[], xyz: Float32Array): string {
  let h = fnv1a(`${LAYOUT_VERSION}|${ids.join(",")}`);
  for (let i = 0; i < xyz.length; i++) {
    const q = Math.round((xyz[i] ?? 0) * QUANTUM) | 0;
    for (let b = 0; b < 4; b++) {
      h ^= (q >>> (b * 8)) & 0xff;
      h = Math.imul(h, 0x01000193) >>> 0;
    }
  }
  return h.toString(16).padStart(8, "0");
}
