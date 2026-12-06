/**
 * Rule `route-label-v1` (design 04, Claude's choice at integration): the artist that names each route in "Other routes of equal length".
 * Routes of equal length often share their first artists (Bo Diddley → QOTSA: all four go via The Louisiana Gator Boys), so the first
 * artist between the ends does not tell them apart. A route is named by its first artist between the ends that no other route has at
 * the same position; when there is none, by its first artist that differs from at least one other route; and failing that (a single
 * route, or identical artists), by its first artist between the ends. A route with no artist between the ends gets no name (`null`).
 */
export function routeLabelIndexes(routes: readonly { nodes: readonly { mbid: string }[] }[]): (number | null)[] {
  return routes.map((route, i) => {
    const last = route.nodes.length - 1;
    if (last < 2) return null;
    const others = routes.filter((_, j) => j !== i);
    let firstDiffering: number | null = null;
    for (let p = 1; p < last; p++) {
      const id = route.nodes[p]!.mbid;
      const sharedBy = others.filter((o) => o.nodes[p]?.mbid === id).length;
      if (sharedBy === 0) return p;
      if (firstDiffering === null && sharedBy < others.length) firstDiffering = p;
    }
    return firstDiffering ?? 1;
  });
}

type RouteShape = { nodes: readonly { mbid: string }[]; hops: readonly { relation: { type: string; role?: string | null } }[] };

/**
 * Part of `route-label-v1`: since Discogs credits two artists are often linked twice (producer and performer), so two routes can visit the
 * same artists and differ only in a relation. For a route that shares all its artists with another route, the first hop whose relation
 * (type and role) differs from such a route is returned, so the card can name it; `null` for a route whose artists are its own.
 */
export function routeRelationHops(routes: readonly RouteShape[]): (number | null)[] {
  const key = (r: RouteShape) => r.nodes.map((n) => n.mbid).join(" ");
  const kind = (h: RouteShape["hops"][number]) => `${h.relation.type}/${h.relation.role ?? ""}`;
  return routes.map((route, i) => {
    const twins = routes.filter((o, j) => j !== i && key(o) === key(route));
    if (twins.length === 0) return null;
    const hop = route.hops.findIndex((h, p) => twins.some((o) => o.hops[p] && kind(o.hops[p]!) !== kind(h)));
    return hop < 0 ? null : hop;
  });
}
