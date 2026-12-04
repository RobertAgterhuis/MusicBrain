"use client";

// Builds a seeded synthetic graph of `nodes` stars (centre + neighbours, ~1.5 edges per node, every edge style), lays it out with the
// production layout, renders it with the production three.js renderer and records frame intervals for 6 s after a 5 s warm-up.
// Results land on data attributes for the Playwright bench (e2e/bench.spec.ts).
import { useEffect, useRef } from "react";
import type { SkyEdgeStyle, SkyGraph, SkyTier } from "@/sky/port";
import { computeSkyLayout } from "@/sky/layout";
import { prng } from "@/sky/prng";

const STYLES: { type: string; style: SkyEdgeStyle }[] = [
  { type: "member_of", style: "solid" },
  { type: "side_project", style: "branching" },
  { type: "collaboration", style: "dashed" },
  { type: "similar_to", style: "glow" },
  { type: "influenced_by", style: "arrow" },
];
const FAMILIES = ["Rock", "Metal", "Pop", "Jazz", "Electronic", "HipHop", "Folk", "Classical", null];

function syntheticGraph(n: number): SkyGraph {
  const rnd = prng(20261204);
  const id = (i: number) => `00000000-0000-4000-8000-${i.toString(16).padStart(12, "0")}`;
  const nodes = Array.from({ length: n }, (_, i) => ({
    id: id(i),
    label: `Artist ${i}`,
    role: i === 0 ? ("centre" as const) : ("neighbour" as const),
    kind: rnd() < 0.5 ? "group" : "person",
    genreFamily: FAMILIES[Math.floor(rnd() * FAMILIES.length)] ?? null,
    prominence: rnd(),
  }));
  const edges = [];
  for (let i = 1; i < n; i++) {
    const s = STYLES[i % STYLES.length]!;
    const from = rnd() < 0.6 ? 0 : 1 + Math.floor(rnd() * (n - 1));
    const extra = rnd() < 0.5;
    for (const [a, b] of extra
      ? [
          [from, i],
          [i, 1 + Math.floor(rnd() * (n - 1))],
        ]
      : [[from, i]]) {
      if (a === b) continue;
      edges.push({
        id: `e${edges.length}`,
        from: id(a!),
        to: id(b!),
        type: s.type,
        style: s.style,
        role: null,
        period: { begin: null, end: null, ended: false },
        source: "MusicBrainz",
        license: "CC0-1.0",
        confidence: 0.9,
        derived: false,
      });
    }
  }
  return { centre: id(0), centreGenreFamily: "Rock", nodes, edges };
}

function gpuName(): string {
  const gl = document.createElement("canvas").getContext("webgl2");
  const ext = gl?.getExtension("WEBGL_debug_renderer_info");
  return ext && gl ? String(gl.getParameter(ext.UNMASKED_RENDERER_WEBGL)) : "unknown";
}

export function SkyBench({ nodes, tier }: { nodes: number; tier: SkyTier }) {
  const host = useRef<HTMLDivElement>(null);
  useEffect(() => {
    const el = host.current;
    if (!el) return;
    let stop = false;
    let dispose = () => {};
    void (async () => {
      const graph = syntheticGraph(nodes);
      const layout = computeSkyLayout(graph, 1);
      const { createThreeSkyRenderer } = await import("@/sky/three/three-sky-renderer");
      const renderer = createThreeSkyRenderer(el, { tier, labels: { cameFrom: "came from", more: (t, c) => `+${c} ${t}` } });
      dispose = () => renderer.dispose();
      renderer.setGraph(graph, layout);
      el.dataset.gpu = gpuName();
      el.dataset.edges = String(graph.edges.length);
      const frames: number[] = [];
      let last = 0;
      const warmUntil = performance.now() + 5000; // steady state: the adaptive pixel ratio converges within ~3 s
      const endAt = warmUntil + 6000;
      const tick = (t: number) => {
        if (stop) return;
        if (t >= warmUntil && last) frames.push(t - last);
        last = t;
        if (t < endAt) requestAnimationFrame(tick);
        else {
          const sorted = [...frames].sort((a, b) => a - b);
          const p95 = sorted[Math.floor(sorted.length * 0.95)] ?? 0;
          el.dataset.frames = String(frames.length);
          el.dataset.p95 = p95.toFixed(2);
          el.dataset.fps = (1000 / (frames.reduce((a, b) => a + b, 0) / frames.length)).toFixed(1);
        }
      };
      requestAnimationFrame(tick);
    })();
    return () => {
      stop = true;
      dispose();
    };
  }, [nodes, tier]);
  return <div ref={host} data-testid="bench" className="absolute inset-0" />;
}
