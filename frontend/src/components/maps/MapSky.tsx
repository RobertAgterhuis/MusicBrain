"use client";
// FR-091: a map in the sky with the fixed map-layout-v1 (sunflower spiral in map order); keyboard walks the map's order.
import { useMemo } from "react";
import { SkyHost } from "@/components/sky/SkyHost";
import type { SkyGraph } from "@/sky/port";
import { mapLayout } from "@/sky/map-layout";
import { artistHref } from "@/state/url-state";

export function MapSky({
  graph,
  label,
  panelInset,
  leftInset,
}: {
  graph: SkyGraph;
  label: string;
  panelInset?: number;
  leftInset?: number;
}) {
  const order = useMemo(() => graph.nodes.map((n) => n.id), [graph]);
  const layout = useMemo(() => mapLayout(order), [order]);
  return (
    <SkyHost
      graph={graph}
      seed={0}
      lens="people"
      trail={[]}
      centreName={graph.nodes[0]?.label ?? ""}
      fixedLayout={layout}
      order={order}
      travelHref={(id) => artistHref(id)}
      label={label}
      labelCentre
      panelInset={panelInset}
      leftInset={leftInset}
    />
  );
}
