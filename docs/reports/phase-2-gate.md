# Phase 2 gate report — Time, lenses, paths, narration

Date: 2026-12-06. Branch `phase-2` (draft PR #10). Plan: `docs/plans/phase-2.md`.
Data: full MusicBrainz dump of 2026-12-02, Wikimedia top-10 k snapshot and the Discogs releases dump of 2026-12-01, data version
`dc-20261201-7e3325632e7b4ca0.cadee196+mb-5b87831217831ed6+wm-ca1233f43829d0d3.c8d94d1d`. The local database was rebuilt from these dumps on
2026-12-06 after a Docker disk loss (CLAUDE.md note 27); the MusicBrainz data version is the same as before.

✅ **Gate approved** by the user on 2026-12-06: G2-1 approve, G2-2 option (c) writer credits out of routes by default, G2-3 option (b)
e2e stays local, G2-4 deferred to the hosting decision (CLAUDE.md D-32..D-35).

## 1. Requirements — what Phase 2 delivers

| Slice | Delivered | Requirements | Verified by |
|---|---|---|---|
| 2.1 Paths | bidirectional BFS behind the `IPathGraph` port, `path-rule-v1` (hops, then confidence, then ids), bounded work → `budget_exceeded`, path page with pickers, "travel via" chips, route in the sky | FR-050, FR-051, FR-070 | Application + integration tests, `path.spec.ts`, k6 `paths.js` |
| 2.2 Admin | JWT resource server, `AdminOnly`, versioned settings, write-only credentials (Data Protection), audit per field; web sign-in with `openid-client` (D-29), admin screen en/nl | FR-110, NFR-05 | integration tests, `admin.spec.ts` with a real Keycloak sign-in, two security reviews |
| 2.3 Narration | grounded narration (`EvidenceCheck`, allow-listed bundle, prompt `narration-v2`), ledger with global cap and per-user quotas, cache by deterministic key, SSE to a panel that starts only on request | FR-052, AI-01, AI-02, AI-05, AI-07, AI-08, NFR-02, NFR-08 | unit + Testcontainers tests, SSE end to end with a fake model, live measurement (§2), security review |
| 2.4 Evals | 15 scenarios (13 grounding, 2 injection), deterministic grader, recordings per model; CI runs `check` | AI-06, D-28 | eval check exit 0; Sonnet 5.5 15/15, Haiku 5.5 0/15 |
| 2.5 Time + line-up | `time-filter-v1`, `?at=`, time slider, line-up swimlane with table alternative, side-project-v2 dated (D-30) | FR-030, FR-031, FR-070 | MC/DC tests, SQL parity test, `time.spec.ts` |
| 2.6 Lenses + filters | `neighbour-filter-v1` (genre, country, era, relation type), facets, all in the URL | FR-020, FR-021 (without label), FR-070 | MC/DC + parity tests, `filters.spec.ts`, k6 `filtered` |
| 2.7 *Surprise me* | `surprise-v1` (seeded, distance 2–4, less prominent half), shareable seeded link | FR-060, FR-070 | rule + finder tests, `surprise.spec.ts`, k6 `surprise` |
| 2.8 Discogs credits | CC0 releases dump → 12.4 M artist-level `credit` relations (roles performer / writer / producer / engineer), filters v1; ListenBrainz deferred (D-31) | D-27, R-01–R-05 | idempotency on the full dump (second run unchanged), `DiscogsPipelineTests`, `credits.spec.ts` |
| 2.9 Verification | Phase 2 demo journey, SLO measurements, this report | — | `frontend/e2e/phase-2-demo.spec.ts` |

Catalog on the full dump: 3,058,617 artists; relations: MusicBrainz 687,892, derived 425,873, Wikidata 7,801, Discogs 12,385,481;
14,482 Wikipedia texts.

**The demo (brief §8)** is one Playwright test on the full dump: the Bo Diddley → Queens of the Stone Age route over MusicBrainz and
Wikidata facts (4 steps, each with its source), narrated on request with the recorded Sonnet 5.5 answer of the eval scenario (every part
linked to its step, axe clean), then Deep Purple scrubbed 1968 → 1984 → 2002 (Rod Evans, then Ian Gillan, then Steve Morse in the line-up),
and both URLs give the same view in a fresh browser context.

### Tests (2026-12-06, all green)

| Suite | Result |
|---|---|
| .NET (domain, application, architecture, integration on Testcontainers) | 324 + 150 + 8 + 243 = 725 passed |
| Vitest (frontend units) | 168 passed |
| Playwright + axe on the full dump (Edge), incl. 10 admin journeys with a real Keycloak sign-in | 49 passed; 5 opt-in (benches, screenshots) |
| Narration evals (recorded, CI) | exit 0 |
| Mutation (Stryker, Critical scope) | ≥ 95 % gate green in CI |
| CI on GitHub (run 47626098880, commit `a6cad8d`) | green — but see §5.1: the e2e job is still a placeholder |

## 2. SLO measurements (D-21)

| Measure | Target | Result | Source |
|---|---|---|---|
| Typeahead / search p95 | < 100 ms / < 150 ms | **78 ms** | k6 `explore.js`, 2026-12-06, with the Discogs credits loaded |
| Neighbourhood p95 (filtered) | < 200 ms | **23 ms (24 ms)** | idem |
| Artist detail p95 | < 200 ms | **16 ms** | idem; 67,074 requests, 0 errors |
| *Surprise me* p95 | < 1.5 s (k6 threshold, Claude) | **355 ms** | idem |
| Paths p95 (50 fixed pairs) | < 1.5 s | **215 ms** | k6 `paths.js`, 3,869 requests, 0 errors |
| Narration first segment, cold | median < 3 s, p95 < 6 s | **median 2.4 s, p95 5.0 s**; cached 49–67 ms | `narration-bench.spec.ts`, 9 routes, 2026-12-05 (prompt `narration-v2`; not re-run: unchanged since, and each run costs money) |
| Availability | 99.5 % once hosted | not measurable (local, D-20) | — |

## 3. Assumptions

- Measurements are local (Docker Desktop on one machine); hosted numbers follow after the hosting decision (D-20).
- The narration latency is dominated by the provider's first token (measured 2026-12-05); it was not re-measured after the data rebuild.
- The recorded narration in the demo test stands for the live one: the live route without credits is the same four relations as the eval
  scenario (checked 2026-12-06), and the recording passes the grader.

## 4. Decisions taken by Claude in Phase 2 (recorded, changeable)

`path-rule-v1` and the path budgets; narration split into backend/web, starts only on request, thinking off for Sonnet; the price table in
the admin settings; eval grader rules (incl. the new "no UUID in the text" production rule); facet field `code`; travel resets filters;
*Surprise* budgets and the k6 threshold; `discogs-credit-filter-v1`; the e2e demo story pins the relation types without credits. Details in
the plan (§ Decisions taken by Claude) and ADR amendments 0004, 0007, 0014, ADR 0017. User decisions in Phase 2: D-25..D-31.

## 5. Known limitations

1. **e2e is not in CI.** The `e2e + a11y` job only prints a notice (unchanged since Phase 0); all Playwright journeys run locally on the
   full dump. The Phase 1 report's "CI incl. e2e green" overstated this. See G2-3.
2. **Discogs writer credits shorten routes a lot.** On the 50 fixed pairs: with credits 46 connect within 6 hops (27 of them in 3, 9 in 2);
   without credits 13. Many short routes run through a songwriter credit on a cover (Bo Diddley → Dwarves → QOTSA): true, but a weaker
   story than a collaboration. See G2-2.
3. **NFR-04 partly:** traces run web → API → outgoing HTTP (incl. the AI provider); database calls are not traced (no Npgsql
   instrumentation), and an end-to-end narration trace in Tempo was not checked in this phase.
4. **Label filter (FR-021)** not delivered: no label data yet (BACKLOG: Discogs labels).
5. **Sound lens thin:** 7.8 k influence edges; no similarity source until MetaBrainz publishes one (D-31).
6. **RK-17:** most memberships undated (8.5 % of derived side projects dated); the time slider is only as good as the data.
7. **Narration in English only** (D-06); Haiku 5.5 fails the evals, Sonnet 5.5 stays.
8. **Not verified:** SonarQube/Sigrid (no tokens, OQ-14); hosted SLOs; a separate read-only database role for narration (ADR 0007).

## 6. Decisions for the user at this gate

| # | Decision | Options | Recommendation |
|---|---|---|---|
| G2-1 | **Approve Phase 2** | approve / reject with findings | Approve; the limitations in §5 are recorded with follow-ups |
| G2-2 | **Discogs credits in routes** | (a) keep all credits in routes as now / (b) credits off by default on the path page (user can switch them on) / (c) writer credits out of routes by default (`path-rule-v2`), performer, producer and engineer stay | (c): producer, engineer and performer credits are real collaborations and keep routes short (connectivity is the point); writer credits are mostly covers. Small change (a role filter in the path query + one chip); (b) if you want the demo story by default |
| G2-3 | **e2e in CI** | (a) a fixture-based subset of the journeys in CI (tagged specs, Compose stack in the job), full-dump journeys stay local and run at each gate / (b) keep e2e local only | (a), as the first slice of Phase 3: a UI regression should fail a PR, not wait for a gate |
| G2-4 | **SonarQube / Sigrid (OQ-14)** | provide tokens now / defer to before hosting | Provide when convenient; the CI steps are in place and skip without tokens. If deferred, recheck at the hosting decision |
