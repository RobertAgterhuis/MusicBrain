// API neighbourhood → renderer graph (pure, deterministic). Styling rules of FR-011 live here, not in the renderer.
import type { components } from "@sonstellation/api-client";
import { toNumber } from "@/lib/format";
import type { Lens } from "@/state/url-state";
import type { SkyEdge, SkyEdgeStyle, SkyGraph, SkyNode } from "./port";

type Neighborhood = components["schemas"]["NeighborhoodResponse"];
type ArtistSummary = components["schemas"]["ArtistSummaryDto"];

export const EDGE_STYLE: Record<string, SkyEdgeStyle> = {
  member_of: "solid",
  side_project: "branching",
  solo_project: "branching",
  collaboration: "dashed",
  featured_on: "dashed",
  credit: "thin",
  similar_to: "glow",
  influenced_by: "arrow",
};

export function edgeStyle(type: string): SkyEdgeStyle {
  return EDGE_STYLE[type] ?? "solid";
}

/** Depth layer per relation type (v3 prototype): members closest, sound-alikes furthest. */
export const DEPTH_BY_TYPE: Record<string, number> = {
  member_of: 0.22,
  side_project: 0.12,
  solo_project: 0.1,
  collaboration: 0,
  featured_on: -0.05,
  credit: -0.12,
  influenced_by: -0.18,
  similar_to: -0.25,
};

export const CLUSTER_PREFIX = "cluster:";
export const TRAIL_EDGE_ID = "trail:previous";

const byId = (a: { id: string }, b: { id: string }) => (a.id < b.id ? -1 : a.id > b.id ? 1 : 0);

export interface SkyGraphInput {
  centre: ArtistSummary;
  neighborhood: Neighborhood;
  lens: Lens;
  /** The previous centre (last breadcrumb), drawn dimmed on a golden trail (FR-010). */
  previous: { mbid: string; name: string } | null;
}

export function toSkyGraph({ centre, neighborhood, lens, previous }: SkyGraphInput): SkyGraph {
  const centreId = centre.mbid.toLowerCase();
  const nodes = new Map<string, SkyNode>();
  const summaryNode = (a: ArtistSummary): SkyNode => ({
    id: a.mbid.toLowerCase(),
    label: a.name,
    role: a.mbid.toLowerCase() === centreId ? "centre" : "neighbour",
    kind: a.kind,
    genreFamily: a.genreFamily,
    prominence: Math.min(1, Math.max(0, toNumber(a.prominence))),
  });
  nodes.set(centreId, summaryNode(centre));
  for (const a of neighborhood.nodes) {
    const id = a.mbid.toLowerCase();
    if (!nodes.has(id)) nodes.set(id, summaryNode(a));
  }

  // FR-011: credit lines are only drawn in the Credits lens. FR-030: undated relations under the time slider are marked.
  const dateUnknown = new Set(neighborhood.dateUnknownEdges.map((id) => id.toLowerCase()));
  const edges: SkyEdge[] = neighborhood.edges
    .filter((e) => (e.type !== "credit" || lens === "credits") && nodes.has(e.from.toLowerCase()) && nodes.has(e.to.toLowerCase()))
    .map((e) => ({
      id: e.id,
      from: e.from.toLowerCase(),
      to: e.to.toLowerCase(),
      type: e.type,
      style: edgeStyle(e.type),
      role: e.role,
      period: { begin: e.period.begin, end: e.period.end, ended: e.period.ended },
      source: e.source,
      license: e.license,
      confidence: toNumber(e.confidence),
      derived: e.derived,
      ...(dateUnknown.has(e.id.toLowerCase()) ? { dateUnknown: true } : {}),
    }));

  // FR-013: "+N more" clusters hang off the centre.
  for (const c of neighborhood.clusters) {
    const hiddenCount = toNumber(c.hiddenCount);
    if (hiddenCount <= 0) continue;
    const id = `${CLUSTER_PREFIX}${c.relationType}`;
    nodes.set(id, {
      id,
      label: c.relationType,
      role: "cluster",
      kind: "cluster",
      genreFamily: null,
      prominence: 0,
      cluster: { relationType: c.relationType, hiddenCount },
    });
  }

  if (previous && previous.mbid !== centreId) {
    const existing = nodes.get(previous.mbid);
    if (existing) existing.role = "previous";
    else
      nodes.set(previous.mbid, {
        id: previous.mbid,
        label: previous.name,
        role: "previous",
        kind: "other",
        genreFamily: null,
        prominence: 0.2,
      });
    edges.push({
      id: TRAIL_EDGE_ID,
      from: previous.mbid,
      to: centreId,
      type: "trail",
      style: "trail",
      role: null,
      period: { begin: null, end: null, ended: false },
      source: "",
      license: "",
      confidence: 1,
      derived: false,
    });
  }

  return {
    centre: centreId,
    centreGenreFamily: centre.genreFamily,
    nodes: [...nodes.values()].sort(byId),
    edges: edges.sort(byId),
  };
}

/** The relation type that ties a node to the centre (its depth layer and its keyboard description). */
export function primaryTypeOf(graph: SkyGraph, nodeId: string): string | null {
  const node = graph.nodes.find((n) => n.id === nodeId);
  if (node?.cluster) return node.cluster.relationType;
  const direct = graph.edges.filter(
    (e) => e.style !== "trail" && ((e.from === nodeId && e.to === graph.centre) || (e.to === nodeId && e.from === graph.centre)),
  );
  const any = direct.length > 0 ? direct : graph.edges.filter((e) => e.style !== "trail" && (e.from === nodeId || e.to === nodeId));
  const types = any.map((e) => e.type).sort((a, b) => (DEPTH_BY_TYPE[b] ?? 0) - (DEPTH_BY_TYPE[a] ?? 0) || (a < b ? -1 : 1));
  return types[0] ?? null;
}

/**
 * Design 05: ring the members who join or leave in the chosen year. Only nodes in the sky get a mark; joining wins when a member both
 * leaves one stint and starts another in the same year. The layout does not depend on marks (NFR-02).
 */
export function withLineupMarks(graph: SkyGraph, changes: { joinIds: string[]; leaveIds: string[] } | null): SkyGraph {
  if (!changes || (changes.joinIds.length === 0 && changes.leaveIds.length === 0)) return graph;
  const joins = new Set(changes.joinIds.map((id) => id.toLowerCase()));
  const leaves = new Set(changes.leaveIds.map((id) => id.toLowerCase()));
  return {
    ...graph,
    nodes: graph.nodes.map((n) =>
      n.id === graph.centre ? n : joins.has(n.id) ? { ...n, mark: "joins" } : leaves.has(n.id) ? { ...n, mark: "leaves" } : n,
    ),
  };
}
