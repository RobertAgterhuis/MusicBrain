// Path layout (FR-051, screen 04): the route runs left to right in walking order with a gentle zigzag, so the order of the hops reads at a
// glance. Pure and deterministic (NFR-02): a function of the node ids only.
import type { SkyGraph, SkyLayout, SkyNode } from "./port";
import { fnv1a } from "./prng";
import type { components } from "@sonstellation/api-client";

type PathResponse = components["schemas"]["PathResponse"];

export const PATH_LAYOUT_VERSION = "path-layout-v3";
// v2 (D-47, design 04): narrower and lower, so the whole route stays clear of the title (top left) and inside the view left of the panel.
// v3 (slice 4.0k): a flatter zigzag on a higher baseline, so the start stays above the "other routes" card bottom left and the peaks
// stay under the title.
const SPAN = 1.6;
const ZIGZAG = 0.18;
const BASELINE = -0.02;

export function pathLayout(ids: readonly string[]): SkyLayout {
  const xyz = new Float32Array(ids.length * 3);
  ids.forEach((_, i) => {
    const t = ids.length === 1 ? 0.5 : i / (ids.length - 1);
    xyz[i * 3] = Math.round((t - 0.5) * SPAN * 1e4) / 1e4;
    xyz[i * 3 + 1] = BASELINE + (i === 0 || i === ids.length - 1 ? 0 : i % 2 === 1 ? ZIGZAG : -ZIGZAG);
    xyz[i * 3 + 2] = 0;
  });
  return { ids: [...ids], xyz, hash: `${PATH_LAYOUT_VERSION}:${fnv1a(ids.join("|")).toString(16)}` };
}

/**
 * A route as a sky graph: the start is the centre (labelled on this page), every other artist a neighbour; every hop the golden route
 * (design 04). Any returned route works: the chosen one or one of its alternatives (path-alternatives-v1).
 */
export function toPathSkyGraph(path: Pick<PathResponse, "nodes" | "hops">): SkyGraph {
  const nodes: SkyNode[] = path.nodes.map((n, i) => ({
    id: n.mbid.toLowerCase(),
    label: n.name,
    role: i === 0 ? "centre" : "neighbour",
    kind: n.kind,
    genreFamily: n.genreFamily ?? null,
    prominence: Number(n.prominence),
  }));
  return {
    centre: nodes[0]?.id ?? "",
    centreGenreFamily: path.nodes[0]?.genreFamily ?? null,
    nodes,
    edges: path.hops.map((h) => ({
      id: h.relation.id,
      from: h.relation.from.toLowerCase(),
      to: h.relation.to.toLowerCase(),
      type: h.relation.type,
      style: "route",
      role: h.relation.role ?? null,
      period: h.relation.period,
      source: h.relation.source,
      license: h.relation.license,
      confidence: Number(h.relation.confidence),
      derived: h.relation.derived,
    })),
  };
}
