# Phase 2 — Time, lenses, paths, narration (plan)

**Demo at the gate (brief §8):** Bo Diddley → Queens of the Stone Age path with narrated, evidence-linked hops; scrub a band through three
decades.

## Requirements in scope

- **Exploration:** FR-020 (lenses People / Sound / Credits), FR-021 (filters: genre, country, label, era, relation type), FR-030 (time
  slider), FR-031 (line-up timeline), FR-050–FR-052 (paths, highlighted route, narration per hop), FR-060 (*Surprise me*), FR-070 extended
  with year, filters, path and seed.
- **Admin:** FR-110 (AI provider and model, global cap, per-user quotas, write-only credentials, audit), with the admin role from Keycloak
  (ADR 0004 §4) — the first signed-in surface; user accounts for everyone stay Phase 3.
- **AI:** AI-01, AI-02, AI-03, AI-05, AI-06, AI-07, AI-08 (narration only; AI-04 / FR-080 NL questions are Phase 3).
- **Non-functional:** NFR-02 (narration cached by deterministic key), NFR-04 (narration SLO and traces up to the AI provider), NFR-05 (admin
  surface: ASVS L2, write-only secrets), NFR-08 (caps and quotas); D-21 SLOs: paths p95 < 1.5 s, narration first segment median < 3 s and p95 < 6 s (revised 2026-12-05).
- **Data:** R-01–R-05 for every new source (Discogs; ListenBrainz allowed per D-26 as revised, D-27).

Out of this phase: accounts for end users, saved maps, notes, personal links (Phase 3); NL questions (FR-080, Phase 3); Dutch narration
(BACKLOG, D-06); hosting (D-20).

## Feasibility checked on the full local dump (2026-12-05)

- **Path Bo Diddley → QOTSA exists.** Shortest: **4 hops** over all relation types (12 meeting nodes at 4 hops, 137 at 5). Over facts only
  (`member_of`, `credit`, `collaboration`, no derived `side_project`, no `influenced_by`): **7 hops**. The 4-hop paths all start
  Bo Diddley → *The Louisiana Gator Boys* (the *Blues Brothers 2000* supergroup) and continue over derived `side_project` edges (e.g. → Cream →
  Masters of Reality → QOTSA). Correct by the data, but not the most telling story; see "Known limitations".
- **Time slider is feasible for well-documented bands.** All `member_of` relations are dated for Yes (73, 1968–2023), Black Sabbath (45),
  Fleetwood Mac (37), Deep Purple (21), Genesis (12), Pink Floyd (6); QOTSA 24 of 25 (1995–2013). King's X: 0 of 3 (RK-17). Demo band:
  Deep Purple or Yes.
- **Relation counts today:** `member_of` 667,250, derived `side_project` 425,873, `credit` 11,170, `collaboration` 9,472, `influenced_by`
  7,801. The Sound lens has only `influenced_by` until a similarity source arrives; the Credits lens has 11 k edges until Discogs.

## Slices (each ends green: build, tests, browser check where UI changed, CLAUDE.md note)

Order **risk first** (D-25): paths, then the AI chain (admin → narration → evals) while the unknowns are fresh, then the data-ready UI slices,
sources last.

| # | Slice | Delivers | Key tests |
|---|---|---|---|
| 2.1 | **Path finding** (FR-050, FR-051) | `IPathFinder`: bidirectional BFS in application code (ADR 0002 §4), frontier batches per SQL round trip, max 6 hops, node budget; tie-break per the domain model (fewest hops → lowest Σ(1 − confidence) → lexicographic MBIDs/relation ids); `PathId` = hash(query + data version); `GET /paths` replaces the 501; route highlighted in the sky and as an ordered list; "no path within budget" distinct from "no path" | determinism (same pair twice, both directions), tie-break MC/DC, budget behaviour, 50 fixed pairs incl. Bo Diddley → QOTSA in k6 (p95 < 1.5 s) |
| 2.2 | **Admin sign-in + settings** (FR-110) | Keycloak realm as code (`infra/keycloak/realm-sonstellation.json`, role `sonstellation-admin`, OQ-07), OIDC in the web tier, `AdminOnly` policy; `admin.setting` (provider, model per feature, price table, cap, quotas) and `admin.credential` (Data Protection-encrypted, write-only: the API never returns a value, only "set on … by …"); audit (who, when, old → new; secrets as "changed"); admin screen en/nl | Critical tier: `AdminOnly` MC/DC (token × role), write-only proven (no endpoint/log/trace returns the secret), audit row per change; Playwright + axe on the admin screen |
| 2.3 | **AI adapters + narration** (FR-052, AI-01/02/03/05/07/08) | `Sonstellation.Narration` ports, `GroundingBundle` builder (allow-list), adapters Anthropic (`claude-sonnet-5-5`) and OpenAI-compatible (Ollama); SSE `GET /narration/path/{pathId}` (segment / dropped / done / error), evidence check `SegmentIsGrounded` (Critical), cache in `narration.narration_record`, quota/cap `MayCallModel` (Critical) with an idempotent usage ledger; narration panel next to the route with each segment linked to its relations | Critical: grounding predicate and quota predicate mutation-tested; adapter tests on an HTTP stub (no network in CI); cache hit replays identical events; first segment p95 < 3 s measured locally |
| 2.4 | **Evals** (AI-06) | `evals/` with versioned scenarios: grounding (no unsupported claims, evidence coverage), refusal of out-of-scope; deterministic gates (schema validity, evidence coverage ratio) on recorded model outputs in every CI run; a live run against the real model on demand / when a prompt or model changes (D-28) | the gate fails on a planted ungrounded segment; report artifact per run |
| 2.5 | **Time slider + line-up** (FR-030, FR-031) | `at` already filters the neighbourhood; slider in the sky header (year range from the centre's dated relations), undated relations shown as "date unknown" rather than hidden; `GET /groups/{mbid}/lineup` (replaces the 501) and a swimlane chart in the side panel; year in the URL | lineup deterministic and ordered; undated-membership rule (MC/DC); Playwright: scrub Deep Purple 1968 → 1984 → 2022, axe on the chart; chart has a table alternative (list view) |
| 2.6 | **Lenses + filters** (FR-020, FR-021) | lens = default relation-type set (People: `member_of`, `side_project`, `collaboration`; Sound: `influenced_by` (+ similarity if a source lands); Credits: `credit`), filters genre family / country / era / relation type applied in the query (label filter only once labels are ingested — see limitations); all of it in the URL | filter combinations on the fixture, same URL → same response, empty state ("no relations in this lens"), k6 scenario with filters |
| 2.7 | ***Surprise me*** (FR-060) | seeded jump to a less-explored artist at distance 2–4 ("less explored" = lower prominence percentile among the candidates); seed in the URL | same seed → same target; distance always 2–4; no target when the centre is isolated |
| 2.8 | **New sources** (D-26, D-27; **ListenBrainz deferred by D-31**, Discogs per ADR 0017) | **Discogs** (D-27): licence ADR, then a snapshot pipeline of the CC0 dumps; release credits aggregated into artist-level `credit` edges. **ListenBrainz** (D-26 revised) similar-artists → `similar_to`, confidence capped at 0.8 (ADR 0008), attribution "ListenBrainz". Per source: licence ADR first, then a snapshot pipeline (ADR 0014 pattern), entity resolution through shared ids only (R-04: MB's own Discogs/ListenBrainz links) | idempotency (run twice → same hash), licence on every fact, attribution rendered |
| 2.9 | **Verification** (done 2026-12-06: `e2e/phase-2-demo.spec.ts`, `docs/reports/phase-2-gate.md`) | demo journey as a Playwright test on the full local dump (path + narration with a recorded model response + scrub three decades), SLO measurements, ⛔ gate report | — |

## Decisions by the user (2026-12-05)

- **D-25 Order: risk first** — paths → admin → narration → evals → time/line-up → lenses/filters → *Surprise me* → sources → verification.
- **D-26 ListenBrainz: allowed** (OQ-12 closed; revised by the user on 2026-12-05, no e-mail). The user takes the ListenBrainz "Open source"
  statement as permission under D-01. No formal licence exists in the docs or dumps, so this is re-reviewed before any commercial launch.
- **D-27 Discogs: yes, as the last data slice** (CC0 dumps only; no API, ADR 0008).
- **D-28 AI during development: Anthropic** (key as a bootstrap credential in `.env` until the admin screen holds it); **CI gates run on
  recorded model outputs**; live evals run locally on prompt or model changes (no API key in GitHub).
- **D-30 Side projects are dated** (slice 2.5): `side-project-v2` gives a derived side project the first year in which a shared member had
  been in both groups and no end; unknown when any shared member's start is unknown. Without it every side project stayed "date unknown"
  under the time slider (35 around Deep Purple in 1968).

## Decisions taken by Claude in this plan (recorded; changeable)

- **Admin before accounts:** FR-110 needs a signed-in admin in Phase 2, so Keycloak (D-03) arrives now, but only for the admin role; the
  `SignedIn` user flows stay Phase 3. Until the admin screen exists, a developer can put the provider key in `.env` as a **bootstrap
  credential** that the admin screen supersedes (D-08 hybrid; never committed).
- **Narration language English only** (D-06); the language is still part of the cache key so Dutch can be added without invalidating it.
- **Path cost model = the domain model's tie-break** (hops first). A weighted model (penalising derived edges or supergroups) is a later,
  versioned change; the path response carries `pathRuleVersion`.
- **Slice 2.2 in two parts** (2026-12-05). The backend comes first (2.2a): JWT resource server, `AdminOnly`, settings, write-only credentials
  and audit. Then the web tier (2.2b): `openid-client` sign-in (D-29), the admin screen in en/nl, and Playwright + axe with a real Keycloak
  sign-in.
- **Sign-in e2e runs locally only** (2026-12-05): CI has no Keycloak, so the admin journeys skip there; the backend admin rules stay covered
  in CI by the Testcontainers API tests with signed test tokens. A Keycloak service in CI is possible later if regressions show up.
- **Settings and audit.** Settings are one versioned JSON row (`admin.setting`, optimistic concurrency → 409); audit rows are written per
  changed field. The price table per model moves to slice 2.3, where the cost cap is enforced; it is not entered before anything uses it.
- **Slice 2.3 in two parts** (2026-12-05). The backend comes first (2.3a): grounding, limits, ledger, cache, both adapters and the SSE
  endpoint `GET /narration/path?from&to&types&maxHops` (the same query as `/paths`; ADR 0007 amendment). Then the web tier (2.3b): the
  narration panel next to the route, a BFF proxy for the stream, the price table on the admin screen, and the live first-segment measurement.
  The `.env` bootstrap credential above was not needed: the admin screen (2.2b) existed before the first model call.
- **Narration SLO revised** (user, 2026-12-05, after the live measurement): first segment median < 3 s, p95 < 6 s (was p95 < 3 s). Prompt
  `narration-v2` opens with one short sentence; the remaining tail is the provider's time to first token. Slice 2.4 compares Haiku 5.5
  with Sonnet 5.5 on speed and eval quality.
- **Evals** (2.4, Claude within AI-06/D-28): scenarios store the grounding bundle; only the default narration model gates CI; Haiku 5.5 is
  recorded for comparison and fails (relation UUIDs in its text, long openings), so Sonnet 5.5 stays (D-09). NL→query evals wait for NL
  queries.
- **Narration starts only on request** (2.3b, Claude). The panel calls nothing until the visitor presses "Tell the story": every new
  narration costs money, and most visitors look at the route first. The stream is read with `fetch()`, not `EventSource`, which reconnects
  by itself after the stream ends and would narrate (and pay) again. The BFF refuses cross-site starts (`Sec-Fetch-Site`).
- **Undated relations under the time slider** are kept and marked "date unknown" (hiding them would empty King's X); this is a rule with a
  version (`time-filter-v1`). Refined in 2.5: a relation is hidden only when a known date excludes the year (began after it, ended before
  it); it is "active" when a known start and a known end, an open end, or the start year itself prove the year; everything else is kept and
  marked. The SQL twin hides; the API marks (`dateUnknownEdges`), so the rule is decided in one place.
- **Time slider details** (2.5, Claude): the year range comes from the centre's dated relations of the lens (`years`, the same for every
  year); dragging navigates after 250 ms; switching the lens keeps the year, travelling to another artist drops it (their years differ);
  "date unknown" relations are drawn at 40 % strength in the sky and carry a chip in the list. The line-up order is a versioned rule
  (`lineup-order-v1`: earliest known start, then name, then id); memberships without a start year are listed in the table, never placed on
  a guessed year; an end on an unknown date is a fading stub. "Play through time" (design 05) is on the BACKLOG.

- **Filters** (2.6, Claude): genre family, country and era filter the *neighbours*, never the centre (`neighbour-filter-v1`, a named
  predicate with a parity-tested SQL twin). Genre and country need a known value to match; the era looks at the neighbour's life span and,
  like the time slider, excludes only on a known date. Relation types stay the query's type set (lens default or chosen); the API now echoes
  the applied `types`, so the web tier never copies the lens table. The API returns facets (direct neighbours per genre family and country,
  before the filters) so the panel only offers values that give a result. Switching the lens keeps the year and the neighbour filters but
  resets the types (they belong to a lens); travelling to another artist resets all of them. Filters apply at once (no Apply button), shown
  optimistically while the page follows.

- **Surprise me** (2.7, Claude): rule `surprise-v1`. Breadth-first from the centre over the lens's relation types to distance 4; the
  candidates at distance 2–4, ordered by prominence, are cut in half and the less prominent half is the pool ("less explored" = less
  prominent *among these candidates*, not a global percentile). The pool, in MBID order, is indexed by SHA-256 of rule version, centre,
  seed and data version: same link + same data → same artist; a new data version may land elsewhere. Seeds are 0 … 2^53 − 1 so they survive
  a JavaScript number. Work is bounded by data-only budgets (30,000 nodes, 600,000 adjacency rows, at most 2,000 frontier nodes expanded
  per level, first by MBID), so a hub stops at the same place every time; only the 4 s time limit is non-deterministic and then answers
  `budget_exceeded`, never a guess. The web flow: the button links to `/surprise?from=…&lens=…`, the server draws the seed (crypto) and
  redirects to the seeded URL, which redirects to the artist with the start on the trail and `surprise=<seed>` in the URL; the artist page
  then offers the seeded link as "Same jump (shareable link)". An isolated start shows a page that says so.

- **Discogs credits** (2.8, Claude; ADR 0017): identifiers only (MusicBrainz's Discogs links), rule `discogs-credit-role-v1` (non-musical
  roles dropped; producer / engineer / writer / performer), filter `discogs-credit-filter-v1` (no credits after the credited artist's end,
  none between members and their band, no MusicBrainz placeholder artists), one `credit` relation per artist pair and category with the first–last release
  year as its period, a work counted once over its pressings. Dumps only, no API (D-27).

## Assumptions (to verify in the slice that needs them)

- Bidirectional BFS with SQL frontier batches meets p95 < 1.5 s on the full dump (ADR 0002 assumption; the derived-edge supernodes are the
  risk). Fallback: an in-memory adjacency snapshot per data version (~2.2 M directed edges).
- Keycloak 26.8 in Compose can be the admin's OIDC provider locally without extra infrastructure (realm import at start-up).
- ~~The official `Anthropic` NuGet package supports .NET 11 and streaming structured output~~ — confirmed in slice 2.3a: 13.17.0
  (net9.0 assets) runs on .NET 11 and streams `output_config.format` JSON; checked with adapter tests on an HTTP stub, a live call follows
  in 2.3b.

## Known limitations going in

- **Shortest is not always the best story:** the Bo Diddley → QOTSA shortest path runs through a film supergroup and derived side-project
  edges. The narration must say what the evidence is ("derived from shared membership"), and the path list lets the user exclude relation
  types (FR-050). A better cost model goes to the BACKLOG once the demo shows whether it is needed.
- **Sound lens is thin** (7.8 k influence edges) without a similarity source.
- **Era is the neighbour's life span**, not the relation's period (that is the time slider): a person's span starts at birth, so an era
  filter keeps anyone alive in it. Facets count direct neighbours only (depth 1).
- **Label filter (FR-021) needs label data** that the read model does not have yet (release-group → label is not ingested); proposed for
  the BACKLOG unless Discogs lands.
- **RK-17:** many bands have undated memberships; the time slider is only as good as the data. Measured after `side-project-v2`: 36,375
  of 425,873 derived side projects (8.5 %) have a year; the rest stay "date unknown". Deep Purple in 1968 shows its five founders and
  one earlier band of Ritchie Blackmore's, plus 34 marked side projects.
- **The graph is sparse at six hops** (found in slice 2.1): of 49 pairs drawn from the 10,000 most prominent artists, only 13 have a route
  of at most 6 hops over all relation types (independently confirmed with a SQL search); the rest answer `no_path` quickly. Whether to allow
  more hops, or to add relation types (Discogs credits, D-27), is a question for the gate. Since slice 2.8 the 12.4 M Discogs credits
  make routes shorter (the demo pair is 2 hops, via a writer credit on a cover); the e2e demo story pins the types without credits. After the gate (D-33) writer credits are out of routes by default
  (`path-rule-v2`): Bo Diddley → QOTSA is then 2 hops via Dana G. Smart (producer and performer credits).
- Narration is in English only (D-06).
- **Surprise starts a fresh trail:** the jump keeps only its start on the trail, not the trail that led there (the seeded link must not
  depend on history). Over popular artists the frontier cap is reached at distance 3–4, so the pool is drawn from the first 2,000 nodes by
  MBID at that level: deterministic, but not uniform over the whole distance-4 ring.
