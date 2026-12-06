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
| 4.0g | **Verification** — all screens side by side for the user (⛔ check before 4.1) — answered 2026-12-06: finish everything first (D-48, slices 4.0h–4.0k), then a last side-by-side check | user approves the look |
| 4.0h | **List view** (06): overlay card with mini map, filter chips and key legend; focus ring on the row | screenshot next to 06 |
| 4.0i | **Mobile header** (07): one row — logo mark, search, lens and list icons | screenshot next to 07 |
| 4.0j | **Landing footer counts** (01): artists and connections from a new read-only catalogue stats endpoint | screenshot next to 01; contract additive |
| 4.0k | **Other routes** (04): the path endpoint lists a few alternative routes; a card on the path page | screenshot next to 04; contract additive |
| 4.1 | **Worker and job queue** (D-50, ADR): `Sonstellation.Ingest` as a long-running worker container; jobs in Postgres (queued / running / done / failed, progress, log lines); downloads with resume and checksums; free-disk check before each download; compose service | job lifecycle tests on Testcontainers; a killed worker resumes |
| 4.2 | **First-run setup** (D-49, D-51, D-52): until setup is done every page goes to `/setup` (loopback only): welcome → disk check → download + import of MusicBrainz, Wikimedia, Discogs with progress → external-service keys with what is missing without each (skippable) → your admin account (worker creates it in Keycloak) → done (locked) | e2e of the setup on fixtures; loopback guard tests |
| 4.3 | **Data updates** (D-53): daily check, "new data available" on the admin screen, "Update now" | job tests; admin e2e |
| 4.4 | **Maintenance** (D-54): ANALYZE + REINDEX above a bloat threshold after every import; admin card | integration tests |
| 4.5 | **Help system** (D-55): `/help` per kit rule 09 adapted; `release.md` en/nl | axe on every help page; screenshots generated |
| 4.6 | **Verification** ⛔ — clean install from an empty Docker volume following the how-to | user runs the setup once |

## Assumptions
- The design prototypes are references, not code (docs/design/README.md); data in them is illustrative.
- Things the design shows that have no data (spectrum ring, avatar initials) stay out (gap list, "Not in scope").

## Decisions (Claude, recorded)
- Order 4.0a first: the side panel decides where notes, links, the line-up and the player live; the other screens reuse it.
- The server-rendered list of connections stays on the artist page below the sky (indexing and FR-100); the panel is the primary view.

## Known limitations
- Visual comparison is by eye against the design screenshots, not pixel diffs (designs use illustrative data).
