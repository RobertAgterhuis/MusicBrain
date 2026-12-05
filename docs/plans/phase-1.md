# Phase 1 — MVP: explore the graph (plan)

**Demo at the gate (brief §8):** search "King's X", see members and side projects, click through 5 hops, share the URL, open it in another
browser → identical view.

## Requirements in scope

FR-001, FR-002, FR-003, FR-010–FR-015, FR-040–FR-042, FR-070, FR-100, FR-101, FR-102; NFR-01 (neighbourhood/search latency, 50 fps),
NFR-02 (determinism), NFR-03, NFR-04, NFR-05, NFR-07; R-01–R-04 for MusicBrainz and Wikidata/Wikipedia.

Out of this phase (Phase 2+): lenses Sound/Credits beyond the visual toggle, filters, time slider, paths, narration, ListenBrainz/Discogs.

## Slices (each ends green: build, tests, browser check where UI changed, CLAUDE.md note)

| # | Slice | Delivers | Key tests |
|---|---|---|---|
| 1.1 | **Renderer spike** (OQ-16) | Sigma v3 + custom shaders vs three.js/react-three-fiber, same 2,000-node fixture, all v3 effects; ADR 0016 | frame time p95 on a mid-range laptop profile, seeded layout identical twice |
| 1.2 | **MusicBrainz ingest** | `mb_raw` load of the dump (only the tables we use), `catalog` read model: artists, groups, membership with dates, artist–artist relations, release groups, URL links; `ImportRun` state machine; derived side/solo projects (versioned rule) | idempotency (run twice → same state hash), fixture-based mapping tests, RelationId stability, MC/DC on the derivation rule |
| 1.3 | **Wikidata + Wikipedia** | QIDs from MB URL relations, Wikipedia intro text with revision id and CC BY-SA attribution, `influenced_by` from Wikidata (CC0) | licence policy (Critical, mutation-tested), attribution present for every text |
| 1.4 | **Prominence + search** | prominence v1 (below), `IArtistSearch` on pg_trgm + unaccent + full text, deterministic ranking ending in MBID | ranking golden set (duplicate names: Nirvana ×2), determinism, k6 p95 |
| 1.5 | **Neighbourhood + artist API** | `IGraphReadModel` on Postgres, node cap 40 + clusters, ETag = data version + request, the 501s of P1 replaced | contract tests against `openapi.json` (Schemathesis), identical response twice, p95 < 200 ms warm |
| 1.6 | **Frontend: artist page + sky** | `/[locale]/artist/[mbid]` SSR (indexable: name, bio, key relations, attribution) hydrating into the chosen renderer; bloom, typed edges, clusters, edge hover card, breadcrumbs, *you came from here* | Playwright + axe, LCP < 2.5 s, URL → identical view (seeded layout) |
| 1.7 | **Side panel, embeds, list view, mobile** | bio, facts, discography with licensed covers, YouTube → Spotify → Deezer embeds, attribution per category; list view (L); focus mode 390×844; reduced motion | axe on every page and the list view, keyboard journey test, embed fallback order |
| 1.8 | **Verification** | demo journey as a Playwright test on the full local dump, SLO measurements, report | — |

## Decisions taken by Claude in this plan (recorded; changeable)

- **Prominence v1** (FR-012, OQ-02): `score = percentile_rank(ln(1 + release_groups) + 0.5·ln(1 + distinct_relations))` over all artists,
  computed at ingest, stored with `metric_version = "prominence-v1"`. Deterministic, documented, no external popularity data (licence-safe).
  Revisit with ListenBrainz listen counts in Phase 2.
- **Ingest scope**: only the MusicBrainz tables the read model needs are loaded into `mb_raw` (artist, artist_alias, artist_type, area,
  l_artist_artist, link, link_type, link_attribute*, release_group*, artist_credit*, url, l_artist_url, genre/tag tables from `mbdump-derived`).
  The dump itself stays outside the repo in `G:/PERSONAL/DATA/musicbrainz/<dump-date>/`, checksum-verified (D-11).
- **CI uses fixtures**: a versioned extract (King's X neighbourhood, both Nirvanas, Dream Theater, a few edge cases) under
  `backend/tests/fixtures/musicbrainz/`, generated from the dump by a script, so CI never needs the 8 GB dump.

- **Genre fallback v1** (FR-012, found in slice 1.2): most MusicBrainz artists carry genres on their release groups, not on themselves
  (King's X: none). An artist without own genre tags gets its release groups' genre tags, summed; own tags always win.
- **Wikimedia as a snapshot source** (slice 1.3, ADR 0014 pattern): `wikimedia-fetch` (network: SPARQL for P737 between artists with an
  MBID, `wbgetentities` sitelinks and the Wikipedia REST summary for the top N artists by prominence, en + nl) writes a versioned snapshot
  outside the repo; `wikimedia` imports it deterministically. QIDs resolve only through MusicBrainz's own Wikidata link, and only when exactly
  one artist carries the QID (R-04). The User-Agent with a contact URL is configuration (`Wikimedia__UserAgent`), never defaulted.
- **Discography order v1** (FR-040, slice 1.7): album, EP, single, broadcast, other; then first release year (unknown last), month and day
  (unknown first within a year), title, MBID. Computed at ingest as `artist_release_group.position`, so the API reads a page by index and
  the total in one probe (Various Artists: ~300 k release groups; sorting at request time cost ~400 ms). Changing the order is a
  pipeline-version bump plus a re-import. The artist endpoint returns the first 100; covers and paging are on the BACKLOG.
- **Data version = all source versions** (`mb-…+wm-….…`), so a new snapshot of any source changes ETags (NFR-02).

## Assumptions (to verify in the slice that needs them)

- The MusicBrainz dump of 2026-12-02 has the schema version our mapping targets (checked from `SCHEMA_SEQUENCE` in 1.2).
- Wikipedia's REST API allows the request rate we need for gap-filling with a descriptive User-Agent (checked in 1.3; otherwise dumps).
- A mid-range laptop profile for the 50 fps target = Playwright/Edge with 4× CPU throttling on this machine (to be confirmed with the user at the gate if contested).

## Known limitations going in

- Genres/tags from `mbdump-derived` are CC BY-NC-SA (OQ-10): fine under D-01, flagged for any commercial re-review.
- Beat reactivity uses a default pulse until a BPM source is decided (OQ-15).
