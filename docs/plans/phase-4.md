# Phase 4 plan — design fidelity, then ready for a public demo

Branch `phase-4` (draft PR from the first commit, D-46). Decisions: D-45 (scope: ready for a public demo), D-47 (design fidelity first).

## Requirements
- Every design screen (`docs/design/README.md`, 01–08) matches its design in layout and visual weight; gaps and their actions in
  `docs/design/gap-2026-12-06.md`. FR-100 (list view), FR-102 (reduced motion), WCAG 2.1 AA and NFR-02 (layout hash) keep holding.
- Then the operational readiness of the Phase 3 gate report §6 (4.1–4.7), starting with the hosting decision (D-20).

## Slices

| # | Slice | Done when |
|---|---|---|
| 4.0a | **Artist page: side panel + sky** — done 2026-12-06 — right-hand panel with tabs Listen · About · Facts · Line-up · Discography · Links (`?tab=`, WAI-ARIA tabs), personal content and add-to-map in the panel, larger centre star and radial layout per relation group, time strip at the bottom of the sky, Surprise me in the header | screenshot next to 02/03 at 1440×900; e2e + axe green; list view still server-rendered below |
| 4.0b | **Landing** — done 2026-12-06 except the footer counts (they need a new API read; open for 4.0g) — ambient sky of well-known artists, Surprise me in the search bar, "Try" chips, How it works / Sources, counts in the footer | screenshot next to 01; LCP not worse than now |
| 4.0c | **Path** — done 2026-12-06 except the "other routes" card (the API counts alternatives but does not list them; open for 4.0g) and numbered stop badges in the sky — golden route with numbered stops, narration panel on the right, step strip, pickers in the header | screenshot next to 04 |
| 4.0d | **Time** — done 2026-12-06 — time panel with play, event dots and swimlane; joins/leaves rings in the sky | screenshot next to 05 |
| 4.0e | **Mobile** — done 2026-12-06 except the one-row header of design 07 (logo, search, lens and list icons; open for 4.0g) — sky on top, bottom sheet with the same tabs | screenshot next to 07 at 390×844 |
| 4.0f | **Map** — done 2026-12-06 except Replay trail and the avatar menu (avatar initials were already out of scope) — three columns (your maps + legend, sky, notes and facts), trail strip, Export to Obsidian in the header, avatar menu | screenshot next to 08 |
| 4.0g | ✅ **Verification** (approved 2026-12-06 after 4.0h–4.0m) — all screens side by side for the user (⛔ check before 4.1) — answered 2026-12-06: finish everything first (D-48, slices 4.0h–4.0k), then a last side-by-side check | user approves the look |
| 4.0h | ✅ **List view** (06): `?view=list` opens a modal `<dialog>` over the sky (header icon or `L`; `L`/Esc/"Back to the sky" close): left card with mini map (rings per relation type, focused row highlighted), "Show" chips per group (never all off), key legend; right card with the grouped table and a gold focus ring. The table stays in page flow at `#connections` without JavaScript. Enter travels and leaves list mode (Claude) | screenshot next to 06 |
| 4.0i | ✅ **Mobile header** (07): one row below `md` — logo mark, search, a lens popover and a menu (list view, language, account) as `<details>` disclosures; 44 px targets | screenshot next to 07 |
| 4.0j | ✅ **Landing footer counts** (01): `GET /api/v1/catalog/stats` (artists, connections = every `catalog.relation` row, data version; counted once per data version, ETag, `max-age=3600`); footer "3,058,617 artists · 13.5M connections" / "3.058.617 artiesten · 13,5 mln. verbindingen"; omitted when the API is unavailable. No Privacy link (no privacy page yet) | screenshot next to 01; contract additive |
| 4.0k | ✅ **Other routes** (04): `GET /paths` returns up to 3 `alternatives` of equal length (`path-alternatives-v1`: k-best over the parent DAG, k = 4 per node, a 250,000-candidate budget → no alternatives, never an error); `?route=N` (1–4) draws, lists and strips that route; card "Other routes of equal length" named by `route-label-v1` (the artist that sets a route apart; Claude at integration); narration stays on route 1 with a note on the others; `path-layout-v3` keeps the start clear of the card | screenshot next to 04; contract additive |
| 4.0l | ✅ **Backend speed** (`docs/reports/perf-4.0l.md`) (user, 2026-12-06: adopt the FabricSuite SQL patterns where they help): data version held in memory, artist detail in one round trip, neighbourhood node set computed once, fewer round trips in search and `PersonalSession`, a version-keyed size-limited result cache with single-flight (`Caching__Enabled`), Postgres settings for SSD and JIT off; parallel BFS batches and an in-memory search index → BACKLOG | k6 before/after, cold and cached; identical responses (parity tests) |
| 4.0m | ✅ **External links in their own tab** (user, 2026-12-06): every link to another website opens in a new tab (`ExternalLink`: `target="_blank"`, `rel="noopener noreferrer"`, a hidden "(opens in a new tab)" per WCAG G201); internal links unchanged | e2e guard over landing, artist and path pages |
| 4.1 | ✅ **Worker and job queue** (D-50, ADR 0018): `Sonstellation.Ingest` as a long-running worker container; jobs in Postgres (queued / running / done / failed, progress, log lines); downloads with resume and checksums; free-disk check before each download; compose service | job lifecycle tests on Testcontainers; a killed worker resumes |
| 4.2 | ✅ **First-run setup** (D-49, D-51, D-52; ADR 0018 "Slice 4.2" — refines D-51: a scoped, self-revoking client `sonstellation-setup` instead of the bootstrap admin in the worker, to confirm at 4.6; rule `setup-access-v2`: only while the web port is bound to loopback and no proxy is declared): until setup is done every page goes to `/setup` (loopback only): welcome → disk check → download + import of MusicBrainz, Wikimedia, Discogs with progress → external-service keys with what is missing without each (skippable) → your admin account (worker creates it in Keycloak) → done (locked) | e2e of the setup on fixtures; loopback guard tests |
| 4.3 | ✅ **Data updates** (D-53, ADR 0018 "Slices 4.3 and 4.4"): daily check, "new data available" on the admin screen, "Update now" | job tests; admin e2e |
| 4.4 | ✅ **Maintenance** (D-54, ADR 0018 "Slices 4.3 and 4.4"): VACUUM (ANALYZE) + REINDEX CONCURRENTLY above a bloat threshold after every import; admin card | integration tests |
| 4.5 | ✅ **Help system** (D-55): `/help` per kit rule 09 adapted; `release.md` en/nl. Screens that need a real session (My maps, a map, Your data, AI and your notes, the settings) are photographed by `e2e/help-screenshots-signed-in.spec.ts`; the Source data and Database cards on an installation whose worker runs (Claude: a card without a worker is no example). The Administration guide carries the Docker Desktop disk-cap note and the stuck-job restart from `README.md` / ADR 0018 (review 4.1, M3, L2) | axe on every help page; screenshots generated |
| 4.6 | **Verification** ⛔ — clean install from an empty Docker volume following the how-to. Rehearsed by Claude on 2026-12-07 on an isolated stack with the real MusicBrainz and Discogs downloads (55 min; findings and fixes in CLAUDE.md note 57 and ADR 0018 "Slice 4.6 follow-up"); Wikimedia and the keys step were not rehearsed. The user's own run on 2026-12-08 was stopped by the user after MusicBrainz, with two changes asked and built (D-56: Finish once MusicBrainz is in, a notice while Discogs and Wikimedia are added, visual progress on the Finish step; note 58). **Open: the user's run of the new flow to the end** | user runs the setup once |

## Assumptions
- The design prototypes are references, not code (docs/design/README.md); data in them is illustrative.
- Things the design shows that have no data (spectrum ring, avatar initials) stay out (gap list, "Not in scope").

## Decisions (Claude, recorded)
- Order 4.0a first: the side panel decides where notes, links, the line-up and the player live; the other screens reuse it.
- The server-rendered list of connections stays on the artist page below the sky (indexing and FR-100); the panel is the primary view.

## Known limitations
- Visual comparison is by eye against the design screenshots, not pixel diffs (designs use illustrative data).
