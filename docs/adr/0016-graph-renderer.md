# 0016 — Graph renderer for the v3 visual direction: three.js

- **Status:** Accepted (2026-12-04, the user chose B: three.js) — **deviates from the brief (§6.2 names Sigma.js)**; supersedes the renderer part of ADR 0005
- **Date:** 2026-12-04
- **Decision makers:** the user (product owner), Claude (proposal)
- **Related:** D-17, OQ-16; FR-010…FR-015, FR-100, FR-102; NFR-01, NFR-02; brief §6.2; ADR 0005 (amendment "visual direction v3");
  evidence `spikes/renderer/` (README, `results/results.json`, screenshots)

## Context

ADR 0005 chose Sigma.js v3 + graphology, as the brief (§6.2) names. The user then chose the "v3 extreme" design (D-17): perspective depth with
mouse parallax and a slow orbit, depth of field, bloom and diffraction spikes, photons flowing along factual edges, an aurora ribbon for
`similar_to`. Sigma is a 2D renderer, so the ADR 0005 amendment reopened the renderer (OQ-16) and asked for a time-boxed spike with a pass mark:
**≥ 50 fps (p95 frame time ≤ 20 ms) at 2,000 nodes on a mid-range laptop**, seeded layout reproducible, hover and keyboard focus working.

## Options

### A — Sigma.js v3 + graphology with custom WebGL programs
A custom node program (white-hot core, halo, diffraction spikes for the top 3 % by prominence, depth fade and depth-of-field softening) and a
custom edge program (solid, dashed, aurora, thin credit lines, photons as moving pulses in the fragment shader). Two ways to get depth:
- **A-gpu:** node and edge vertex shaders apply the 3D rotation and perspective from uniforms (`u_yaw`, `u_pitch`); z is a node attribute.
  Per frame only uniforms change; Sigma re-renders without re-indexing. Sigma's picking pass uses the same shaders, so hover hit-testing
  stays exact.
- **A-cpu:** positions are re-projected on the CPU and written into the graphology graph every frame; Sigma re-processes everything.

### B — three.js (plain; react-three-fiber is a thin wrapper and was not needed to measure)
`Points` with a custom shader for stars, `LineSegments`/`LineDashedMaterial` for edges, a ribbon mesh for the aurora, GPU-animated particles
on ~300 factual edges, a real perspective camera, and full-screen `UnrealBloomPass` post-processing. Hit-testing is our own (CPU
screen-space nearest within 12 px, on pointer move); labels, focus ring and edge hover are our own code.

## Evidence (spike, 2026-12-04)

Same fixture (2,000 nodes, 3,000 edges, 8 relation types, seed 1979), same seeded ForceAtlas2 layout in a Web Worker. Edge (Chromium),
1440×900, 10 s after a 2 s warm-up, vsync and frame-rate limit off, **GPU sync every frame** (1-px `readPixels`), so frame time includes GPU
work and is an upper bound. CPU throttling via CDP. Machine: Core Ultra 9 285K; "dGPU" = RTX 5070 Ti, "iGPU" = Intel Graphics (Arrow Lake,
integrated), our stand-in for a mid-range laptop GPU.

| Config | A-gpu p95 (ms) / fps | A-cpu p95 (ms) / fps | B three.js p95 (ms) / fps |
|---|---|---|---|
| dGPU, CPU 1× | 1.7 / 811 | 2.9 / 451 | 0.9 / 1,629 |
| dGPU, CPU 4× | 2.8 / 508 | 12.7 / 103 | 2.4 / 612 |
| iGPU, CPU 1× | 5.4 / 241 | 6.6 / 193 | 4.2 / 318 |
| **iGPU, CPU 4×** (mid-range laptop proxy) | **8.1 / 166** | **32.5 / 67** ❌ | **5.5 / 232** |
| iGPU, DPR 2, CPU 1× | 13.2 / 117 | 7.9 / 147 | 9.3 / 126 |
| **iGPU, DPR 2, CPU 4×** (worst case) | **10.5 / 112** | **33.0 / 63** ❌ | **10.7 / 108** |

All three: layout hash identical across loads (`1eacc79d`), layout 1.2–1.3 s in the worker, hover picks the node under the cursor, keyboard
focus reaches the canvas and moves between nodes, zero console errors. With vsync on, every variant held 60 fps on both GPUs.

Findings:
1. **A-gpu and B both pass** the 50 fps mark with a wide margin everywhere (worst p95 10.7 ms).
2. **A-cpu fails** (p95 ≈ 33 ms ≈ 30 fps) under CPU throttling: re-projecting through the graph model every frame is the bottleneck. Any 3D
   effect on Sigma must live in the shaders.
3. B is faster on a fast GPU, but on the iGPU at DPR 2 (high-density laptop screens) the full-screen bloom costs about as much as
   A's per-star halos: the two are equal where it matters.
4. Visually both reach the v3 look; B's bloom is a true full-screen glow, while A's glow is per star (halo plus spikes). The bloom also lifts
   the black background slightly (tone mapping), which would need tuning.

## Evaluation

| Criterion | A — Sigma v3, shader projection | B — three.js |
|---|---|---|
| Determinism | + same seeded layout; rendering is a pure function of layout + camera uniforms | + same |
| Technology independence | 0 graphology model stays; renderer-specific GLSL is small (2 programs) | 0 three.js is widely used; scene code is renderer-specific |
| Modularity | + graph model (graphology) and rendering stay separate, as ADR 0005 designed | 0 we build the graph layer (picking, labels, hover, clusters) ourselves |
| Coupling | 0 depends on Sigma's program API (renderer-internal context map used once, for diagnostics only) | + no graph-library coupling |
| Idempotency | n/a | n/a |
| Security | 0 same (no extra network, CSP unchanged) | 0 same |
| Scalability | + 2,000 nodes with large margin; Sigma's picking and culling scale further | + fastest raw rendering; picking is O(n) on pointer move (fine at 2,000, needs a spatial index beyond ~20,000) |
| Observability | 0 frame-time telemetry identical in both | 0 |
| Testability | + Sigma events (`enterNode`, `clickNode`) are testable in Playwright as in the spike | 0 our own hit-testing needs its own tests |
| Maintainability | + **brief-conform**; less own code (picking, camera, events, clustering hooks from Sigma) | − more own code for what Sigma gives (events, picking, label collision, edge hover) |
| Operational complexity | 0 | 0 |
| TCO | + less code to own; renderer chunk 166 kB minified (Sigma + programs) | − more code to own; renderer chunk 557 kB minified (three + post-processing) |
| v3 fidelity | 0 per-star glow; no full-screen bloom pass | + true bloom and real 3D camera |

## Decision

**B — three.js (plain, no react-three-fiber), chosen by the user on 2026-12-04** after seeing both options with the evidence above. Claude
recommended A (no brief deviation, less own code, smaller bundle); the user preferred B's true full-screen bloom and real 3D camera, which
serve the v3 "extreme" direction (D-17) best. Both pass the performance mark; B is fastest on the mid-range proxy (5.5 ms vs 8.1 ms p95).

Rules that follow:
- **The renderer sits behind a port** (`SkyRenderer`: `setGraph`, `focus`, `travelTo`, `setTier`, events `select`/`hover`/`focusChange`) so the
  rest of the frontend never imports three.js; a second renderer (or a fallback) can replace it without touching pages or state.
- Layout stays in the worker with a seeded algorithm (NFR-02); the renderer only draws positions it is given.
- Picking, labels, keyboard focus and the focus ring are **our code** (spike: GPU picking by id buffer + an HTML/SVG overlay for labels). They are
  Standard-tier code with Playwright picking, keyboard and axe tests; the list view (FR-100) stays the accessible equivalent.
- Effect tiers (ADR 0005 amendment) are switched via post-processing passes and uniforms: full → reduced (no bloom spikes, no particles) →
  flat → static (reduced motion, FR-102).
- Bundle budget: the renderer is a dynamically imported chunk, loaded after the SSR artist page is visible (LCP < 2.5 s stays measured).
- The frontend render benchmark in CI uses this spike's harness (fixture, frame clock, GPU sync) with the 20 ms p95 budget.

## Consequences

- **Brief deviation**, confirmed by the user: §6.2 names Sigma.js; the renderer is three.js. ADR 0005's renderer paragraph is superseded by this
  ADR; the rest of ADR 0005 stands. OQ-16 is closed.
- More own code than A: picking, labels, events and hit-testing for keyboard users (estimated a few hundred lines), at Standard tier.
- Larger renderer chunk (≈ 557 kB vs 166 kB, uncompressed); loaded lazily so it does not count toward the artist page's LCP.
- three.js releases often and breaks APIs between minor versions: the version is pinned (lockfile) and upgrades go through the benchmark.

## Known limitations of the evidence

- The "mid-range laptop" is a proxy: this machine's integrated GPU plus 4× CPU throttling, not a real laptop. Thermal throttling and a
  weaker GPU were not measured.
- Headless Edge; frame times use a GPU sync per frame (upper bound, not presentation timing). WebGL GPU timer queries were not available.
- Fixture is synthetic (preferential attachment), not the MusicBrainz graph; the real neighbourhood in Phase 1 is capped at 40 nodes per
  expansion (FR-013), so 2,000 nodes is the stress case, not the common one.
- Warp transition, supernova, beat-reactive centre and the nebula backdrop were not part of the spike (they are cheap full-screen or
  single-object effects in either option).

Screenshots (iGPU): `spikes/renderer/results/A-sigma-gpu-iGPU.png`, `A-sigma-cpu-iGPU.png`, `B-three-iGPU.png` (and `-dGPU`, `-iGPU-dpr2`).

## Amendment 2026-12-04 — measured on the production renderer (slice 1.7)

Same method as the spike (`perf/render/sky-bench.mjs`: Edge, 1440×900, vsync and frame-rate limit off, synthetic seeded graph of 2,000
nodes and 3,025 edges in every style, production layout and `three-sky-renderer`, 6 s after a 5 s warm-up; results
`perf/render/results-2026-12-04.json`).

- **First run failed** under 4× CPU throttling (p95 ≈ 31 ms on both GPUs) and on the iGPU at DPR 2 (≈ 40 ms). Cause on the CPU side: the
  label overlay sorted all nodes, measured every label and tested collisions against every placed label, every frame, and read the host
  size from the DOM per node. **Fixed (Claude):** label order and text widths cached per graph, a grid for collisions, at most 150 labels
  per frame (the list view always has every name), size cached on resize; and an **adaptive pixel ratio** that steps down (never up) while
  the p90 frame interval exceeds 20 ms. Pixels only: positions and the layout hash are unaffected (NFR-02).
- **After the fix** (p95 frame time, pass ≤ 20 ms): dGPU 1.7–6.3 ms; **iGPU at DPR 1 (≈ mid-range laptop) 8.1–13.0 ms, also at 4× CPU
  throttling — NFR-01 met**. iGPU at DPR 2: mean 63–78 fps but p95 20.7–60 ms — **not met**. Even an idle page (static tier, no rendering)
  has p95 ≈ 18 ms there in this headless set-up, and the flat tier (no bloom) costs the same as full, so bloom is not the cause; the
  compositing of two full-screen canvases at DPR 2 is the leading suspect. The pixel ratio converges to 1 within ≈ 3 s.
- **Known limitation** (gate report): high-DPI screens with an integrated GPU at 2,000 nodes. Real neighbourhoods are capped at 40 nodes per
  expansion (FR-013), where the sky is far below this load. Follow-up on the BACKLOG: labels as WebGL sprites (one canvas), and a tier
  step-down when the pixel ratio is already 1.
