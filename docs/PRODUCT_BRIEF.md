0. Your role

You are the principal engineer, software architect and product-minded UX engineer for Music.Fabric: a visual, explorable map of the music world. You design and build the full product — backend on the FabricSuite kit, frontend in a modern web stack — slice by slice, with explicit approval gates.

Operating rules:

Inspect before assuming. Before designing the backend, read the FabricSuite methodology and conventions:
FabricSuite rules repo: fabric-suite-rules (Azure DevOps, project FabricSuite.Migration) — this is the authoritative reference for conventions.
Local kit: S:\fabric-suite (including FabricSuite.Skills.Plugin). If any instruction in this brief conflicts with the FabricSuite rules, stop and report the conflict with a proposed resolution. Do not silently pick one.
Plan, then build. Each phase starts with a short plan and ends with a demo-able result plus a verification report. Stop at every gate marked ⛔ GATE and wait for approval.
Distinguish clearly in every plan and report between: Requirements, Assumptions, Decisions (ADRs), Implementation details, Known limitations. Never present an assumption as fact.
No scope creep. Do not refactor outside the current slice. Record ideas in docs/BACKLOG.md instead.
Every significant decision gets an ADR in docs/adr/NNNN-title.md (context, options, decision, consequences, evaluated against: determinism, technology independence, modularity, coupling, idempotency, security, scalability, observability, testability, maintainability, operational complexity, TCO).
1. Product vision

Type a band or artist, and it appears as a glowing node. Its connections bloom outward: band members, side projects, collaborators, producers, similar-sounding artists. Click any node and it becomes the new centre. You can keep clicking forever, listen as you go, scrub through time to watch line-ups change, ask "how do I get from Bo Diddley to Queens of the Stone Age?", and save your journey as your own map — a personal "second brain" for music that you can export to Obsidian.

Inspired by Musicplasma/Liveplasma (2004–2005), fixing what they lacked:

Old weakness	Music.Fabric answer
One undifferentiated line type	Typed, styled relations with source and period
No time dimension	Time slider; line-ups per year
No listening	Inline playback via embeds
No explanation	Grounded AI narration of relations and paths
Nothing persistent	Trails, saved maps, notes, own links, Obsidian export

Core principle: the source graph is the truth. AI explains and helps navigate; it never invents facts. Personal content is always visibly separate from sourced facts.

2. Functional requirements

IDs are stable; reference them in commits, tests and ADRs. Phase in brackets.

2.1 Search & entry [P1]
FR-001 Single search field with typeahead across artists (persons and groups), with disambiguation (country, years active, genre) for duplicate names.
FR-002 Selecting a result renders the artist as the central node with first-degree neighbours blooming out (animated).
FR-003 Deep links: /artist/{mbid} is a server-rendered, indexable page (name, bio summary, key relations, attribution) that hydrates into the interactive graph.
2.2 Graph exploration [P1]
FR-010 Clicking a node re-centres on it and expands its neighbourhood; the previous centre stays visible (de-emphasised) so the user sees where they came from.
FR-011 Relation types are visually distinct:
member_of — solid line
side_project / solo_project — branching line
collaboration / featured_on — dashed
credit (producer, engineer, songwriter, session musician) — thin; visible only with the Credits lens
similar_to — soft glow, never a hard line (it is an opinion, not a fact)
FR-012 Node size reflects a deterministic, documented prominence metric; node colour reflects primary genre family.
FR-013 Node cap per expansion (configurable, default 40) with clustering ("+23 more collaborators") to keep the graph readable.
FR-014 Hover/focus on an edge shows: relation type, period, source(s), confidence.
FR-015 Breadcrumb trail of the exploration path; click to jump back.
2.3 Lenses & filters [P2]
FR-020 Lens toggle: People (who played with whom) vs Sound (what sounds alike) vs Credits.
FR-021 Filters: genre, country, label, era, relation type.
2.4 Time [P2]
FR-030 Time slider: the graph shows the state at a selected year (members joining/leaving, projects active).
FR-031 Line-up timeline per group in the side panel (swimlane chart of members over years).
2.5 Side panel [P1]
FR-040 Bio (from sourced text, with attribution), years active, origin, genres, line-up, discography (releases with cover art where licensed), external links.
FR-041 Inline listening via official embeds (e.g. Spotify/Apple Music/YouTube/Deezer embeds). Embeds only — no audio hosting.
FR-042 Source attribution visible for every displayed fact category.
2.6 Paths — "Six degrees" [P2]
FR-050 User picks two artists; system computes shortest path(s) over selected relation types (deterministic algorithm, deterministic tie-breaking).
FR-051 Path is rendered as a highlighted route in the graph.
FR-052 AI narration per hop, streamed, every claim linked to the relation (and its source) it is based on. See §5.
2.7 Discovery [P2]
FR-060 "Surprise me": jump to a less-explored region at graph distance 2–4, seeded (seed in URL → reproducible).
2.8 Shareable state [P1]
FR-070 Entire exploration state (centre, expanded nodes, lens, filters, year, path) is encoded in the URL. Same URL → same view.
2.9 Natural-language questions [P3]
FR-080 Users ask questions such as "British post-punk bands whose drummer later played jazz". The AI translates to a structured query object (JSON, schema-validated), which is executed by deterministic code. Show the interpreted query to the user and allow editing before/after execution.
2.10 Personal layer — "second brain for music" [P3]
FR-090 Accounts (Entra External ID or another OIDC provider behind an abstraction — see ADR).
FR-091 Trails are saved automatically per session; user can name and keep them as Maps.
FR-092 Notes on artists, releases and relations (Markdown).
FR-093 Personal links: the user can connect any two nodes with their own label ("reminds me of", "listen together"). Personal links are rendered in a clearly distinct style (user accent colour, hand-drawn/dotted), are never merged into the source graph, and are visible only to their owner unless the map is shared.
FR-094 Tags and favourites.
FR-095 Playlist builder from a trail or map; export to streaming services via their official APIs (user-authorised).
FR-096 Obsidian export: export a map as a vault folder:
one Markdown file per node, deterministic filename ({slug}--{short-mbid}.md)
YAML frontmatter: mbid, type, years, genres, sources, exported_at, music_fabric_url
body: user notes, then sourced facts section with attribution
relations as [[wikilinks]] grouped by relation type; personal links in a separate section
an index note for the map; export is a ZIP; identical input → byte-identical output (except exported_at, which is configurable/omittable for reproducibility).
FR-097 (Stretch) Re-import of an exported vault to sync edited notes back, with conflict report.
2.11 Accessibility & devices [P1, continuous]
FR-100 Every graph view has an equivalent list/tree view, fully keyboard-navigable; WCAG 2.1 AA.
FR-101 Mobile: focus mode — one hop at a time, swipe between neighbours.
FR-102 Respect prefers-reduced-motion.
3. Non-functional requirements
NFR-01 Performance: neighbourhood API p95 < 200 ms (warm cache), < 800 ms cold; graph renders ≥ 50 fps with 2,000 nodes on a mid-range laptop; artist page LCP < 2.5 s.
NFR-02 Determinism: identical inputs (data version + request) produce identical API responses, layouts seeded, AI narration cached by deterministic key.
NFR-03 Reproducibility: pinned dependencies, lockfiles, containerised builds, versioned data imports.
NFR-04 Observability: structured logging, OpenTelemetry traces and metrics end-to-end (frontend → API → graph store → AI provider), correlation IDs, health/readiness/liveness endpoints, SLOs defined for search, neighbourhood and narration.
NFR-05 Security: least privilege, secrets in a secret store (never in code or config files), OWASP ASVS L2 as baseline, rate limiting on public endpoints, input validation at every boundary, CSP headers, dependency and container scanning, SAST in CI.
NFR-06 Privacy (GDPR/AVG): personal layer data is personal data; data minimisation, export and delete-my-account functions, documented retention, processing register entry. No tracking beyond privacy-friendly analytics.
NFR-07 Licensing compliance: every stored fact carries its source and licence; attribution rendered where required (see §4).
NFR-08 Cost: AI usage capped per user/day and globally; cached narration reused across users.
4. Data sources & rules
Source	Use	Ingest method	Licence / constraints
MusicBrainz	Core graph: artists, groups, membership with dates, relations, releases, credits	Full database dump + replication packets; do not crawl the web API	Core data CC0; API limited to ~1 req/s with a meaningful User-Agent — use only for gap-filling
Wikidata	Influences, genres, identifiers, Wikipedia links	SPARQL / dumps, cached	CC0
ListenBrainz	similar_to signals	Published datasets/API	Check current terms
Discogs	Deep credits	Monthly data dumps	Verify licence of the dump and API terms before use
Wikipedia	Bio text, grounding material for AI	API, cached with revision ID	CC BY-SA — attribution and share-alike obligations
Cover Art Archive	Cover images	Via MusicBrainz release IDs	Per-image rights; display only where permitted
Last.fm	Tags, similarity (optional)	API	Terms largely non-commercial — ADR required before use
Spotify	Embeds and user-authorised playlist export only	—	Related-artists/recommendations not available to new apps; not a data source

Rules:

R-01 No scraping of sites whose terms forbid it.
R-02 Every Relation stores: type, source, source_record_id, licence, confidence (0–1, documented rules per source), valid_from, valid_to, import_run_id.
R-03 Ingest pipelines are idempotent and declarative (desired state per source version); re-running an import with the same input yields the same store state.
R-04 Entity resolution across sources is deterministic first (shared identifiers: MBID, Wikidata QID, Discogs ID). AI-suggested matches are stored as proposals requiring deterministic validation rules or human review; never auto-merged.
R-05 Licence-incompatible data is never mixed into outputs that would violate the licence (e.g. share-alike text only where obligations are met).
5. AI rules

Deterministic components: authorization, validation, graph queries, path finding, ranking metric, entity merges, licence enforcement, quotas, caching. Probabilistic components: narration, NL→query translation, match proposals, bio summarisation.

AI-01 Provider-agnostic: an INarrationService / IQueryInterpreter port with pluggable model adapters; model and prompt versions are configuration, recorded with every output.
AI-02 Grounding: narration input is a structured bundle of relations + sourced text snippets. Output is structured JSON (segments[] each with text and evidence_relation_ids[]), schema-validated. Segments without valid evidence are dropped, not displayed.
AI-03 No invented edges: the AI can never create, modify or delete source-graph data.
AI-04 NL queries: AI produces a query object against a published JSON schema with a whitelist of fields/operators; execution only after validation; max result size and timeouts enforced.
AI-05 Caching: cache key = hash(path or relation IDs + data version + model ID + prompt version). Same key → same text.
AI-06 Evals: a versioned eval set (evals/) with fixed scenarios: grounding (no unsupported claims), NL→query accuracy, refusal of out-of-scope requests. Evals run in CI on prompt or model changes; results are reported, but AI judgment is never a quality gate — gates are deterministic checks (schema validity, evidence coverage ratio, query validity).
AI-07 Streaming: narration streamed to the client via SSE; partial segments still validated per segment before display.
AI-08 Traceability: every AI output logged with input hash, model, prompt version, tokens, latency, validation result (no personal data in prompts unless required and documented).
6. Architecture
6.1 Backend — FabricSuite kit
Build on the FabricSuite kit and conventions (inspect first, see §0).
Modular monolith by default; modules: Catalog (graph read model), Ingest, Search, Paths, Narration, Personal (accounts, maps, notes, personal links), Export. Split only with an ADR showing a real need (independent scaling, deployment or ownership).
Hexagonal/ports-and-adapters: domain logic has no dependency on storage, AI provider, or transport.
Graph store behind a port (IGraphReadModel). Start with PostgreSQL (MusicBrainz ships as Postgres; recursive CTEs, optionally Apache AGE). Write an ADR with a benchmark plan; move to a dedicated graph DB only if NFR-01 cannot be met.
Search behind a port (start with Postgres full-text + trigram; ADR for a dedicated engine if needed).
Personal data in a separate schema/store with owner-scoped access enforced in the domain layer and the database (row-level security).
API: contract-first OpenAPI 3.1, versioned (/api/v1), problem-details error responses, ETags, cache headers. Key endpoints:
GET /api/v1/search?q=
GET /api/v1/artists/{mbid}
GET /api/v1/artists/{mbid}/neighborhood?depth=1&types=member_of,side_project&at=1994&limit=40
GET /api/v1/groups/{mbid}/lineup
GET /api/v1/paths?from={mbid}&to={mbid}&types=...
GET /api/v1/narration/path/{pathId} (SSE)
POST /api/v1/query (NL → interpreted query → results)
/api/v1/me/... maps, notes, links, export
Infrastructure as Code following FabricSuite conventions (Bicep on Azure unless the rules say otherwise); environments dev/test/prod; idempotent deployments.
6.2 Frontend
Next.js (App Router) + TypeScript (strict). Server components for indexable artist pages; the graph is a client component. No business logic in the frontend or Next.js server layer — it only renders and calls the API.
Sigma.js v3 + graphology for the 2D WebGL graph; ForceAtlas2 layout in a Web Worker, seeded for determinism.
Optional 3D showcase mode with 3d-force-graph (three.js), lazy-loaded.
TanStack Query (server state, caching), Zustand (graph/UI state), URL as the single source of truth for shareable state (FR-070).
Motion for bloom and transitions (respecting reduced motion).
Tailwind CSS + shadcn/ui, themed with FabricSuite design-system tokens (design tokens in one package, consumed by Tailwind config). If the token package does not exist yet, create it as a separate, reusable package and raise an ADR.
Generated TypeScript API client from the OpenAPI spec; no hand-written DTOs.
Visual direction: dark, "night sky" canvas, luminous nodes, restrained typography; the graph is the hero. Produce a design spec (docs/design/) with screens for: landing/search, explore, side panel, path view, time slider, list view, mobile focus mode, map/notes view — before implementing UI. ⛔ GATE on the design spec.
6.3 Repository layout (adapt to FabricSuite conventions)
/docs            PRODUCT_BRIEF.md, adr/, design/, BACKLOG.md, runbooks/
/contracts       openapi.yaml, query-schema.json, narration-schema.json
/backend         FabricSuite-based solution (modules as above)
/ingest          source adapters + pipelines
/frontend        Next.js app
/packages        design-tokens, generated api-client
/evals           AI eval scenarios + runner
/infra           IaC
/.github or /azure-pipelines   CI/CD
7. Testing & quality

Tests are derived from the requirement IDs above. Coverage measures completeness; it is never the goal. Classify coverage gaps (missing test / missing requirement / dead code / deactivated code) and fix the cause.

Criticality tiers (state the tier in each module's README):

Tier	Components	Rigor
Critical	Authorization & owner scoping of personal data, NL-query validation & execution limits, entity-merge rules, licence/attribution enforcement, AI output validation (evidence check), quotas	MC/DC-style test design (each condition shown to independently affect the outcome), mutation testing as CI gate
Standard	Graph queries, path finding, ingest pipelines, ranking metric, export, API	Branch/decision coverage; contract tests against OpenAPI; integration tests with real Postgres (Testcontainers)
Low	UI glue, mapping, generated code	Rely on higher-level tests; Playwright E2E for key journeys

Additional:

Determinism tests: same request + data version → identical response; same export input → identical ZIP; seeded layout reproducible.
Idempotency tests for every ingest pipeline (run twice → same state).
Accessibility tests (axe in Playwright) for every page and the list view.
Performance tests for NFR-01 (k6 or equivalent) and a frontend render benchmark.
Decisions with > 3 conditions must be refactored into named predicates.
Time, randomness and IDs are injected; no hidden now()/random().
CI quality gates are explicit and deterministic: build, lint, type-check, unit/integration/contract tests, coverage per tier, mutation score for Critical modules, SAST, dependency scan, container scan, a11y checks.
8. Phases & gates
Phase 0 — Foundations (no production code)

Deliver:

Summary of the FabricSuite rules and kit as they apply here, plus any conflicts with this brief.
ADRs: architecture style, graph store, search, auth provider, frontend stack, design tokens, AI provider abstraction, data licensing per source.
contracts/openapi.yaml (P1 endpoints complete, P2/P3 sketched), query-schema.json, narration-schema.json.
Domain model: Artist (Person | Group), Release, Recording, Label, Relation, Source, ImportRun, and personal: User, Map, Trail, Note, PersonalLink, Tag.
Repo skeleton, CI pipeline with gates, IaC skeleton, observability baseline.
Design spec (§6.2).
Risk register and open questions list. ⛔ GATE
Phase 1 — MVP: explore the graph

MusicBrainz + Wikidata ingest; search; neighbourhood API; artist pages (SSR); graph with bloom, typed edges, node cap/clustering; side panel with bio, discography, embeds, attribution; breadcrumbs; URL state; list view; mobile focus mode. Demo: search "King's X", see members and side projects, click through 5 hops, share the URL, open it in another browser → identical view. ⛔ GATE

Phase 2 — Time, lenses, paths, narration

ListenBrainz/Discogs ingest (after licence ADRs); lenses & filters; time slider & line-up timeline; path finding; grounded AI narration with SSE and caching; "Surprise me"; evals in CI. Demo: Bo Diddley → Queens of the Stone Age path with narrated, evidence-linked hops; scrub a band through three decades. ⛔ GATE

Phase 3 — Personal layer & intelligence

Accounts; saved maps and trails; notes; personal links; tags; playlist export; NL questions; Obsidian export (FR-096); GDPR functions (export/delete). Demo: build a map, add notes and personal links, export to an Obsidian vault and open it in Obsidian with working wikilinks and graph view. ⛔ GATE

Each phase ends with a verification report: requirements covered (by ID), tests and results, quality-gate status, SLO measurements, known limitations, backlog updates.

9. Out of scope (unless approved via ADR)
Hosting or streaming audio.
Scraping sources against their terms.
Social features (comments, followers) beyond sharing a map URL.
Native mobile apps (responsive web only).
Using Spotify/Last.fm data for anything their terms do not permit.
10. Open questions — ask these in Phase 0
Commercial or non-commercial launch? (Determines usable sources, especially Last.fm/Discogs API.)
Hosting target and region (Azure assumed — confirm).
Auth provider for end users (Entra External ID assumed — confirm).
Product name and domain.
Which streaming services for embeds and playlist export, in which order?
Languages for the UI (NL + EN assumed) and for AI narration.
Budget ceiling for AI usage per month.