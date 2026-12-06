# Phase 1 gate report — Core exploration

Date: 2026-12-05. Branch `phase-1-explore` (not pushed: no remote yet). Plan: `docs/plans/phase-1.md`.
Data: full MusicBrainz dump of 2026-12-02 + Wikimedia snapshot, data version `mb-0845f3eaf0fcad08+wm-9b02f341e73c0143.c8d94d1d`.

✅ **Gate approved** by the user on 2026-12-05 (*"fase 1 akkoord"*), with the recommendations of §6 (CLAUDE.md D-19..D-23).

## 1. Requirements — what Phase 1 delivers

| Slice | Delivered | Requirements | Verified by |
|---|---|---|---|
| 1.1 Renderer spike | three.js chosen (D-18, ADR 0016) | OQ-16 | spike results, ADR 0016 |
| 1.2 MusicBrainz ingest | full dump → `catalog` read model, `ImportRun` state machine, derived side projects (versioned rule) | R-03, FR-011, FR-014 | idempotency (run twice → same hash, also on the full dump), fixture mapping tests |
| 1.3 Wikidata + Wikipedia | QIDs via MusicBrainz, `influenced_by` (CC0), bios en + nl with revision and CC BY-SA attribution, licence policy | R-02, FR-042, NFR-07 | LicensePolicy mutation score 100 %, attribution on every text |
| 1.4 Prominence + search | prominence-v1, search-ranking-v2 (pg_trgm + unaccent, notable partial indexes) | FR-001, FR-012 | ranking golden set (Nirvana ×2), determinism, k6 |
| 1.5 Neighbourhood + artist API | node cap 40 + clusters, ETag/304, problem+json, URL safety gate | FR-002, FR-010, FR-013, NFR-02, NFR-05 | API tests on Testcontainers, Schemathesis 256/256 |
| 1.6 Artist page + sky | SSR artist page, three.js sky behind the `SkyRenderer` port, seeded layout, breadcrumbs, lens, URL state | FR-003, FR-015, FR-070, NFR-02 | Playwright + axe, layout hash identical across contexts and browsers |
| 1.7 Side panel, embeds, list, mobile | bio, facts, genres, **discography**, click-to-load embeds (YouTube → Spotify → Deezer), attribution per category, list view, focus mode 390×844, reduced motion | FR-040, FR-041, FR-042, FR-100, FR-101, FR-102 | axe on landing, artist (en/nl, discography opened), 404 and focus mode; keyboard tests for typeahead, list, sky and focus mode; embed order unit test |
| 1.8 Verification | gate demo journey (search → 5 hops → share URL → identical view in a fresh context and another browser), SLO measurements, this report | — | `frontend/e2e/gate-demo.spec.ts` |

Catalog on the full dump: 3,058,617 artists; 687,892 MusicBrainz relations; 425,873 derived; 7,801 Wikidata influences; 3,348 bios;
database 16 GB. A re-import of the same dump changes nothing (R-03).

### Tests (2026-12-05, all green)

| Suite | Result |
|---|---|
| .NET (domain, application, architecture, integration on Testcontainers) | 123 + 11 + 8 + 69 = 211 passed |
| Vitest (frontend units) | 48 passed |
| Playwright + axe on the full dump (Edge) | 13 passed; 4 opt-in (render bench, screenshots) |
| Schemathesis contract tests | 256/256 (2026-12-04) |
| Mutation (Stryker, LicensePolicy) | 100 % (2026-12-04) |

## 2. SLO measurements (NFR-01)

| Measure | Target | Result | Source |
|---|---|---|---|
| Search p95 (warm, 4 VUs) | < 200 ms (OQ-09 proposes < 100 ms for typeahead) | **52 ms** | k6 `perf/k6/explore.js`, 2026-12-05 |
| Neighbourhood p95 (warm) | < 200 ms | **10 ms** | idem |
| Artist detail p95 (warm, incl. Various Artists with ~300 k release groups) | < 200 ms | **7.5 ms** | idem; 88,853 requests, 0 errors |
| Cold (first request after an API start) | < 800 ms | **2–4 s** max in the first seconds ❌ | idem (JIT + first DB touches) |
| LCP artist page, slow 4G + 4× CPU | < 2.5 s | **852 ms** median | `perf/web/lcp-2026-12-04.json` |
| Sky at 2,000 nodes, iGPU DPR 1, 4× CPU | p95 frame ≤ 20 ms (50 fps) | **8.1–8.6 ms** | `perf/render/results-2026-12-04.json` |
| Sky at 2,000 nodes, iGPU DPR 2 | idem | 20.7–60 ms ❌ | idem, ADR 0016 |

## 3. Assumptions

- Mid-range laptop = Intel iGPU at DPR 1 with 4× CPU throttling on this machine (plan, slice 1.1). Not checked on real laptop hardware.
- "Cold" in NFR-01 means first touch of an artist on a running service, not process start; the 2–4 s maxima are process start.
  If you mean process start too, a warm-up step (ready only after a few representative queries) is the fix.
- Measurements are local (Docker Desktop, one machine); hosted numbers follow after D-02.

## 4. Decisions taken by Claude in Phase 1 (recorded, changeable)

Prominence v1, genre fallback v1, search-ranking-v2, discography-order-v1 (precomputed at ingest), Wikimedia as a snapshot source,
data version = all source versions, adaptive pixel ratio in the sky, TanStack Query/Zustand deferred, discography text-only (covers need a
per-image rights check). Details: `docs/plans/phase-1.md` and the ADR amendments (0003, 0005, 0016).
User decisions in Phase 1: three.js (D-18), solo-project-v1 removed, Wikimedia User-Agent contact URL.

## 5. Known limitations

1. **High-DPI screen + integrated GPU at 2,000 nodes** misses 50 fps (ADR 0016). Real neighbourhoods are capped at 40 nodes per expansion.
   BACKLOG: labels as WebGL sprites, tier step-down at pixel ratio 1.
2. **Cold start** 2–4 s for the first requests after a process start (see §3).
3. **Membership dates** missing for most MusicBrainz memberships (RK-17: 23.8 % of `member_of` dated); time scrubbing in Phase 2 will be
   sparse for line-ups.
4. Genre coverage 18.9 % of all artists (97.1 % of the top 10 k).
5. Discography: first 100 release groups only, no covers (BACKLOG).
6. **Not verified**: SonarQube/Sigrid (no tokens, OQ-14), real-laptop frame rates. CI on GitHub green since 2026-12-05 (correction 2026-12-06: the e2e job was a placeholder; the journeys ran locally only — Phase 2 gate report §5.1).

## 6. Decisions for the user at this gate

Each with Claude's recommendation. Embed terms were read on 2026-12-05 from the providers' current documents (sources below).

| # | Decision | Options | Recommendation |
|---|---|---|---|
| G-1 | **Approve Phase 1** | approve / reject with findings | Approve; limitations in §5 are recorded with follow-ups |
| G-2 | **Hosting target and region** (D-02, OQ-01) | Azure Container Apps + PostgreSQL Flexible Server (West Europe) / stay local-only for now / other | Stay local through Phase 2 (no users yet, 16 GB database costs money hosted); choose before the first public demo. If you want it now: Container Apps + Flexible Server, West Europe |
| G-3 | **SLO targets** (OQ-09, OQ-13) | accept the proposals / adjust | Accept: typeahead p95 < 100 ms (measured 52 ms), search p95 < 150 ms, paths p95 < 1.5 s (Phase 2), narration first segment p95 < 3 s, availability 99.5 % once hosted |
| G-4 | **Meaning of "cold" in NFR-01** | first touch of an artist on a running service / also process start | First touch on a running service; add a warm-up before readiness only if you choose "also process start" |
| G-5 | **Genre data licence** (OQ-10, CC BY-NC-SA 3.0) | accept under D-01 / drop genre colours | Accept under D-01; attribution is shown; re-review at any commercial step |
| G-6 | **Spotify embed** (OQ-11) | keep it as one of three click-to-load players / drop Spotify | Keep, with the safeguards below; record RK-18. Dropping it costs little (YouTube and Deezer remain) if you prefer zero risk |
| G-7 | **BPM source** (OQ-15) | default pulse / AcousticBrainz dump (CC0, frozen 2022) / ListenBrainz | Default pulse in Phase 2 too; AcousticBrainz only if the beat effect proves worth a 2nd large import |

### Embed terms (OQ-11, OQ-12), checked 2026-12-05

- **YouTube** — allowed. The iframe player falls under the YouTube API Services terms (Required Minimum Functionality: Referer header
  required, viewport ≥ 200×200 px, no overlays, no modification, no background/audio-only play, at most one autoplaying player, YouTube
  clearly the source). `youtube-nocookie.com` is permitted. Sources: developers.google.com/youtube/terms/required-minimum-functionality,
  …/developer-policies (rev. 2025-01-23).
- **Deezer** — allowed for strictly non-commercial use (no revenue, including ads), music only through the Deezer Widget, unaltered,
  no association with third-party brands without consent. Source: developers.deezer.com/termsofuse (updated 2026-10-27).
- **Spotify** — embeds fall under the Developer Terms (v10, 2025-05-15) and the Widget Terms (v2.0, 2014). The Developer Policy §III.5 says
  *"Do not create any product or service which is integrated with streams or content from another service"*; Widget Terms §IV.2(f) say
  similar. Separate players that the visitor chooses one at a time are probably not "integrated"; a combined player or queue would be.
  Spotify's own interpretation was not found. Obligations: show the embed unaltered, attribute Spotify, link back. Sources:
  developer.spotify.com/policy, /terms, /documentation/embeds/terms.
- **The listen panel already complies**: one player at a time and only after a click, no overlay, `referrerpolicy=strict-origin-when-cross-origin`,
  "Open on …" link back per provider, no autoplay, YouTube player 240 px high at panel width. Rule for later phases: never a cross-provider
  queue or combined player (FR-095 playlist export is per provider).
