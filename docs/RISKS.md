# Risk register and open questions

Phase 0 deliverable (brief §8). Reviewed at every gate. Likelihood (L) and impact (I): 1 (low) – 3 (high); score = L × I.

## Risks

| ID | Risk | L | I | Score | Mitigation | Owner | Status |
|---|---|---|---|---|---|---|---|
| RK-01 | **NFR-01 not met on PostgreSQL** (p95 < 200 ms warm / < 800 ms cold) because of supernodes (session musicians, compilations with thousands of credits) | 2 | 3 | 6 | Compact adjacency read model (ADR 0002), node cap + clustering at the query (FR-013), degree-aware query plans, benchmark plan with k6 on the full dump before the Phase 1 gate; revisit trigger to a graph DB written in ADR 0002 | Claude | Open |
| RK-02 | **Local full dump** (D-11) too heavy for the development machine: disk (~60–100 GB incl. indexes and staging), import time (hours), Docker Desktop memory | 2 | 2 | 4 | Streamed import (kit rule 18), import resumable per stage, documented hardware minimum in the runbook; CI never needs the full dump (fixtures) | User / Claude | Open |
| RK-03 | **Licence breach** in an output (CC BY-SA bio text mixed without attribution/share-alike; Cover Art shown without permission; Last.fm data in a forbidden use) | 2 | 3 | 6 | Licence on every stored fact (R-02), deterministic licence enforcement at Critical tier with mutation testing (R-05), attribution component tested per fact category (FR-042), ADR 0008 per source | Claude | Open |
| RK-04 | **AI hallucination** reaching the user (a claim not supported by the graph) | 2 | 3 | 6 | Structured output + evidence ids validated against the bundle; segments without evidence dropped (AI-02); evidence coverage metric; grounding evals (AI-06) | Claude | Open |
| RK-05 | **Personal data leak** across users (notes, personal links, maps) | 1 | 3 | 3 | Owner scoping in domain + PostgreSQL RLS (two independent layers), Critical-tier MC/DC tests, mutation gate; shared maps via unguessable token only | Claude | Open |
| RK-06 | **Personal data sent to the AI provider** without valid consent (D-13) | 1 | 3 | 3 | Consent off by default (FR-111); allow-list in the grounding builder; Critical-tier test that no personal field reaches a prompt without consent; provider no-training/retention settings (ADR 0011) | Claude | Open |
| RK-07 | **AI cost overrun** (NFR-08) | 2 | 2 | 4 | Global monthly cap + per-user quotas in the admin UI (FR-110), deterministic usage ledger, cache shared across users (AI-05); at the cap only cached narration is served | Claude | Open |
| RK-08 | **Name / trademark conflict** for *Sonstellation* | 1 | 2 | 2 | EUIPO/BOIP search and domain registration before public launch (open topic 2) | User | Open |
| RK-09 | **MusicBrainz terms for replication** (live data feed) change, or a later commercial launch (D-01) needs a MetaBrainz agreement | 2 | 2 | 4 | ADR 0008 records the terms with date; ingest works from full dumps without the feed; re-review at any change of D-01 | User | Open |
| RK-10 | **Graph rendering performance** (≥ 50 fps at 2,000 nodes on a mid-range laptop) not reached with the v3 effects (depth, bloom, particles, beat) | 3 | 2 | 6 | Phase 1 renderer spike (ADR 0005 amendment), effect tiers full → reduced → flat → static decided by measured frame time, frontend render benchmark in CI | Claude | Open |
| RK-11 | **Derived relations** (side project, solo project) look like facts but are inferences | 2 | 2 | 4 | Source `derived` with evidence list and versioned rules (domain model); shown with "derived from" in the edge tooltip (FR-014); confidence = min of evidence | Claude | Open |
| RK-12 | **Streaming embeds** change or are blocked (CSP, consent banners, regional restrictions, Spotify needs login for full tracks) | 2 | 1 | 2 | Provider adapters per embed (D-05), fallback order YouTube → Spotify → Deezer, CSP `frame-src` allow-list, no dependency of core features on playback | Claude | Open |
| RK-13 | **Self-hosting Keycloak** (D-03): patching, backups, security of the identity store | 2 | 2 | 4 | Only needed from Phase 3; realm as code; pinned image with container scanning; revisit managed alternatives at the hosting decision (D-02) | User / Claude | Open |
| RK-14 | **Code-first OpenAPI drifts** from what the frontend expects (D-16) | 1 | 2 | 2 | Spec generated at build and committed; CI fails on any diff; TS client generated from the committed spec; contract tests | Claude | Open |
| RK-15 | **Scope** (three phases, many FRs) outgrows a hobby budget of time | 2 | 2 | 4 | Phase gates; backlog discipline; Phase 1 demo as the first usable product | User | Open |
| RK-16 | **Kit drift**: the FabricSuite kit snapshot (`e0405e6`) differs from the kit's current `main` | 1 | 1 | 1 | Kit is a reference only (D-10); the summary names the hash; re-read at each gate if the user wants | Claude | Open |
| RK-17 | **Membership dates are often missing in MusicBrainz** (found 2026-12-04: King’s X’s three members share one bare "member of band" link without dates or instruments; in the fixture only 275 of 548 artist–artist relations have a begin year; on the full dump of 2026-12-02 only **158,735 of 667,250 member_of relations (23.8 %)** have a begin year). The time slider (FR-030) and line-up swimlanes (FR-031) would show such members as "always" | 3 | 2 | 6 | Show undated relations with an explicit "dates unknown" style instead of inventing them; fill from Wikidata (P463 member of, with qualifiers P580/P582) in slice 1.3 where available, with its own source/licence; dated share measured (23.8 %), so the Wikidata fill is needed before FR-030 is useful |
| RK-18 | **Spotify terms on integration with other services** (Developer Policy §III.5, Widget Terms §IV.2(f), checked 2026-12-05): a Spotify embed next to YouTube and Deezer players could be read as "integrated with streams from another service" | 1 | 2 | 2 | One click-to-load player at a time, unaltered, attributed with a link back; never a cross-provider queue or combined player; drop the Spotify embed if Spotify objects (YouTube and Deezer remain) | Claude | Accepted (D-22) |

## Open questions

Questions that need an answer later; the phase in which they block is given. Answered questions move to `CLAUDE.md` (decisions) or an ADR.

| ID | Question | Blocks | Proposed default |
|---|---|---|---|
| OQ-01 | **Decided 2026-12-05** (D-20): local through Phase 2. Hosting target and region (D-02) | Phase 1 gate (deployment) | Azure Container Apps + PostgreSQL Flexible Server, West Europe |
| OQ-02 | Exact prominence formula (FR-012) | Phase 1 | Log-scaled releases + distinct relations + external links, normalised per data version; ADR in Phase 1 |
| OQ-03 | Genre → genre family mapping (FR-012): which list, who curates it | Phase 1 | Versioned mapping file in the repo, curated by the user, seeded from MusicBrainz genre list |
| OQ-04 | Rules for derived `side_project` / `solo_project` relations | Phase 1 | Versioned rules in ADR 0014, reviewed against the King's X demo |
| OQ-05 | Retention of automatically saved trails (NFR-06) | Phase 3 | 90 days unless kept as a map |
| OQ-06 | Which analytics, if any ("privacy-friendly", NFR-06) | Phase 1 | None in Phase 1; Plausible/Umami (self-hosted) later via ADR |
| OQ-07 | Who may be administrator (FR-110) | Phase 2 | A Keycloak realm role `admin`, assigned by hand to the owner |
| OQ-09 | **Decided 2026-12-05** (D-21). Latency targets for path finding and typeahead (NFR-01 covers only neighbourhood and artist page) | Phase 1 (typeahead), Phase 2 (paths) | Typeahead p95 < 100 ms; path p95 < 1.5 s (ADR 0002 assumption) |
| OQ-10 | **Decided 2026-12-05** (D-22): accepted under D-01. MusicBrainz genre/tag data and replication packets are CC BY-NC-SA 3.0, not CC0 — accept share-alike obligations for genre colours (FR-012)? | Phase 1 | Accept under D-01 (non-commercial); attribution shown; re-review on any commercial move (ADR 0008) |
| OQ-11 | **Decided 2026-12-05** (D-22): keep, one player at a time. (checked 2026-12-05, see RK-18 and the Phase 1 gate report) Spotify Developer Policy may forbid showing Spotify content next to other services' players — conflicts with D-05 (YouTube, Spotify, Deezer side by side)? | Phase 1 (embeds) | Verify the policy; if so, show one provider at a time (user picks), never side by side |
| OQ-12 | **Phase 2 decision 2026-12-05** (D-26): the user asks MetaBrainz; no ingest without a confirmed licence. (YouTube and Deezer embed terms checked 2026-12-05: allowed, obligations in the Phase 1 gate report) Licence of ListenBrainz similar-artists data not found (ADR 0008); YouTube/Deezer embed terms not yet checked | Phase 2 (ListenBrainz), Phase 1 (embeds) | ListenBrainz kept out of ingest until its licence is clear |
| OQ-13 | **Decided 2026-12-05** (D-21). SLO targets beyond the brief (ADR 0015): search p95 < 150 ms, narration first segment p95 < 3 s, availability 99.5 % | Phase 1 gate | Accept as proposed |
| OQ-14 | SonarQube and Sigrid projects + tokens for the CI gates (ADR 0013) | Phase 1 | Jobs present but skipped until tokens exist |
| OQ-15 | **Decided 2026-12-05** (D-23): default pulse. Source of tempo (BPM) for the beat-reactive star (D-17): AcousticBrainz dumps (CC0, frozen 2022), ListenBrainz, or none (then a gentle default pulse) | Phase 1 (embeds) | AcousticBrainz dump for recordings that have it; default pulse otherwise; ADR 0008 addendum |
| OQ-16 | Renderer for v3: Sigma v3 with custom shaders vs three.js (react-three-fiber) — the latter deviates from the brief's Sigma.js | Phase 1 spike | **Closed 2026-12-04**: three.js chosen by the user (D-18, ADR 0016) |
| OQ-08 | Shared maps: public link only, or also named users? (brief §9 excludes social features) | Phase 3 | Unguessable link only, revocable |
