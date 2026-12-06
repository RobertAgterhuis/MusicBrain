"use client";

// The route in the sky (FR-051): the left-to-right path layout is computed here (typed arrays do not cross the server/client boundary),
// keyboard order follows the route, and selecting a star opens that artist.
import { useMemo } from "react";
import { SkyHost } from "@/components/sky/SkyHost";
import { pathLayout } from "@/sky/path-layout";
import type { SkyGraph } from "@/sky/port";
import { artistHref } from "@/state/url-state";

export function PathSky({ graph, order, label, panelInset }: { graph: SkyGraph; order: string[]; label: string; panelInset?: number }) {
  const layout = useMemo(() => pathLayout(order), [order]);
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
    />
  );
}
