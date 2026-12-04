// Seeded layout in a Web Worker (ADR 0005): graphology + ForceAtlas2, initial positions from the seeded PRNG.
import Graph from "graphology";
import forceAtlas2 from "graphology-layout-forceatlas2";
import { buildFixture, DEPTH_BY_TYPE, prng, RELATION_TYPES } from "./fixture";

self.onmessage = (event: MessageEvent<{ seed: number }>) => {
  const started = performance.now();
  const { seed } = event.data;
  const fx = buildFixture(seed);
  const graph = new Graph({ type: "undirected" });
  const rnd = prng(seed ^ 0x5eed);
  for (let i = 0; i < fx.nodeCount; i++) graph.addNode(i, { x: rnd() * 1000 - 500, y: rnd() * 1000 - 500 });
  for (let e = 0; e < fx.edgeSource.length; e++) graph.addEdge(fx.edgeSource[e], fx.edgeTarget[e]);
  forceAtlas2.assign(graph, { iterations: 300, settings: { ...forceAtlas2.inferSettings(graph), barnesHutOptimize: true, gravity: 1.5, scalingRatio: 4 } });

  const xyz = new Float32Array(fx.nodeCount * 3);
  let maxR = 0;
  graph.forEachNode((key, a) => { maxR = Math.max(maxR, Math.hypot(a.x as number, a.y as number)); void key; });
  graph.forEachNode((key, a) => {
    const i = Number(key);
    xyz[i * 3] = (a.x as number) / maxR;
    xyz[i * 3 + 1] = (a.y as number) / maxR;
    xyz[i * 3 + 2] = DEPTH_BY_TYPE[RELATION_TYPES[fx.dominantType[i]]] + (rnd() - 0.5) * 0.08;
  });
  // FNV-1a over the bytes: the reproducibility check compares this across runs and browsers.
  const bytes = new Uint8Array(xyz.buffer);
  let h = 0x811c9dc5;
  for (let i = 0; i < bytes.length; i++) { h ^= bytes[i]; h = Math.imul(h, 0x01000193) >>> 0; }
  (self as unknown as Worker).postMessage({ xyz, hash: h.toString(16).padStart(8, "0"), layoutMs: performance.now() - started }, [xyz.buffer]);
};
