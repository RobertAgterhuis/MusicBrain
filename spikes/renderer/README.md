# Renderer spike — OQ-16 (Phase 1 slice 1.1)

Throwaway spike, **not** an npm workspace and not production code. Evidence for [ADR 0016](../../docs/adr/0016-graph-renderer.md).

Both pages render the same deterministic fixture (`src/fixture.ts`: 2,000 nodes, 3,000 edges, the 8 relation types, seed 1979) with the
same seeded ForceAtlas2 layout computed once in a Web Worker (`src/layout.worker.ts`), plus a depth (z) per relation type as in the v3 design.

| Page | Renderer | 3D projection |
|---|---|---|
| `a-sigma.html?mode=gpu` | Sigma.js 3.0.3 + graphology, custom node program (core, halo, diffraction spikes, depth of field) and custom edge program (solid, dashed, aurora, thin, photons) | in the vertex shaders (uniforms only per frame; Sigma re-renders without re-indexing) |
| `a-sigma.html?mode=cpu` | same programs | positions re-projected on the CPU and written into the graph every frame (Sigma re-processes) |
| `b-three.html` | three.js 0.187: Points with a custom shader, LineSegments / LineDashedMaterial, ribbon mesh for aurora, GPU-animated photons on ~300 factual edges, UnrealBloomPass | perspective camera; the group rotates (orbit + parallax) |

Shared in `src/harness.ts`: camera (bounded sway + mouse parallax), label overlay for the 40 most prominent nodes, focus ring, keyboard
cycling (arrow keys, `aria-live`), frame clock. Add `&sync=1` to wait for the GPU at the end of every frame (1-px `readPixels`), so frame time
includes GPU work.

```bash
npm install --workspaces=false
npm run build
node scripts/measure.mjs results   # Edge (channel msedge), 1440×900; dGPU, iGPU, iGPU at DPR 2; CPU throttling 1× and 4×
```

`results/results.json` and the screenshots are the evidence used in the ADR.
