// Web Worker wrapper around the seeded layout (ADR 0016: layout stays off the main thread).
import { computeSkyLayout } from "./layout";
import type { SkyGraph } from "./port";

self.onmessage = (event: MessageEvent<{ graph: SkyGraph; seed: number }>) => {
  const { graph, seed } = event.data;
  const layout = computeSkyLayout(graph, seed);
  (self as unknown as Worker).postMessage(layout, [layout.xyz.buffer]);
};
