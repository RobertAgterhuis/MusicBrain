# 0005 — Frontend stack: Next.js App Router, Sigma.js, TanStack Query, Zustand

- **Status:** Accepted (Phase 0 gate, 2026-12-04); **renderer part superseded by [ADR 0016](0016-graph-renderer.md)** (three.js, D-18)
- **Date:** 2026-12-04
- **Decision makers:** the user (product owner), Claude (proposal)
- **Related:** D-06, D-12, D-14, D-15; FR-001…FR-015, FR-040…FR-042, FR-070, FR-100…FR-102; NFR-01, NFR-02; brief §6.2; ADR 0006, 0010, 0012; kit rules 01, 07, 13, 21 (adapted, see `docs/fabricsuite-kit-summary.md`)

## Context

The brief (§6.2) prescribes a modern web frontend in which the graph is the hero. The kit's Blazor Server + Radzen stack does not apply (D-15,
conflict C3). Forces:

- **Indexable artist pages** (FR-003): server-rendered HTML with name, bio summary, key relations and attribution, then hydration into the
  interactive graph. Artist page LCP < 2.5 s (NFR-01).
- **A large interactive graph**: ≥ 50 fps with 2,000 nodes on a mid-range laptop (NFR-01), typed edge styles (FR-011), bloom animations
  (FR-002) that respect `prefers-reduced-motion` (FR-102).
- **Determinism** (NFR-02): the same URL gives the same view, including the layout, so the layout must be seeded.
- **URL as the single source of truth** for shareable state (FR-070).
- **No business logic in the frontend** (brief §6.2): ranking, path finding, licence rules and quotas live in the API.
- **Accessibility**: an equivalent keyboard-navigable list/tree view (FR-100), WCAG 2.1 AA.
- **Two UI languages** (D-06, ADR 0012).

Facts checked on 2026-12-04:
- **Next.js 16** is the current major version (released 21 October 2025, Active LTS; 16.4.x in October 2026)
  ([nextjs.org/blog/next-16](https://nextjs.org/blog/next-16), [support policy](https://nextjs.org/support-policy)).
- **nuqs** is a type-safe search-params state manager with an App Router adapter, shallow URL updates by default and type-safe `searchParams`
  in server components ([github.com/47ng/nuqs](https://github.com/47ng/nuqs)).

**Assumption:** Sigma.js v3 with WebGL meets the 2,000-node / 50 fps target. Sigma is designed for thousands of nodes; we will measure it with the
frontend render benchmark (brief §7) in Phase 1.

## Options

### A — Next.js (App Router) + Sigma.js v3 / graphology + TanStack Query + Zustand + nuqs (the brief's stack)
Server components for `/artist/{mbid}`. The graph is a client component: Sigma.js v3 (WebGL) on a graphology model, with ForceAtlas2 running in a
Web Worker (`graphology-layout-forceatlas2/worker`) and positions seeded from the MBID. TanStack Query holds server state, Zustand holds
ephemeral UI state, and nuqs reads and writes the URL. Motion handles animations, Tailwind + shadcn/ui the components, next-intl the languages.

### B — Vite SPA (React) + the same graph libraries, with a separate prerender step for artist pages
A lighter build without a Node server at runtime. Indexable pages need a prerender or SSR add-on, which means 2.5 M+ artist pages are either
built ahead of time or served by a second rendering service.

### C — Blazor (kit stack) with a JS interop graph
Keeps C# end to end and follows the kit. The graph must still be Sigma.js through JS interop. SSR + hydration of a WebGL component, URL state and
the React ecosystem (shadcn/ui, Motion, next-intl) are all lost or rebuilt by hand. The user has already ruled this out (D-15).

### Sub-decision — URL codec: nuqs vs an own codec
- **nuqs**: maintained, typed parsers, App Router adapter, server cache for RSC.
- **Own codec**: full control over the compact encoding of expanded node lists, but it is code we have to own and test.

## Evaluation

| Criterion | A — Next.js + Sigma | B — Vite SPA + prerender | C — Blazor + interop |
|---|---|---|---|
| Determinism | + seeded worker layout; URL state via typed parsers; same URL → same view | + same graph libs; prerendered HTML can go stale against the data version | 0 same JS layout, but state is split over circuit and URL |
| Technology independence | 0 tied to Next.js/Vercel conventions, but deployable as a standalone Node container | + plain React | − Blazor ties the UI to .NET; graph still in JS |
| Modularity | + server/client component split; graph isolated in one client package | + | 0 |
| Coupling | + only the generated API client (ADR 0010) talks to the backend | + | 0 interop boundary in every graph feature |
| Idempotency | n/a (rendering) — GETs only, cacheable | n/a | n/a |
| Security | + server components keep tokens server-side; CSP via middleware | 0 all tokens in the browser | + server-side |
| Scalability | + RSC + HTTP caching (ETags from the API) | − millions of prerendered pages or a second SSR service | − a server circuit per user |
| Observability | + OpenTelemetry for Next.js (`instrumentation.ts`), browser traces propagated (ADR 0015) | 0 browser only | + .NET OTel |
| Testability | + Playwright + axe; Vitest for client logic | + | 0 bUnit + interop mocks |
| Maintainability | + the brief's stack, large ecosystem | 0 extra prerender machinery | − hand-built equivalents of shadcn/Motion |
| Operational complexity | 0 one Node container | − build pipeline for pages | + one .NET host |
| TCO | + | − | − |

URL codec: **nuqs** (+ maintained, typed, RSC-aware) beats an own codec (− code to own) on maintainability and testability. Determinism is
equal: both are pure functions of the URL.

## Decision

1. **Next.js 16 (App Router)** with TypeScript `strict: true` (plus `noUncheckedIndexedAccess`), run as a standalone Node container
   (`output: "standalone"`). No Vercel-only features.
2. **Server components** render `/[locale]/artist/[mbid]` (FR-003) from the API. The graph, search typeahead and side-panel interactions are
   client components. **No business logic in the frontend or the Next.js server layer**: anything that ranks, filters, computes paths, enforces
   licences or counts quotas is an API call. An ESLint rule bans imports from the domain-like folders into `app/`, and a review checklist item
   backs it up.
3. **Graph:** Sigma.js v3 + graphology. ForceAtlas2 runs in a Web Worker, with initial positions from a seeded PRNG (seed = hash of centre
   MBID + data version + the URL `seed` parameter). Iteration count is fixed per graph size, so the same input gives the same layout (NFR-02).
   Edge programs per relation type implement FR-011. `similar_to` is drawn as a glow, never as a line.
4. **Optional 3D showcase** with `3d-force-graph` (three.js), loaded via `next/dynamic` only when the user turns it on. It is not part of
   any P1 journey or the performance budget.
5. **State:** the URL is the single source of truth for shareable state (FR-070) through **nuqs** parsers in one module
   (`frontend/src/state/url-state.ts`). TanStack Query holds server state, keyed by the URL state. Zustand holds only non-shareable UI state
   (hover, panel open, animation phase).
6. **Motion** for bloom and transitions. `useReducedMotion()` (and the CSS media query) turns animations into instant state changes (FR-102).
7. **Tailwind CSS + shadcn/ui**, themed only through the design-token package (ADR 0006). **next-intl** for languages (ADR 0012).
8. **API access only through the generated TypeScript client** (`packages/api-client`, ADR 0010). There are no hand-written DTOs.
9. **List view** (FR-100): a keyboard-navigable tree (ARIA `tree` pattern) built from the same neighbourhood response as the graph.
   Playwright + axe tests cover every page and the list view.

## Amendment — visual direction v3 (2026-12-04, D-17)

The user chose the "v3 extreme" design (`docs/design/`): perspective depth with mouse parallax and a slowly orbiting constellation,
depth of field, bloom and diffraction spikes, particles flowing along factual edges, an aurora ribbon for `similar_to`, a beat-reactive centre
star, a cinematic intro and a warp transition. Consequences for this ADR:

- **The renderer is reopened; graphology, the seeded layout worker, TanStack Query, Zustand and nuqs stay.** Sigma.js v3 is a 2D renderer;
  depth, perspective and full-screen bloom need either (a) Sigma v3 with custom WebGL node/edge programs and a perspective camera in the vertex
  shader, or (b) three.js (react-three-fiber) with instanced meshes and a post-processing bloom pass as the primary renderer, with the layout still
  computed in 2D(+z) by the worker.
- **Decision deferred to a Phase 1 spike** (time-boxed): both options render the same 2,000-node fixture with all v3 effects on a mid-range laptop;
  pass = ≥ 50 fps p95 frame time ≤ 20 ms (NFR-01), seeded layout reproducible, keyboard/list-view parity unchanged. The winner gets its own ADR.
- **Effect tiers** (deterministic, from a capability check and the measured frame time): *full* (all effects) → *reduced* (no depth of field, fewer
  particles) → *flat* (v2 look: 2D, no bloom pass) → *static* (`prefers-reduced-motion`: no animation at all). The tier never changes data or
  interaction, only rendering.
- **Brief deviation to confirm at the Phase 0 gate:** the brief (§6.2) names Sigma.js v3; option (b) would replace it as the main renderer.
- **Beat reactivity** cannot read audio from third-party embeds (cross-origin iframes); it is driven by the track's tempo (BPM) and the play state
  reported by the embed's player API. The BPM source is open (OQ-15).

## Consequences

- **Positive:**
  - Indexable artist pages and the interactive graph share one codebase and one data contract.
  - Determinism can be tested as a pure function: URL + data version → layout positions (snapshot test with a fixed seed).
- **Negative:**
  - Two runtimes (Node and .NET), so two dependency trees to scan.
  - The Next.js upgrade cadence is fast. We pin exact versions with a lockfile (NFR-03) and Dependabot proposes upgrades.
- **Next:**
  - Phase 0 creates the `frontend/` skeleton (no UI before the design gate, D-12).
  - Phase 1 adds the frontend render benchmark (2,000 nodes) and the layout-determinism test.
- **Revisit triggers:**
  - Sigma misses 50 fps at 2,000 nodes → evaluate cosmos.gl or a reduced-edge renderer.
  - nuqs cannot express expanded-node lists compactly → an own codec behind the same module.

## Known limitations

- ForceAtlas2 is deterministic only for the same library version, iteration count and seed. A library upgrade can move nodes, so the
  determinism test pins the version and is updated deliberately.
- Very long URLs (many expanded nodes) can hit browser or proxy limits (about 8 KB is safe). Beyond that, a server-side "saved state" id is a
  backlog option, but it is not stateless.
- SSR of the WebGL graph itself is not possible. The server HTML shows the list of key relations, and the graph appears after hydration.
