// Map layout (FR-091): a saved map has no centre of its own, so its stars sit on a sunflower spiral in the map's order — the first artist in
// the middle, later ones further out. Pure and deterministic (NFR-02): a function of the ordered ids only.
import type { SkyGraph, SkyLayout, SkyNode } from "./port";
import { edgeStyle } from "./graph-model";
import { fnv1a } from "./prng";
import { personalEdges, type PersonalLinkEnds } from "@/lib/personal-edges";
import type { components } from "@sonstellation/api-client";

type ArtistSummary = components["schemas"]["ArtistSummaryDto"];
type Relation = components["schemas"]["RelationDto"];

export const MAP_LAYOUT_VERSION = "map-layout-v1";
const GOLDEN_ANGLE = Math.PI * (3 - Math.sqrt(5));
const RADIUS = 1.1;

export function mapLayout(ids: readonly string[]): SkyLayout {
  const xyz = new Float32Array(ids.length * 3);
  const n = Math.max(ids.length - 1, 1);
  ids.forEach((_, i) => {
    const r = RADIUS * Math.sqrt(i / n);
    const a = i * GOLDEN_ANGLE;
    xyz[i * 3] = Math.round(r * Math.cos(a) * 1e4) / 1e4;
    xyz[i * 3 + 1] = Math.round(r * Math.sin(a) * 0.7 * 1e4) / 1e4;
    xyz[i * 3 + 2] = 0;
  });
  return { ids: [...ids], xyz, hash: `${MAP_LAYOUT_VERSION}:${fnv1a(ids.join("|")).toString(16)}` };
}

/** The map as a sky graph: the first artist is the centre, every relation among the map's artists an edge in its usual style. */
/** FR-091 + FR-093: the map's artists in map order, the sourced relations among them and the owner's own links (dotted, aurora). */
export function toMapSkyGraph(
  artists: readonly ArtistSummary[],
  relations: readonly Relation[],
  personalLinks: readonly PersonalLinkEnds[] = [],
): SkyGraph {
  const nodes: SkyNode[] = artists.map((a, i) => ({
    id: a.mbid.toLowerCase(),
    label: a.name,
    role: i === 0 ? "centre" : "neighbour",
    kind: a.kind,
    genreFamily: a.genreFamily ?? null,
    prominence: Number(a.prominence),
  }));
  const on = new Set(nodes.map((n) => n.id));
  return {
    centre: nodes[0]?.id ?? "",
    centreGenreFamily: artists[0]?.genreFamily ?? null,
    nodes,
    edges: relations
      .filter((r) => on.has(r.from.toLowerCase()) && on.has(r.to.toLowerCase()))
      .map((r) => ({
        id: r.id,
        from: r.from.toLowerCase(),
        to: r.to.toLowerCase(),
        type: r.type,
        style: edgeStyle(r.type),
        role: r.role ?? null,
        period: r.period,
        source: r.source,
        license: r.license,
        confidence: Number(r.confidence),
        derived: r.derived,
      }))
      .concat(personalEdges(personalLinks, on)),
  };
}
