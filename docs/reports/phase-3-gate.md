# Phase 3 gate report — Personal layer and intelligence

Date: 2026-12-06. Branch `phase-3`. Plan: `docs/plans/phase-3.md`.
Data: full MusicBrainz dump of 2026-12-02, Wikimedia top-10 k snapshot, Discogs releases dump of 2026-12-01; data version
`dc-20261201-7e3325632e7b4ca0.cadee196+mb-5b87831217831ed6+wm-ca1233f43829d0d3.c8d94d1d` (unchanged since the Phase 2 gate).

✅ **Approved by the user on 2026-12-06** (D-44..D-46): G3-1 approve, G3-2 Obsidian check passed, G3-3 (a) Phase 4 = ready for a
public demo, G3-4 merge via PR now and a draft PR per phase branch from its first slice.

## 1. Requirements — what Phase 3 delivers

| Slice | Delivered | Requirements | Verified by |
|---|---|---|---|
| 3.1 Accounts + owner scoping | `SignedIn` policy; account on first sign-in (issuer + subject only); `personal` schema with **forced RLS**, reached only through `PersonalSession` (`SET LOCAL ROLE sonstellation_personal`, NOBYPASSRLS); registration off (D-36); account menu on every page | FR-090, NFR-05, NFR-06 | `owner-access-v1` MC/DC; RLS on Testcontainers (no caller → nothing, other owner invisible, cross-owner writes refused); `account.spec.ts` |
| 3.2 Trails, maps, share link | trail recorded per session (`trail-session-v1`), kept as a map; map page (sky + list); read-only share link (128-bit token, revocable, D-41); retention 90 days for unkept trails (D-38) | FR-091, FR-070, NFR-06 | rule tests, retention worker test, `maps.spec.ts` |
| 3.3 Notes | Markdown notes on artists, release groups and relations; versioned (50 kept), compare-and-set; sanitised rendering (no raw HTML); notes on shared maps | FR-092 | sanitiser property test (fast-check), 409 on stale versions, `notes.spec.ts` |
| 3.4 Personal links, tags, favourites | personal links as their own table (never a catalogue relation), drawn dotted in the sky, listed apart; tags and favourites with a map filter | FR-093, FR-094 | architecture rules 4b/4c, RLS shared-read policy, `marks.spec.ts` |
| 3.5 Obsidian export | deterministic vault ZIP (`obsidian-export-v1`, now v2): index + one note per artist, frontmatter, facts with attribution, relations and personal links as wikilinks | FR-096, NFR-02 | golden files, byte-identical reproducible export, `vault.spec.ts` |
| 3.6 GDPR export and delete | ZIP of every personal table (read generically) + notes + AI usage; delete cascades; Keycloak account removed by an admin (D-42); processing register | NFR-06 | "export holds every personal table / delete leaves no row" integration tests, `data.spec.ts` |
| 3.7 Natural-language questions | question → `query-schema-v1` (Haiku 5.5) → validated (`query-validate-v1`) → deterministic parameterised SQL (`query-execute-v1`); interpreted query shown as editable chips; quota | FR-080, AI-04, AI-06, NFR-08 | schema parity, SQL parity against a reference evaluator, 16 query evals (Haiku 16/16), `ask.spec.ts` |
| 3.8 AI consent | consent per scope (notes, personal links), revocable, recorded; provider DPA flag; personal narrations stored only for the owner and forgotten on any change | FR-111, ADR 0011 | `personal-data-consent-v1` MC/DC, end-to-end personal narration over SSE, `consent.spec.ts` |
| 3.9 Playlist builder | per map a listening list per service (YouTube → Spotify → Deezer) with links to artist pages; Spotify export dropped (D-43) | FR-095 (builder only) | `playlist-v1` tests, `playlist.spec.ts` |
| 3.10 Vault re-import | upload of an exported vault; notes matched by MBID, three-way against `note_version` + `note_id`; conflicts resolved by the person; upload guards and a per-user rate limit | FR-097, D-39 | `vault-import-v1` MC/DC, service + API tests, `vault-import.spec.ts` |
| 3.11 Verification | Phase 3 demo journey, measurements, this report | — | `frontend/e2e/phase-3-demo.spec.ts` |

**The demo (brief §8)** is one Playwright test on the full dump with a real Keycloak sign-in: notes on Ronnie James Dio and Rainbow, a
personal link between Elf and Dio, a map with the four of them; the exported vault has one note per artist with the notes between their
markers, and **every wikilink resolves to a file of the vault** (more than eight links across five files, the personal link included); the
map shared read-only shows the notes and the link to a visitor without an account; an edit made "in Obsidian" comes back through the
re-import as version 2. The vault of that run is unpacked in `artifacts/phase-3-demo-vault/` (git-ignored) for the Obsidian check (G3-2).

Every slice had its own security review by a sub-agent; no High finding stayed open (fixes and accepted points per slice in CLAUDE.md
notes 31–40 and the BACKLOG).

### Tests (2026-12-06, all green)

| Suite | Result |
|---|---|
| .NET (domain, application, architecture, integration on Testcontainers) | 628 + 298 + 10 + 375 = **1,311 passed** (Phase 2 gate: 725) |
| Coverage gate per tier | passed; Critical 100 % line and branch |
| Mutation (Stryker), Critical scope | 100 % on every rule changed in Phase 3 (house target; CI gate ≥ 95 %) |
| Vitest (frontend units) | **270 passed** (Phase 2 gate: 168) |
| Playwright + axe on the full dump, incl. every signed-in journey with a real Keycloak sign-in | **75 passed**, 5 opt-in skipped (benches, screenshots); **five full runs in a row green** after the fixes in §5.1 |
| Evals (recorded, as in CI) | narration `check` exit 0 (Sonnet 5.5 15/15); NL query `query-check` exit 0 (Haiku 5.5 16/16) |
| Contract | oasdiff against `main`: no breaking change; `contracts/openapi.json` without CR line endings |
| CI on GitHub | run 47668348995 on `1d3ca49` **red** (see §5.2), fixed in slice 3.11; run 47668979858 on `a766ecd` **green** (all jobs, incl. mutation ≥ 95 % and coverage) |

## 2. SLO measurements (D-21)

| Measure | Target | Result | Source |
|---|---|---|---|
| Search p95 | < 150 ms | **80 ms** | k6 `explore.js`, 2026-12-06, 66,532 requests, 0 errors |
| Neighbourhood p95 (filtered) | < 200 ms | **23 ms (24 ms)** | idem |
| Artist detail p95 | < 200 ms | **15 ms** | idem |
| *Surprise me* p95 | < 1.5 s | **361 ms** | idem |
| Paths p95 (50 fixed pairs) | < 1.5 s | **210 ms** | k6 `paths.js`, 4,159 requests, 0 errors |
| Narration first segment, cold | median < 3 s, p95 < 6 s | median 2.4 s, p95 5.0 s (2026-12-05) | not re-run: each run costs money and the public path is unchanged; the personal variant (3.8) uses the same model and prompt shape |
| Personal endpoints through the web tier (no SLO set) | — | note p50 10 / p95 14 ms; maps list p50 10 / p95 11 ms; Obsidian export of 4 artists p50 26 / p95 30 ms | `phase-3-demo.spec.ts`, 30 sequential calls each, browser → BFF → API → Postgres with RLS |
| Availability | 99.5 % once hosted | not measurable (local, D-20) | — |

## 3. Assumptions

- All measurements are local (Docker Desktop on one machine, API in Release); hosted numbers follow the hosting decision (D-20).
- The personal-endpoint timings are an indication from one sequential client, not a load test; no SLO was set for them in Phase 3.
- The recorded eval answers stand for the live models (D-28); the live recordings date from slices 2.4 and 3.7.

## 4. Decisions taken by Claude in Phase 3 (recorded, changeable)

No display name or e-mail kept for an account; the trail rules and the 90-day retention mechanics; map limits (200 artists, name 1–100);
the shared map shows notes and links but no favourites or tags; notes on artists, release groups and relations, history capped at 50;
personal links between artists only; the vault stays English and artist-level; NL query model Haiku 5.5 with an unrolled schema; consent per
scope with a provider DPA flag; the playlist builder not on the shared view; the vault import offered on the map page but not tied to a map;
`obsidian-export-v2` (`note_version`, `note_id`). Details in the plan (§ Decisions taken by Claude), ADR amendments 0004, 0007, 0011 and the
CLAUDE.md notes. User decisions in Phase 3: D-36..D-43.

## 5. Known limitations

1. **e2e flakiness under the full parallel suite, fixed in 3.11.** Adding the demo made the suite heavier and three causes showed:
   (a) `vault.spec` / `vault-import.spec` navigated away before the "add to map" request was answered — now they wait for it;
   (b) the time-slider journeys moved the slider before hydration — they now wait for the account menu, as the demos already did;
   (c) three long signed-in journeys passed the 30 s budget under load — they get 60 s (alone they take about 10 s). The local e2e user
   carries about 40 maps left behind by aborted runs; harmless, not cleaned automatically.
2. **CI had not run since slice 3.3.** The workflow runs on pull requests and on `main` only; `phase-3` had no draft PR (Phase 2 had one),
   so slices 3.4–3.10 were checked locally only. The first run at this gate was red: two Domain tests found their files through
   `CallerFilePath`, which is `/_/…` in a CI build (`ContinuousIntegrationBuild`), so the golden vault test and the query-schema parity test
   failed, and with them the mutation score of the Critical scope (91.3 % < 95 %). Both now walk up to `global.json`; locally in CI mode
   Domain 628/628 and Stryker on the whole Critical scope 100 %. Proposal: a draft PR per phase branch from its first slice (G3-4).
3. **e2e is not in CI** (D-34): every Playwright journey, the signed-in ones included, runs locally on the full dump.
4. **The API connects as the database superuser.** The personal schema is safe through `PersonalSession` (role switch, forced RLS, a guard
   that refuses any command outside a unit of work), but a least-privilege login for the whole API is on the BACKLOG (with D-20).
5. **No Spotify playlist export** (D-43); the builder links to artist pages per service.
6. **Before any public launch** (BACKLOG, marked ⛔): zero data retention with the AI provider; trademark and domain (open topic 2);
   hosting and its SLOs (D-20); SonarQube/Sigrid tokens (D-35); open registration revisited (D-36).
7. **NFR-04 partly** (unchanged since Phase 2): database calls are not traced.
8. **Re-import limits:** notes only; a note deleted and written again, a pruned version or a vault exported before slice 3.10 is a
   conflict; the import concurrency limit is per API instance.
9. **Not verified by Claude:** the vault opened in the Obsidian app (G3-2); hosted behaviour; live evals with personal notes in the bundle
   (BACKLOG).

## 6. Phase 4 proposal — ready for a public demo

The brief ends at Phase 3, and every brief feature is in, apart from those parked by a decision: Spotify export (D-43), ListenBrainz
(D-31) and Apple Music (D-05). What stands between Sonstellation and a first public demo is operational readiness, not features. Proposed
order, **risk first** (as D-25/D-40):

| # | Slice | Delivers | Needs from the user |
|---|---|---|---|
| 4.1 | **Hosting decision + infrastructure** | target and region (cost estimate in `docs/azurecosts/`), Bicep for the chosen target, managed PostgreSQL 19 or a VM with Postgres (managed 19 not GA in Europe yet), Keycloak hosting, Key Vault + managed identity for the infrastructure secrets (D-08) | D-20 decision |
| 4.2 | **Least privilege** | separate database logins (migrator, API with catalog read-only and no superuser, ingest); the personal role unchanged; container users and network rules | — |
| 4.3 | **Quality gates in CI** | SonarQube/Sigrid with tokens (D-35); a fixture-based e2e subset in CI (revisits D-34); the full-dump e2e stays local at gates | tokens; D-34 revisit |
| 4.4 | **Observability + SLOs hosted** | Npgsql tracing (NFR-04 complete), dashboards and alerts for the D-21 SLOs, availability measurement | — |
| 4.5 | **Data freshness + backups** | scheduled MusicBrainz re-import or replication packets, Discogs/Wikimedia refresh, backup and a restore drill of the personal schema | refresh cadence |
| 4.6 | **Before going public** | ZDR with the AI provider, privacy notice and processing register final, trademark/domain, registration policy (D-36), abuse limits from the BACKLOG (per-user caps, anonymous NL budget) | legal/commercial checks |
| 4.7 | **Verification + ⛔ public-demo gate** | hosted demo of Phases 1–3, hosted SLO report | — |

Alternatives: (b) a feature phase from the BACKLOG first (e.g. Dutch narration, label filter, releases on maps, vault in the visitor's
language), keeping Sonstellation local; (c) stop here and keep it as a local personal tool.

## 7. Decisions for the user at this gate

| # | Decision | Options | Recommendation |
|---|---|---|---|
| G3-1 | **Approve Phase 3** | approve / reject with findings | Approve; the limitations in §5 are recorded with follow-ups |
| G3-2 | **Obsidian check** (brief §8 demo) | open `artifacts/phase-3-demo-vault/sonstellation-dio-…` as a vault in Obsidian and confirm: wikilinks resolve, the graph view shows the five notes connected | Do it before approving; a 2-minute check Claude cannot do (no Obsidian here) |
| G3-3 | **Phase 4 scope** | (a) ready for a public demo as in §6 / (b) a feature phase from the BACKLOG / (c) stop here | (a): the features of the brief are in; the remaining risk is operational (hosting, least privilege, CI gates, data freshness, legal) |
| G3-4 | **Merge `phase-3` into `main`**, and CI per phase branch | PR now (CI must be green) / later; from Phase 4 on a draft PR per phase branch from its first slice | PR now, as with Phase 2, after G3-1; and the draft PR per phase branch, so every push runs CI |

**Answers (user, 2026-12-06):** G3-1 approved (D-44); G3-2 checked in Obsidian — wikilinks resolve and the graph view shows the five
notes connected; G3-3 (a) ready for a public demo (D-45); G3-4 PR now, merged by Claude once CI is green, and a draft PR per phase branch
from its first slice (D-46).
