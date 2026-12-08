# Sonstellation

A visual, explorable map of the music world: type an artist, see its connections bloom outward as glowing nodes on a night-sky canvas, click
through forever, listen as you go, scrub through time, find paths between artists with grounded AI narration, and keep your journeys as a
personal "second brain" that exports to Obsidian.

The full brief is `docs/PRODUCT_BRIEF.md` (written under the working title *Music.Fabric*; the product is now **Sonstellation**, see decision D-04).
Requirement IDs (FR-xxx, NFR-xx, R-xx, AI-xx) come from the brief and are stable: reference them in commits, tests and ADRs.

## Open topics (standing list)

Show this list at the start of every session. Only remove an item when it is done; add new open items here.

1. **Phase 4** — branch `phase-4`, plan `docs/plans/phase-4.md`. First **4.0 design fidelity** (D-47, D-48: slices 4.0h–4.0k in lanes),
   then the **self-hosted Docker variant** (D-49): docs/how-to, first-run setup with data download, data updates, maintenance, first admin.
   Phase 3 approved (D-44, `docs/reports/phase-3-gate.md`) and merged to `main` via PR (D-46). Slices 4.1–4.6 approved (D-61).
   Slices 4.7 (D-57), 4.8 (D-58) and 4.9 (D-60, D-64) are built and merged into `phase-4`; 4.0–4.8 are on `main` (note 64).
   **Open in Phase 4:** slice 4.10 (D-65 removal erases personal data, D-66 new temporary password), a 4.6-style run on the full
   dumps with 4.7–4.10 (the fixture journey is green, note 66), the full-dump help screenshots, the remaining owner's questions
   of note 65, and the
   Azure hosting on a budget (D-59: the user named the subscription, tenant and resource group `rg-sonstellation`; every deployment
   still needs the user's confirmation at that moment; the ids are never written into the repository).
2. Trademark check of *Sonstellation* in EUIPO / BOIP before any public launch; register a domain (RDAP on 2026-12-04: `.com`, `.app`, `.nl`,
   `.io`, `.fm` not found — probably free, unconfirmed).
3. Public hosting target and region → **BACKLOG** (D-49); revisit before any public demo (D-20). At that decision also SonarQube/Sigrid
   tokens (OQ-14, D-35).

## Relation to the FabricSuite kit

Sonstellation is **not a FabricSuite product** (user decision, 2026-12-04): it uses the kit's way of working and its code
patterns; the frontend and the database will most probably differ, and it gets no FabricSuite frontend.

- The kit `fabric-suite-rules` is a **reference, not a submodule** (D-10). Snapshot used: `fabric-suite-rules@e0405e6`, read from
  a local copy outside this repository.
- Which kit rules apply, which are adapted and which do not apply: **`docs/fabricsuite-kit-summary.md`**. Where this file or an ADR says
  otherwise, this file / the ADR wins.
- No FabricSuite branding, introduction, workspaces or shared Entra app. The help system and manuals **do** apply since D-55 (adapted).

## Phase 0 decisions (2026-12-04, question round with the user)

Each becomes (or is covered by) an ADR in `docs/adr/`; until then this table is the record.

| ID | Subject | Decision | Note |
|---|---|---|---|
| D-01 | Licensing posture | **Non-commercial**, all sources allowed (Last.fm only after its own ADR) | A later commercial launch requires a re-review of every source |
| D-02 | Hosting | **Local first (Docker Compose)**; Bicep skeleton only; target chosen at the Phase 1 gate | |
| D-03 | End-user auth | **Keycloak, self-hosted**, behind an OIDC port | Not Entra External ID; not the FabricSuite app |
| D-04 | Name | **Sonstellation** — code `Sonstellation.*`, npm `@sonstellation` | *MusicBrain* rejected: too close to MusicBrainz. Repo folder stays `MusicBrain` |
| D-05 | Streaming | Embeds **YouTube → Spotify → Deezer**; playlist export **Spotify** first | Apple Music on the backlog |
| D-06 | Languages | UI **English + Dutch** from the first screen; number/date notation **follows the language**; AI narration **English** | Deviates from kit rule 21 (Dutch notation in both) |
| D-07 | AI budget | **Everything settable in an admin UI** (global cap, per-user quotas, provider, model) | New requirement FR-110; defaults €25/month, 50 narrations/user/day, 20 NL queries/user/day |
| D-08 | Secrets | **Hybrid**: infrastructure secrets via environment (`.env` locally, never in git; Key Vault later); external-service secrets entered in the admin UI, encrypted (Data Protection), write-only | Deviates from kit rule 00 (appsettings in git) |
| D-09 | AI providers | Adapter 1 **Anthropic Claude** (Sonnet 5.5 narration, Haiku 5.5 NL→query); adapter 2 **OpenAI-compatible** (Ollama, Azure OpenAI) | Provider/model selectable in the admin UI |
| D-10 | Repo and CI | **GitHub + GitHub Actions** (CodeQL, Dependabot, SonarQube/Sigrid); kit referenced by hash, no submodule | |
| D-11 | Data volume | **Always the full MusicBrainz dump locally**; CI runs on versioned fixtures | ~60–100 GB disk, first import takes hours |
| D-12 | Design spec | On the **Superdesign canvas**, exported to `docs/design/` | ⛔ gate before UI implementation |
| D-13 | AI prompts (kit rule 16) | Public source data may go into prompts; **personal notes too, only with the user's explicit consent** (Phase 3) | New requirement FR-111; AVG processing register entry |
| D-14 | Spelling | UI and docs **British English**; API paths, JSON fields and code **American English** (`/neighborhood`) | `docs/Terminology.md` |
| D-15 | Stack | PostgreSQL (schema per module, RLS on `personal`) + Testcontainers; Next.js (App Router, TS strict) + ASP.NET Core API on .NET 10 → **.NET 11** since D-24 (modular monolith); Playwright + axe | Deviates from kit rules 01/02/13 |
| D-16 | API contract | **OpenAPI code-first** (kit rule 14): generated from the .NET endpoints, committed as `contracts/openapi.json` (OpenAPI 3.1, JSON as the build-time generator emits it — ADR 0010), CI fails on drift; TS client generated from that file | Deviates from the brief (§6.1 contract-first) |
| D-17 | Visual direction | **"v3 extreme"** (2026-12-04, after v1 was rejected as not spectacular and v2/v3 were compared): night-sky nebula tinted by the centre's genre, 3D depth with parallax and slow orbit, depth of field, bloom + diffraction spikes, particles along factual edges, aurora ribbon for *sounds like*, beat-reactive centre star with spectrum ring, cinematic intro (skippable, first visit), warp on travel, golden *you came from here* trail | Renderer reopened (ADR 0005 amendment, OQ-16); effect tiers; everything off with reduced motion |
| D-18 | Renderer | **three.js** (user, 2026-12-04, after the spike; Claude recommended Sigma.js) | Deviates from brief §6.2; ADR 0016 supersedes the renderer part of ADR 0005; OQ-16 closed |
| D-19 | Phase 1 gate | **Approved** (user, 2026-12-05), with Claude's recommendations G-1..G-7 of `docs/reports/phase-1-gate.md` | |
| D-20 | Hosting (G-2, OQ-01) | **Local through Phase 2**; target chosen before the first public demo | D-02 continues |
| D-21 | SLOs (G-3, G-4; OQ-09, OQ-13) | Typeahead p95 < 100 ms, search < 150 ms, paths < 1.5 s, narration first segment **median < 3 s, p95 < 6 s** (revised by the user 2026-12-05 after the live measurement; was p95 < 3 s), availability 99.5 % once hosted. NFR-01 "cold" = first touch of an artist on a running service | The slowest narrations wait on the provider's first token; Haiku 5.5 is compared in slice 2.4 with the evals |
| D-22 | Licences and embeds (G-5, G-6; OQ-10, OQ-11) | Genre data CC BY-NC-SA accepted under D-01; Spotify embed kept as one of three click-to-load players, never a cross-provider queue or combined player (RK-18) | |
| D-23 | BPM (G-7, OQ-15) | Default pulse; no BPM source for now | |
| D-24 | Runtime upgrade | **.NET 11** (GA Nov 2026, STS to Nov 2028 — same end date as .NET 10 LTS) and **PostgreSQL 19** (user, 2026-12-05) | Local DB upgraded with `pg_upgrade --link`, not re-created; ADR 0002 amendment |
| D-25 | Phase 2 order | **Risk first**: paths → admin → narration → evals → time/line-up → lenses/filters → *Surprise me* → sources (user, 2026-12-05) | Claude proposed quick wins first |
| D-26 | ListenBrainz | **Allowed** (user, 2026-12-05, revised: no e-mail): the ListenBrainz "Open source" statement on listenbrainz.org ("the music and listen data that our users contribute is all open source … copy and modify it for their own use") is taken as permission under D-01 | No formal licence found in docs or dumps (checked 2026-12-05); attribution to ListenBrainz shown; re-review before any commercial launch |
| D-27 | Discogs | **In Phase 2 as the last data slice**: CC0 dumps, credits aggregated to artist level; no API | ADR 0008 |
| D-28 | AI in dev and CI | **Anthropic** for development (bootstrap key in `.env` until the admin screen); CI gates on recorded outputs; live evals locally | No API key in GitHub |
| D-29 | OIDC in the web tier | **openid-client v6** + own small session module (user, 2026-12-05) instead of Auth.js v5, which is still beta | ADR 0004 amendment; own security review of the session code |
| D-30 | Dated side projects | **side-project-v2** (user, 2026-12-05): a derived side project holds from the first year a shared member had been in both groups; unknown when a shared member's start is unknown | ADR 0014 amendment; time slider hides it before that year |
| D-31 | ListenBrainz in Phase 2 | **Not now** (user, 2026-12-05): no downloadable similar-artists dataset exists (only the labs endpoint, not declared ready for external use); Discogs goes ahead alone in slice 2.8 | BACKLOG until MetaBrainz publishes a dump or a stable API; the Sound lens stays at Wikidata influences |
| D-32 | Phase 2 gate (G2-1) | **Approved** (user, 2026-12-06, on the gate questions) | `docs/reports/phase-2-gate.md` |
| D-33 | Discogs credits in routes (G2-2) | **Writer credits out of routes by default** (`path-rule-v2`); performer, producer and engineer credits stay; the user can switch writer credits on | Claude recommended this; with all credits 46 of 50 pairs connect, without credits 13 |
| D-34 | e2e in CI (G2-3) | **Local only** (user, 2026-12-06): Playwright + axe stay local on the full dump and run at every slice and gate; the CI job stays a notice | Claude recommended a fixture-based subset in CI; recorded as a known limitation |
| D-35 | SonarQube / Sigrid (G2-4, OQ-14) | **Deferred to the hosting decision** (D-20) | CI steps stay in place and skip without tokens |
| D-36 | Registration (Phase 3) | **Invite only** while not public (user, 2026-12-06): realm registration off, the admin creates accounts | Claude recommended open registration locally; revisit with D-20 |
| D-37 | Spotify playlist export | **In Phase 3** (user, 2026-12-06): the user registers a Spotify app, credentials on the admin screen | Claude recommended the BACKLOG; dev mode ≤ 25 users |
| D-38 | Trail retention (NFR-06) | **90 days** for trails not kept as a map | |
| D-39 | Vault re-import (FR-097) | **In Phase 3** (user, 2026-12-06), last feature slice | Claude recommended the BACKLOG |
| D-40 | Phase 3 order | **Risk first** (as D-25) | |
| D-41 | Sharing a map | **Read-only secret link**, revocable, no account needed to view | |
| D-42 | Keycloak account after "delete my account" (NFR-06) | **Removed by hand by an admin** (user, 2026-12-06): the API gets no Keycloak admin rights; the admin screen lists deleted accounts (issuer + subject) to remove in Keycloak | Claude recommended this; `docs/privacy/processing-register.md` |
| D-43 | Spotify export (revises D-37) | **Playlist builder only** (user, 2026-12-06): per map a listening list per service with links to each service's artist page; no Spotify OAuth or export | Spotify's 2026 development-mode rules: 5 users, owner needs Premium, artist top tracks removed, extended quota only for organisations with ≥ 250 k MAU; export → BACKLOG |
| D-44 | Phase 3 gate (G3-1, G3-2) | **Approved** (user, 2026-12-06); the user checked the demo vault in Obsidian: wikilinks resolve, graph view shows the five notes connected | `docs/reports/phase-3-gate.md` |
| D-45 | Phase 4 scope (G3-3) | **Ready for a public demo** (gate report §6, slices 4.1–4.7): hosting, least-privilege DB login, SonarQube/Sigrid, data refresh + backups, legal | Claude recommended this; feature phase and stopping rejected |
| D-46 | Merge and CI per phase (G3-4) | `phase-3` merged to `main` via PR once CI is green (Claude merges); from Phase 4 on a **draft PR per phase branch from its first slice**, so every push runs CI | CI had not run on `phase-3` after slice 3.3 |
| D-47 | Design fidelity (Phase 4.0) | **Fix the UI to match the design screens first** (user, 2026-12-06, after opening the app: no side panel, no landing sky), before hosting; gap list `docs/design/gap-2026-12-06.md`; a screenshot-vs-design comparison joins the definition of done for UI slices | Not caught at three gates: tests checked function and a11y, never the look |
| D-48 | Phase 4.0 finish (gate 4.0g) | **Finish everything before 4.1** (user, 2026-12-06): list view 06 restyle, one-row mobile header, landing footer counts (new API read), "other routes" on the path page (the API lists alternatives) | Claude recommended 06 + header only, counts and other routes to the BACKLOG |
| D-49 | Phase 4 scope (revises D-45) | **Self-hosted Docker variant first; public hosting → BACKLOG** (user, 2026-12-06): full how-to and documentation as the FabricSuite kit prescribes (rules 09/12, adapted), a first-run setup screen before the app (download and import the full databases with visible progress, external-service keys explained with what is missing without them, skippable), a check for new source data with local updates, database maintenance, and the first admin account with a password set at first run (`e2e-admin` stays as the break-glass account) | Revises the kit summary for rules 09 and 12 (help system and manuals now apply, adapted); details per question round |
| D-50 | Setup engine (D-49) | **Worker container**: `Sonstellation.Ingest` becomes a long-running worker with a job queue in Postgres; the API enqueues jobs and reads progress; the setup and admin screens show steps, speed, ETA and log lines | Claude recommended this; ADR in slice 4.1 |
| D-51 | First admin account (D-49) | **The setup worker creates it in Keycloak** with the bootstrap Keycloak admin from `.env`, only during setup; afterwards setup is locked. The API keeps no Keycloak rights (D-42 stands). `e2e-admin` stays as the break-glass account (password only in `.env`) | Claude recommended this |
| D-52 | Setup access (D-49) | **Localhost only**: setup is served only to a loopback client (checked on the vouched client IP, not only the port binding); docs warn against exposing the port before setup is done | Claude recommended a one-time setup code from the log as well; the user chose localhost only |
| D-53 | Data updates (D-49) | **Notify, the admin clicks**: the worker checks daily for new MusicBrainz / Discogs / Wikimedia data; the admin screen shows "new data available" and an "Update now" button; free-disk check before every download | Claude recommended automatic updates in a night window |
| D-54 | Database maintenance (D-49) | **Automatic after every import/update + admin card**: ANALYZE, REINDEX of indexes above a bloat threshold; the admin card shows database size, free disk, last run and "Run maintenance now" | Claude recommended this |
| D-55 | Documentation (D-49) | **In-app help per kit rule 09 (adapted) + `release.md` en/nl; PDF manuals (kit rule 12) at the first version bump**: `/help` with How-to (Playwright screenshots, dark theme only), a guide per function, Your account, Administration (setup, keys, updates, maintenance, break-glass), Architecture, Glossary (from `docs/Terminology.md`), Release notes, search, print; en/nl | Claude recommended this; revises the kit summary rows 09 and 12 |
| D-56 | Finishing setup during imports (revises the finish rule of D-49) | **Setup can be finished once MusicBrainz is imported and usable and the first admin exists** (user, 2026-12-08, during their own 4.6 run): Wikimedia and Discogs go on in the background; every visitor sees a notice naming what is still being added; the Finish step shows visual progress rows, not a sentence | Rule `setup-finish-v2`; ADR 0018 section D-56 |
| D-57 | AI keys per user (revises D-07, D-08, FR-110) | **Every user enters their own AI key; the installation key is removed, also for self-hosting; the solution never uses another user's key** (user, 2026-12-08). Without an own key there is no narration and no natural-language question; anonymous AI ends. **The cache of narrations over public data stays shared** (user): a cached story is shown to anyone, a new one is made only with the asker's key | Claude proposed it this way; the global monthly cap goes, limits become the user's own; installation-level settings (Wikimedia contact, allowed providers and hosts) stay with the admin |
| D-58 | Sign-in wall (revises the open browsing of Phases 1–3) | **The app is behind sign-in; shared-map links (D-41) and the help pages stay open** (user, 2026-12-08), fitting invite-only accounts (D-36) | Claude proposed the exceptions; setup, sign-in/out and health stay reachable as they must |
| D-59 | Azure budget and cold start | **At most €45 per month** if it is ever hosted in Azure (user, 2026-12-08); with scale to zero a free static front page shows "waking up" and forwards once the app answers | Prepared in lane `lane-azure` (note 60, ADR 0019). **The user chose the sleeping variant (Container Apps at zero), starting on the small database B1ms and scaling the SKU up when it does not perform** (2026-12-08; whether €45 is incl. or excl. VAT the user does not know). The product work it needs comes after 4.7–4.9; setup behind a cloud address needs a new decision (D-52) |
| D-60 | Rights matrix (revises D-42 for the worker; replaces the single admin role of FR-110) | **Roles and rights are kept in the app's own database and assigned on a screen "Users and rights"; three roles: Administrator, Data manager (data updates and maintenance, no users or settings), User; an administrator invites people from the app** (user, 2026-12-08: data updates may only be run by the product's administrator; the user is the admin and can appoint admins). The worker gets a lasting scoped Keycloak client to create invited accounts; the API still gets no Keycloak rights. Keycloak only signs people in; its role `sonstellation-admin` remains for the break-glass account | Claude proposed app-side rights (the kit's rights matrix pattern) and two roles; the user chose three. The first administrator is whoever setup creates — no address in code or in the repository |
| D-61 | 4.6 gate | **Approved** (user, 2026-12-08) after the user's own clean install with the D-56 flow: Finish pressed while Wikimedia and Discogs still ran | Slices 4.1–4.6 done; 4.7–4.9 follow from D-57, D-58, D-60 |
| D-62 | Repository and public site | **Code licence AGPL-3.0; repository renamed `sonstellation`** (was `MusicBrain`, the name rejected in D-04; the local folder keeps its name); README, CONTRIBUTING and the other community files; **release notes only, no GitHub Releases or version tags yet**; a **GitHub Pages site for end users and developers, rebuilt after every deployment** (user, 2026-12-08) | Claude recommended AGPL-3.0 and the rename, and a release workflow without a first version — the user chose release notes only. The data keeps its own licences (ADR on licensing, D-01) |
| D-63 | Setup behind a cloud address (revises D-52 for hosted installations) | **A setup code kept in Key Vault** (the user's proposal, 2026-12-08): the deployment stores a generated code as a Key Vault secret, the app receives it through its managed identity as configuration, the administrator reads it from Key Vault and types it on the setup screen; never printed to a log. Self-hosted keeps localhost only (D-52) | Claude had proposed a code printed in the container log; the vault is better (access control and audit, nothing in 30 days of logs). The app stays provider-neutral: it only knows "a setup code from configuration" |
| D-64 | Sign-in provider (revises D-03) | **In Azure: Microsoft Entra External ID instead of Keycloak; self-hosted and the tests keep Keycloak; one user list and rights matrix in the app for both** (user, 2026-12-08, after asking whether the kit's sign-in could replace Keycloak and wanting to invite people without an Entra organisation). Anyone with an e-mail address can be invited (one-time code or password, or Google / Microsoft sign-in); the app's user list is the gate — being able to sign in at the provider gives no access by itself. The web tier's OIDC port stays provider-neutral | Claude proposed it; the kit's own pattern (a multi-tenant Entra app: organisation and personal Microsoft accounts only) and Keycloak everywhere were the alternatives. The external tenant and the app registration are tenant changes: only with the user's confirmation at that moment |
| D-65 | Removing somebody from the user list (refines D-60, NFR-06) | **Removing an entry always erases that person's personal data** (notes, maps, links, AI key, consents) in the same action (user, 2026-12-08); disabling stays reversible and erases nothing | Claude recommended letting the administrator choose per removal; the user chose always. The confirmation must say that it cannot be undone; the Keycloak account is still removed by hand (D-42) |
| D-66 | Forgotten password (self-hosted) | **A button "New temporary password" per person on "Users and rights"** (user, 2026-12-08): the worker sets it through the invitations client, it is shown once and must be changed at the first sign-in; audited | Claude recommended this; the Keycloak console only, and the BACKLOG, were the alternatives. Not offered where the provider is not Keycloak |
| D-67 | Realm role of ordinary accounts (refines D-60, D-51) | **The user list is the only source of rights for ordinary accounts**: the worker removes the Keycloak role `sonstellation-admin` from an account once it is an active Administrator on the list; only the break-glass account keeps the role (user, 2026-12-08) | Claude recommended this; leaving the role, or only showing it on the screen, were the alternatives. With the role an administrator could not be disabled in the app |
| D-68 | Controller for content sent on a person's own AI key (D-57, FR-111) | **The person is the controller; the installation acts as processor on their instruction** (user, 2026-12-08) | Claude recommended this; the owner's position, not legal advice — reviewed again before public hosting (D-20) |

## Requirements added after the brief

| ID | Requirement | Phase |
|---|---|---|
| FR-110 | Admin settings UI: AI provider and model, global monthly AI cap, per-user daily quotas, external-service credentials (write-only). Admin role from Keycloak. Every change audited (who, when, old → new; never secret values). | P2 |
| FR-111 | AI consent: a user may allow their own notes and personal links to be used in AI prompts. Off by default, revocable, recorded with timestamp. Without consent nothing personal reaches a prompt (Critical tier). | P3 |

## Working rules (from the kit, adapted)

- Ask, don't guess on the user's choices; say when Claude chose something itself and record it.
- Plans and reports keep **Requirements, Assumptions, Decisions, Implementation details, Known limitations** apart.
- No scope creep: ideas go to `docs/BACKLOG.md`.
- Never print secrets; never commit them. Commit only when asked; branch first when on `main`.
- Tests and checks run on throwaway databases (Testcontainers / local Docker), never on a shared or remote database unless asked.
- Definition of done (per slice): builds; tests pass (new behaviour has a test, tier rules of brief §7); browser check (Playwright + axe) where
  UI changed; **side-by-side screenshot against `docs/design/screenshots` for every design screen touched (D-47)**; no pending migrations; this file has a numbered working note.

## Working notes

1. 2026-12-04 — Phase 0 step 1: this file, `docs/BACKLOG.md`, `docs/Terminology.md`, `docs/fabricsuite-kit-summary.md`. No code yet.
2. 2026-12-04 — Steps 2, 3, 6: ADRs 0001–0015 (Proposed), `docs/domain-model.md`, `contracts/query-schema.json` + `narration-schema.json`
   (ajv strict), `docs/RISKS.md` (RK-01..16, OQ-01..16).
3. 2026-12-04 — Step 5: design. v1 rejected; v2 (rich 2D) and v3 (extreme) built as interactive prototypes; user chose v3 (D-17, ADR 0005
   amendment). Eight screens in `docs/design/` (+ Superdesign drafts). Prototypes are references, not code.
4. 2026-12-04 — Step 4: skeleton. Backend `backend/Sonstellation.slnx` (5 projects + 4 test projects): domain contract types and pure rules,
   ports, 14 endpoints answering 501 with their requirement, health/OTel/rate limiting/headers, `contracts/openapi.json` generated at build
   (reproducible byte for byte), chiseled API image. Frontend Next.js 16 + next-intl en/nl, `packages/design-tokens`, `packages/api-client`
   (generated), `infra/docker-compose.yml` (Postgres 18, Keycloak 26.8, OTel Collector, Grafana LGTM), Bicep skeleton, `.github` CI with the
   ADR 0013 gates, `quality/tiers.json`. Verified locally: 90 .NET tests (architecture rules mutation-checked), 39 JS tests, lint/typecheck/build,
   full Compose stack healthy with traces arriving in Tempo. Not verified: CI on GitHub (no remote yet), SonarQube/Sigrid (no tokens).
5. 2026-12-04 — ⛔ Phase 0 gate report given to the user. Nothing committed (user commits on request; branch first, `main` has no commits).
6. 2026-12-04 — ⛔ Phase 0 gate **approved** by the user. ADRs 0001–0015 → Accepted. GitHub owner `RobertAgterhuis`
   (CODEOWNERS). Committed on branch `phase-0-foundations`.
7. 2026-12-04 — Phase 1, branch `phase-1-explore`. Slice 1.2 (MusicBrainz ingest) and 1.4 (search) committed: pipeline on the real fixture,
   idempotent, search tests on real data. Found RK-17 (membership dates often missing in MB). Slice 1.1 spike done: user chose three.js
   (D-18, ADR 0016 Accepted). Slice 1.5 in progress: search, artist and neighbourhood endpoints on Postgres (cap + clusters, ETag/304,
   problem+json 404), URL safety gate (NFR-05), API tests on Testcontainers with the fixture.
8. 2026-12-04 — Slice 1.3 committed (licence policy, Wikimedia snapshot source, genre fallback; LicensePolicy mutation score 100 %).
   **Full MusicBrainz dump imported** (2026-12-02 dump, ≈ 4.5 min, data version `mb-…`, 15 GB DB): 3.06 M artists, 688 k MB relations,
   557 k derived, 4.68 M release groups, 5.08 M search terms. Second run: empty diff, same data version (R-03 proven on the full dump).
   Fixes found by the full dump: 1,024-character artist names (migration `ArtistNamesUnbounded`), derive solo-project rule set-based
   (20+ min → 5 s). Coverage: genre family 18.9 % of all artists but 97.1 % of the top 10 k; QID 86.7 % of the top 10 k. RK-17: 23.8 %
   of member_of dated. **NFR-01 measured** with k6 (`perf/k6`): search p95 60 ms, neighbourhood p95 21 ms, after search-ranking-v2
   (ADR 0003 amendment: notable partial indexes; EF had silently merged unnamed indexes → migration `SearchIndexesNamed`).
   Open: real Wikimedia fetch needs a User-Agent contact URL from the user; slice 1.6 frontend (agent) in review.
9. 2026-12-04 — Slice 1.6 (frontend, built by a sub-agent, reviewed): BFF routes, landing typeahead, SSR artist page `/[locale]/artist/[mbid]`
   with the three.js sky behind the `SkyRenderer` port (lazy chunk, seeded layout in a worker, layout hash for NFR-02), list view (FR-100),
   breadcrumbs (FR-015), lens toggle, URL state via nuqs (FR-070), reduced motion → static tier (FR-102). Verified: lint/typecheck,
   Vitest 38 + 36, Playwright + axe 9/9 against the full-dump API, LCP local 224–636 ms. `API_BASE_URL` renamed `SONSTELLATION_API_URL`.
   TanStack Query / Zustand deferred to when client-side server state appears (Claude, BACKLOG). Not verified: e2e in CI, 50 fps with
   2,000 nodes, LCP under throttling.
10. 2026-12-04 — Security review of slice 1.6 fixed: web tier forwards only a proxy-vouched client IP (`SONSTELLATION_TRUSTED_PROXY_HOPS`,
    required in production), SSR calls charged to the visitor, breadcrumb lookups capped. **solo-project-v1 removed** (user decision):
    −130,938 derived edges on the full dump that labelled a member's own group as their solo project; v2 on the BACKLOG.
11. 2026-12-05 — Slice 1.7 discography (FR-040): artist endpoint returns `discography` (first 100 release groups + total), side-panel
    component (albums/EPs open, long tail folded, MusicBrainz CC0 attribution, en/nl). Order **discography-order-v1** precomputed at ingest
    as `artist_release_group.position` (migration `DiscographyPosition` with backfill + ANALYZE; ingest migrations now get a 30 min command
    timeout): Various Artists (298,566 release groups) 290 ms → 11 ms warm. Full-dump re-import after the migration: 0 changes (backfill
    = ingest order). Verified: .NET 211 tests, Vitest 48, Playwright + axe 13/13 on the full dump. Covers (per-image rights) and paging on
    the BACKLOG (Claude's choice: text-only list for now).
12. 2026-12-05 — Slice 1.8: ⛔ **Phase 1 gate report** `docs/reports/phase-1-gate.md` (decisions G-1..G-7 for the user). k6 now also
    measures artist detail: p95 search 52 ms, neighbourhood 10 ms, artist 7.5 ms (88,853 requests, 0 errors; API needs
    `RateLimiting__PermitPerMinutePerIp` raised for k6). Embed terms read from the providers' current documents: YouTube and Deezer allowed,
    Spotify ambiguous on "integration with other services" → RK-18; the listen panel already meets the obligations. Waiting for the gate.
13. 2026-12-05 — Phase 1 approved (D-19..D-23). `main` created from `phase-1-explore` and pushed to `github.com/RobertAgterhuis/MusicBrain`
    (public; gitleaks over the full history: one false positive, the built-in Key Vault Secrets Officer role id, in `.gitleaksignore`).
    First CI runs fixed: formatting, Spectral ruleset, web image → distroless nodejs22-debian13 (Trivy 37 → 0; two unreachable libssl
    QUIC CVEs in `.trivyignore`, expiry 2026-12-31), API image honours `.editorconfig`, coverage gate now measures unit + Testcontainers
    tests (`backend/coverage.runsettings`), new tests bring Critical to 100 % line/branch; `Sonstellation.Ingest` tier Low (Claude).
    **CI green** (run 47493938726). SonarQube/Sigrid still skip without tokens (OQ-14).
14. 2026-12-05 — D-24: **.NET 11 + PostgreSQL 19** (branch `upgrade-dotnet11-pg19`). Npgsql 11 folds `AddNpgsqlDataSource` into the core
    package (`Npgsql.DependencyInjection` removed); API image on `aspnet:11.0-resolute-chiseled` (Ubuntu 26.04), both images pinned by
    digest; EF 11: no pending model changes; contract semantically equal except tag order and two 404s now `application/problem+json`.
    Local DB: `pg_upgrade --link` 18 → 19 (tianon/postgres-upgrade, pinned), old `pg_hba.conf` kept, `vacuumdb --analyze`, old cluster
    removed after verification. Re-import on the new stack: 0 changes, same data version. 221 .NET tests, Stryker 100 % (scope now
    Licensing + Personal), e2e 13/13, k6 p95 artist 8 / neighbourhood 11 / search 54 ms. Merged local branches removed.
15. 2026-12-05 — GitHub dependency graph + Dependabot alerts enabled (user asked); dependency review now runs on PRs. **Node 26 LTS** in
    CI and the web image (#7; `engines` `>=22 <27` because this machine still has Node 22). Dependabot: #1–#3 superseded and closed,
    #4 (CodeQL action) and #8 (TypeScript 7.0, OpenTelemetry API 1.10, Tailwind 4.3.5) merged after green CI; workspaces use TS 7,
    `openapi-typescript` and `typescript-eslint` keep their own TS 5.9 for the JS compiler API. No open PRs.
16. 2026-12-05 — Node 26 locally through a version manager that follows `.nvmrc`. `engines` tightened to `>=26 <27`.
17. 2026-12-05 — Phase 2 plan `docs/plans/phase-2.md` (decisions D-25..D-28). Checked on the full dump: Bo Diddley → QOTSA shortest path
    4 hops (via The Louisiana Gator Boys and derived side-project edges; 7 hops over facts only); memberships fully dated for Yes, Deep
    Purple, Fleetwood Mac, Black Sabbath, Genesis (demo band for the time slider), King's X 0 of 3.
18. 2026-12-05 — Slice 2.1 paths (FR-050, FR-051): `PathFinder` (Application) = bidirectional BFS over the `IPathGraph` port, smaller
    frontier first, batches ≤ 1,000, every parent kept so `path-rule-v1` (hops → Σ(1 − confidence) in thousandths → node ids → relation
    ids, uuid text order) chooses among all shortest paths; alternatives counted (saturating). Work bounded while expanding (nodes 400 k,
    adjacency rows 3 M, 5 s; security review finding) → `budget_exceeded`, never "no path". `GET /paths` live; page `/[locale]/path`
    (pickers reuse the typeahead, "travel via" chips, route left to right in the sky via a fixed `path-layout-v1`, sourced step list,
    "find a route from here" on the artist page). Full dump: Bo Diddley → QOTSA 4 hops (225 ms cold, 20 ms warm); 50 pairs cold p95
    110 ms, k6 p95 20 ms; only ~26 % of top-10 k pairs connect within 6 hops (plan, known limitations). Verified: .NET Domain 147,
    Application 33, Integration API/catalog 59; Vitest 56; Playwright + axe 20/20. Stale `next start` servers from earlier e2e runs
    (ports 3100–3104) made every e2e fail with 404s until stopped — check for them first.
19. 2026-12-05 — D-26 revised (ListenBrainz allowed, OQ-12 closed). D-29: `openid-client` v6 instead of Auth.js v5, which is still beta.
    **Slice 2.2a admin backend (FR-110):**
    - JWT resource server (`AuthenticationSetup`, ADR 0004 amendment) and the `AdminOnly` policy; `AdminService` re-checks the role first.
    - Settings in `admin.setting` as one versioned JSON row (409 on a stale version; the same values write nothing).
    - Write-only credentials, encrypted with Data Protection (purpose per kind, key ring in `admin.data_protection_key`, certificate required
      outside Development).
    - Audit per changed field; credentials are audited without values. `Ingest migrate` applies the admin schema (local DB migrated).
    - Security review by a sub-agent: endpoint-bound openai-compatible key (cleared when the base URL changes; http only on loopback),
      Development-only unprotected key ring, credential insert race. Remaining points are in ADR 0009 (SSRF allow-list → slice 2.3).
    - Verified: .NET Domain 180, Application 60, Architecture 8, Integration 141; coverage gate passed (Critical 100 %); Stryker 100 %
      (`Secret` added to the scope); no pending model changes for either context.
20. 2026-12-05 — **Slice 2.2b web sign-in + admin screen (FR-110, D-29):**
    - `openid-client` 6.9.1 + `jose` 6.3.0: `lib/auth/seal.ts` (HKDF key per purpose, JWE dir/A256GCM, chunked cookies, `returnTo` guard)
      and `lib/auth/session.ts` (the only module touching tokens); routes `/api/auth/login`, `/api/auth/callback/keycloak`, POST
      `/api/auth/logout` (same-origin, answers a continue page because CSP `form-action 'self'` blocks a 303 after a form post); `proxy.ts`
      refreshes tokens on admin page loads.
    - Admin screen `/[locale]/admin` en/nl: settings form (server actions, 409 → conflict message, field errors tied to inputs, submitted
      values kept after a refused save), write-only keys (hint + who/when, set/remove), change log in UTC. Not indexed.
    - **Realm fix:** the realm file's own `clientScopes` made Keycloak skip `basic`/`profile` (`invalid_scope`, and no `sub` in tokens);
      the API mappers now sit on the `sonstellation-web` client. Local realm re-imported. `infra/keycloak/provision-dev-users.sh`
      (idempotent) creates `e2e-admin@example.invalid` / `e2e-user@example.invalid`; passwords only in `.env` (`E2E_*`). `.env` had
      empty `AUTH_KEYCLOAK_ID`, `AUTH_KEYCLOAK_ISSUER`, `AUTH_URL`; filled with the local values (not secrets).
    - Security review by a sub-agent: open redirect after URL normalisation (High), lost escape in the proxy matcher (Medium), concurrent
      refresh signing out (Medium) and four Lows fixed with tests; accepted points in ADR 0004 and the BACKLOG.
    - Verified: Vitest 88; Playwright + axe 30 passed, 4 skipped, incl. 10 admin journeys with a real Keycloak sign-in (skipped in CI:
      no Keycloak there). Run the API with `dotnet run --no-launch-profile` (the launch profile overrides `ASPNETCORE_URLS`).
21. 2026-12-05 — **Slice 2.3a narration backend (FR-052, AI-01/02/05/07/08, NFR-08; ADR 0007 amendment).** Split in 2.3a backend / 2.3b web
    (Claude).
    - Domain: `EvidenceCheck.IsGrounded` (schema limits incl. no URLs/markup/bare domains), `ModelCallPolicy.MayCallModel` + `ModelPrice.Cost`,
      `NarrationCacheKey`; price table in `AdminSettings` (defaults Sonnet 5.5 2/10, Haiku 5.5 0.10/0.50 €/MTok; an update without prices keeps
      them). Critical tier + Stryker scope extended (100 %).
    - Application: `PathNarrator` (cache → reserve → stream → grounded segments only → store → settle in `finally`, 90 s deadline),
      `SegmentStreamParser`, `GroundingBundleBuilder` (allow-list), prompt `narration-v1` (embedded).
    - Infrastructure: Anthropic adapter (SDK 13.17.0, structured output, effort low; it sends the key as `Authorization: Bearer`),
      OpenAI-compatible adapter (allow-list `Ai__OpenAiCompatibleAllowedHosts`, no redirects), ledger `admin.ai_usage` (advisory lock,
      idempotent request id), cache `narration.narration_record`; migration `AiUsageAndNarrationCache` (local DB migrated).
    - API: SSE `GET /api/v1/narration/path?from&to&types&maxHops` (start/segment/end/error), anonymous bucket = HMAC of IP (/64 for IPv6) with
      `Narration__ClientBucketKey` (required outside Development); prices in the admin settings contract.
    - Security review by a sub-agent: H1 (disconnect before first text released the reservation), M1 (IPv6 rotation), M2 (no usage = €0),
      three Lows fixed with tests; the automated review after the push found partial usage after text, and a cut-off stream's count, billed too low (now ≥ the
      reservation); the rest on the BACKLOG. Not yet: server-side refusal fallback (beta), live call with a real key (2.3b).
    - Verified: .NET Domain 240, Application 116, Architecture 8, Integration 190 (adapters on HTTP stubs, SSE end to end with a fake model,
      concurrent ledger on Testcontainers); coverage gate passed (Critical 100 %); Stryker 100 %; oasdiff green; Vitest 88; no pending
      model changes.
22. 2026-12-05 — **Slice 2.3b narration in the web tier (FR-052, FR-110, NFR-08; ADR 0007 amendment 2.3b).**
    - BFF `GET /api/narration/path` (validated query rebuilt, token or vouched client IP forwarded, stream passed through with
      `no-store, no-transform`, cross-site `Sec-Fetch-Site` refused); `lib/narration.ts` (query check, incremental SSE reader, event guard).
    - `NarrationPanel` on the path page: starts only on request (Claude), `fetch()` streaming (no auto-reconnect), parts linked to `#step-n`,
      error per code with retry where useful, cached badge, `data-first-segment-ms` for measurement. en/nl.
    - Admin screen: price table (euro per million tokens, two spare rows, emptied row removed, field error on the table).
    - Local setup found: `.env` lacked `Authentication__Authority`/`Audience` (admin e2e signed in but every API call 401) — added (not
      secrets); the full e2e suite needs `RateLimiting__PermitPerMinutePerIp` raised locally (all calls from 127.0.0.1).
    - Verified: Vitest 125; Playwright + axe 33 passed, 4 skipped, twice in a row (incl. narration without a key → `provider_unavailable`
      with retry, price table journey with a real Keycloak sign-in). `e2e/narration-bench.spec.ts` (NARRATION_BENCH=1) measures the live
      first segment once a key is set.
    - **Live measurement** (user's key on the admin screen, 9 routes over the full dump, ≈ €0.18 in total): the key works as
      `Authorization: Bearer`; every narration grounded (0 dropped, coverage 1.00). First segment cold, v1 prompt: median 3.0 s, p95 5.6 s;
      thinking off for Sonnet 5.5 (`between_tools`, Claude): p95 5.0 s (no gain, kept: same quality, no thinking tokens); prompt
      **narration-v2** (one short opening sentence first, user's choice): median 2.4 s, p95 5.0 s, cached 49–67 ms. The slow tail is the
      provider's first token, so the user revised D-21 for narration to median < 3 s, p95 < 6 s; the bench now checks that.
23. 2026-12-05 — **Slice 2.4 evals (AI-06, D-28; ADR 0007 amendment 2.4).**
    - `evals/narration/scenarios` (15: 13 grounding over the full dump, 3 of them dated memberships; 2 injection cases in a name and a role)
      store the grounding bundle; `GroundingBundleBuilder.FromJson` reproduces the production input hash.
    - `Application/Evals/NarrationGrader`: schema, dropped, coverage, order, unsupported years, forbidden phrases, opening length — all
      deterministic. Runner `backend/tools/Sonstellation.Evals` (`check` offline with a Markdown report, `capture` from the dump, `record`
      live with the admin-screen key). CI runs `check` after the unit tests and uploads `eval-report`.
    - Live recordings (≈ €0.12): Sonnet 5.5 15/15 pass, median first segment 1.9 s; Haiku 5.5 0/15 (relation UUIDs in the text, long
      openings) → Sonnet stays. New production rule from the evals: `EvidenceCheck` refuses a UUID in the text.
    - Found while building: the bundle JSON escapes "–" as `\u2013`, which hid period end years from the year check (test added).
    - Verified: .NET Domain 243, Application 138 (+ the rest unchanged), eval check exit 0.
24. 2026-12-05 — **Slice 2.5 time slider + line-up (FR-030, FR-031, FR-070; D-30).**
    - Domain: `Period.StatusIn` = rule `time-filter-v1` (Active / DateUnknown / Inactive; MC/DC tests), SQL twin `NotInactive` with a parity
      test on Postgres; `LineupOrder` = rule `lineup-order-v1`.
    - API: neighbourhood adds `years` (slider range), `timeRule`, `dateUnknownEdges`; `GET /groups/{mbid}/lineup` live (was 501), ETag/404.
    - **D-30 side-project-v2** (user): derived side projects dated at ingest; full dump re-imported (7.5 min, 425,873 derived updated,
      36,375 = 8.5 % dated). Deep Purple 1968: 5 founders + The Savages; 34 side projects stay marked "date unknown" (RK-17).
    - Web: `?at=` in the URL, `TimeSlider` (native range, 250 ms settle, joins/leaves caption, "All years"), `Lineup` swimlane SVG with a
      table alternative, undated relations dimmed in the sky and chipped in the list; en/nl.
    - Azure cost estimate by a sub-agent in `docs/azurecosts/` (user request; Sweden Central: demo ≈ €62, small production ≈ €333,
      HA ≈ €585 per month; managed PostgreSQL 19 not GA in Europe yet).
    - Found: a `next start` left on port 3100 by an aborted e2e run answered health 200 and pages 500 — e2e reuses it; kill it first.
    - Verified: .NET Domain 257, Application 138, Architecture 8, Integration 206; Vitest 142; Playwright + axe 37 passed, 5 skipped
      (time spec twice in a row); eval check exit 0.
25. 2026-12-05 — **Slice 2.6 lenses + filters (FR-020, FR-021, FR-070).**
    - Domain: `NeighbourFilter` = rule `neighbour-filter-v1` (genre family, country, era on the neighbours; MC/DC tests), `Era`;
      SQL twin `KeepsNeighbour` (COALESCE so an unknown value is false, not NULL) parity-tested on Postgres.
    - API: neighbourhood takes `genre`, `country`, `era` (validated, 400 per field) and returns `filterRule`, `facets` (per genre family and
      country, before filters) and the applied `types`. A facet's filter value is `code`: `WriteOnlyContractTests` forbids a `value` field in
      any response schema (credential guard) — keep it that way.
    - Web: `types`, `genre`, `country`, `era` in the URL (canonical order, one URL per selection); `FilterPanel` (native checkboxes/selects,
      `useOptimistic`, facet counts, countries via `Intl.DisplayNames`, clear); empty state "No relations in this lens with these filters";
      lens switch keeps year + filters but not types; travel resets them (Claude). en/nl.
    - k6 `filtered` scenario: p95 11.6 ms (neighbourhood 13.7, artist 10.9, search 61.4; 92,123 requests, 0 errors). Run k6 from Git Bash
      with `MSYS_NO_PATHCONV=1`, or `-w /k6` becomes a Windows path.
    - Verified: .NET Domain 280, Application 138, Architecture 8, Integration 226; Vitest 154; Playwright + axe 41 passed, 5 skipped
      (filters spec twice in a row); eval check exit 0.
26. 2026-12-05 — **Slice 2.7 *Surprise me* (FR-060, FR-070).**
    - Domain: `SurpriseRule` = rule `surprise-v1` (candidates at distance 2–4, less prominent half, index = SHA-256 of rule, centre, seed and
      data version over the pool in MBID order; seed 0 … 2^53 − 1). Application: `SurpriseFinder` (BFS over `IPathGraph`, data-only budgets
      so hubs stop deterministically; time limit → `budget_exceeded`). `IPathGraph.GetProminenceAsync` added.
    - API: `GET /surprise?from&seed&lens|types` live (was 501): outcome found / isolated / budget_exceeded, target summary, distance,
      candidates, rule and data version; 400 per field, 404 unknown start, ETag. oasdiff ignores added (the endpoint only answered 501 on main).
    - Web: "Surprise me" on the artist page → `/[locale]/surprise` draws a seed and redirects to the seeded URL → artist with the start on
      the trail and `surprise=<seed>`, plus "Same jump (shareable link)"; isolated start explained; en/nl.
    - Full dump: warm 120–330 ms (first cold 1.4 s), 12–23 k candidates from popular artists; k6 `surprise` p95 276 ms (83,424 requests,
      0 errors; other scenarios unchanged). Isolated test artist: Tôle-Ache (no relations).
    - Automated security review after the push: the row and node budgets were checked only between batches / levels, so one hub could
      make a single read unbounded. Fixed: `IPathGraph.ExpandBoundedAsync` (SQL `LIMIT` = remaining rows + 1; a level that reaches it is
      dropped whole, so the partial answer never counts) and the node budget checked per batch, keeping the first nodes by MBID. Same
      targets on the full dump as before the fix. (`PathFinder` still uses the unbounded read under its own 3 M row budget — BACKLOG.)
    - Verified: .NET Domain 291, Application 150, Architecture 8, Integration 234; Vitest 168; Playwright + axe 45 passed, 5 skipped
      (surprise spec twice in a row); eval check exit 0; oasdiff exit 0.
    - Keep XML `<summary>` of contract records and endpoints on **one line**: a multi-line summary puts the platform's line endings into
      `contracts/openapi.json` and CI fails on drift (hit in 2.5 and again here). Check: no `\r\n` in the generated file.
27. 2026-12-06 — **Slice 2.8 Discogs credits (D-27, D-31; ADR 0017).**
    - Domain: `DiscogsCreditRole` = rule `discogs-credit-role-v1` (non-musical roles dropped; producer / engineer / writer / performer).
      Infrastructure: `DiscogsReleaseReader` (streamed XML, track credits to the track's artists), `DiscogsPipeline` (prepare → binary COPY
      → project → apply → finalise, staging dropped at the end), command `Ingest discogs <releases-dump>`. Resolution only through
      MusicBrainz's own Discogs links (unique, no placeholders, no Various Artists). Filters `discogs-credit-filter-v1` (Claude, after the
      first full run): no credit after the credited artist's end year, none between a pair already linked by `member_of`.
    - Full dump (Discogs 2026-12-01, 10.6 GB): 12,385,481 credit relations (performer 5.39 M, writer 3.70 M, producer 1.91 M, engineer
      1.39 M), 14 min; second run 10.7 min, +0 ~0 −0, same data version. k6: neighbourhood p95 23 ms, filtered 24, artist 16, search 78,
      surprise 355, paths 215 ms. Contract unchanged.
    - Routes get shorter: Bo Diddley → QOTSA is now 2 hops via a writer credit on a Dwarves cover. The e2e demo story pins the relation
      types without credits; a new test checks the shorter route names Discogs. Cost model for covers → BACKLOG, question for the gate.
    - **Disk incident:** the second v2 run filled the drive that holds Docker's disk image, Postgres and Docker died, and the
      image was damaged while it was being moved. The user discarded the Docker disk and gave it another drive; Claude rebuilt the
      stack: compose up, migrate, MusicBrainz (8.3 min, same `mb-5b87831217831ed6`), Wikimedia top 10 k (7,801 influences, 14,482 texts),
      Discogs, Keycloak dev users. The admin settings and the encrypted Anthropic key are gone: re-enter the key on the admin screen.
      Lesson: check free space on the Docker disk's drive before an import; never run two big imports back to back.
    - Verified: .NET Domain 324, Application 150, Architecture 8, Integration 243; Playwright + axe incl. new `credits.spec.ts` (en + nl)
      and the updated `path.spec.ts`; eval check exit 0; `dotnet format` and Prettier clean.
28. 2026-12-06 — **Slice 2.9 verification + ⛔ Phase 2 gate report** `docs/reports/phase-2-gate.md` (decisions G2-1..G2-4 for the user).
    - `e2e/phase-2-demo.spec.ts`: Bo Diddley → QOTSA over facts without credits (4 steps), narrated with the recorded Sonnet 5.5 answer of
      eval scenario `bo-diddley-to-qotsa` streamed through `page.route` (D-28: no key in tests), Deep Purple 1968 → 1984 → 2002, both URLs
      identical in a fresh context. The live route without credits is the same four relations as the scenario (checked).
    - Connectivity on the 50 k6 pairs: with Discogs credits 46 connect within 6 hops (3 hops: 27, 2 hops: 9), without credits 13.
    - **Found:** the CI `e2e + a11y` job is still the Phase 0 placeholder (`echo`); Playwright never ran in CI. The Phase 1 report said
      otherwise and is corrected; decision G2-3 proposes a fixture-based subset in CI as the first Phase 3 slice. NFR-04: database calls
      are not traced (no Npgsql instrumentation).
    - Local `next start` needs `SONSTELLATION_TRUSTED_PROXY_HOPS=0` (missing from `.env`; the user was asked to add it).
    - Verified: Playwright + axe full suite on the full dump incl. the demo; .NET 725 and Vitest 168 unchanged since slice 2.8.
29. 2026-12-06 — **path-rule-v2 (D-33, Phase 2 gate G2-2).**
    - Domain: `Traversal(Types, WriterCredits)` with `Allows` (MC/DC tests); `PathQuery.WriterCredits` (default false) is part of the
      `PathId`; `PathRules.Version` = `path-rule-v2` (ordering unchanged). The `IPathGraph` expansions take a `Traversal`; the SQL twin in
      `PostgresPathGraph` is parity-tested against `Allows` on the Discogs fixture. `SurpriseFinder` walks every credit (surprise-v1 unchanged).
    - API: `writerCredits` (bool, default false) on `GET /paths` and the narration stream; contract additive (oasdiff: no breaking change).
    - Web: `writers=true` in the URL, a "Writer credits" chip next to "Credit" (only when credits are on), a one-line hint, the role shown in
      each route step (`data-role`); the narration BFF forwards `writerCredits=true` only. en/nl.
    - Full dump: Bo Diddley → QOTSA default 2 hops via Dana G. Smart (producer 2008, performer 2010); with writer credits via the Dwarves cover.
      50 pairs: 46 connect either way; hops 2/3/4 = 8/21/14 (was 9/27/7 with writers). k6 paths p95 201 ms.
    - Verified: .NET Domain 332, Application 151, Architecture 8, Integration 245; Vitest 171; Playwright + axe 50 passed, 5 skipped.
      Note: with the key set locally, the path spec's narration test makes one live call per new route (then cached).
30. 2026-12-06 — Phase 2 merged to `main` (PR #10, merge commit c55e1cf, CI green); branch `phase-2` deleted. **Phase 3 plan**
    `docs/plans/phase-3.md`: slices 3.1 accounts + owner scoping (forced RLS), 3.2 trails/maps/share link, 3.3 notes, 3.4 personal links/tags,
    3.5 Obsidian export, 3.6 GDPR export/delete, 3.7 NL questions, 3.8 AI consent, 3.9 Spotify export, 3.10 vault re-import, 3.11
    verification. User decisions D-36..D-41 (question round 2026-12-06).
31. 2026-12-06 — **Slice 3.1 accounts + owner scoping (FR-090, NFR-05, NFR-06, D-36; ADR 0004 amendment).**
    - Domain: `OwnerAccess.Allows` = rule `owner-access-v1` (signed in × caller × owner, MC/DC), `OidcIdentity` (issuer + subject, ≤ 255);
      `User` keeps no display name or e-mail (with e-mail as the Keycloak user name the token's name *is* the address; Claude).
    - **Found:** the API connects as the Postgres image's superuser, which bypasses even forced RLS. So `personal` is reached only through
      `PersonalSession`: one transaction per unit of work, `set_config('app.user_id' | 'app.issuer'+'app.subject', …, true)` and
      `SET LOCAL ROLE sonstellation_personal` (NOLOGIN, NOBYPASSRLS, owns nothing). Migration `InitialPersonal`: `personal.user_account`,
      forced RLS, policy on `personal.current_user_id()`. `PersonalSessionGuard` (EF interceptor, API only) refuses any command outside a
      unit of work. A least-privilege login for the whole API → BACKLOG (D-20).
    - API: policy `SignedIn` on `/api/v1/me`; `GET /api/v1/me` creates the account on first call (`INSERT … ON CONFLICT DO NOTHING` + select).
      Web: `GET /api/account` (session cookie only, `private, no-store`), `AccountMenu` in the header on every page (static landing stays
      static), `ui_locales` en/nl on login, best-effort account creation in the OIDC callback. Realm: registration off, re-applied by
      `provision-dev-users.sh`.
    - Security review by a sub-agent: no High/Medium; four Lows fixed (comment overstated the role switch vs injected SQL; guard against
      access outside the session; no UPDATE grant on accounts — an owner could otherwise rewrite issuer/subject and capture someone's first
      sign-in; CHECK on empty identity + `nullif` in the policy). Local `personal` schema dropped and re-migrated (only e2e accounts).
    - Verified: .NET Domain 344, Application 157, Architecture 8, Integration 265 (RLS on Testcontainers: no caller → no rows, other owner
      invisible, cross-owner insert/update refused, concurrent first sign-in → one account, settings leave the pooled connection); coverage
      gate passed (Critical 100 %); Stryker 100 %; oasdiff no breaking change; Vitest 189; Playwright + axe full suite 54 passed, 5 skipped
      (twice); account + admin journeys 15/15 in four of five runs (one unreproduced failure; a URL-state flake once in an earlier full run →
      BACKLOG).
32. 2026-12-06 — **Slice 3.2 trails, maps, share link (FR-091, FR-070, NFR-06, D-38, D-41; ADR 0004 amendment).**
    - Domain `MapRules.cs`: rule `trail-session-v1` (a 30-minute gap, 500 steps or keeping the trail ends it; the same artist twice in a row is one step),
      `trail-retention-v1` (90 days), map validation (name 1–100, description ≤ 1,000, ≤ 200 distinct artists, no control or text-direction
      characters), `ShareToken` (16 random bytes, base64url, 22 characters).
    - Infrastructure: migrations `TrailsAndMaps` + `KeptTrailFollowsMap` (`trail`, `trail_step`, `map`, `map_node`; forced RLS; child rows keyed
      by `(id, owner_id)`; extra `PersonalSession` modes: share viewer (`app.share_token`, one map read-only) and trail retention (expired unkept
      trails only)); `PostgresPersonalMapStore` (advisory lock per user for steps, version check on update).
    - API: `/me/trail/steps`, `/me/trails`, `/me/trails/{id}/keep`, `/me/maps` CRUD, `/me/maps/{id}/share` on/off; anonymous
      `GET /shared/maps/{token}` (no-store, noindex, no-referrer, own rate-limit window of 60/min); `TrailRetentionWorker` runs daily. Map view =
      the catalogue relations among the map's artists (≤ 500, 20,000-row read budget, `relationsComplete`).
    - Web: `TrailRecorder` (browser posts one step per artist/lens/year after load), "Add to map" on the artist page, `/[locale]/me/maps`
      (maps, recent trails, keep as map), `/[locale]/map/[id]` (sky with `map-layout-v1`, lists, rename, remove artist, share/revoke, delete),
      `/[locale]/shared/[token]` (read-only), "My maps" in the account menu; en/nl.
    - Security review by a sub-agent: share token in traces (Medium) → redacted in API and web spans; deleting a kept map could let retention
      remove its trail later → the trail is deleted with the map; anonymous shared reads → tighter rate limit; control/bidi characters → refused
      in the domain; trail list capped at 50 artists per trail. Per-user step cap and a shared-view cache → BACKLOG.
    - Found: the unreproduced account/admin e2e failure of 3.1 was two "Sign out" buttons (header + admin page) once the account menu had
      loaded; the demo spec read the layout hash before the sky caught up with a client-side year change. Both tests fixed.
    - Verified: .NET Domain 381, Application 191, Architecture 8, Integration 288; coverage gate passed (Critical 100 %); Stryker 100 %;
      oasdiff no breaking change; Vitest 209; Playwright + axe full suite 57 passed, 5 skipped (three runs after the fixes); no pending model
      changes; local DB migrated.
33. 2026-12-06 — **Slice 3.3 notes (FR-092).**
    - Domain `NoteRules.cs`: rule `note-v1` (artist / release group / relation, text required, ≤ 10,000 characters, 50 versions kept) and
      `PersonalText` (shared with map names: no control, text-direction or invisible format characters; ZWJ/ZWNJ and soft hyphen allowed).
    - Application `PersonalNoteService` (catalogue existence via the new `ICatalogLookup`, owner-access-v1 on what the store returns);
      map views carry the owner's artist notes. Infrastructure: migration `Notes` (`note`, `note_version`, forced RLS, policy
      `note_shared_read`: a share viewer reads only the map owner's artist notes on that map's artists, never history), `PostgresPersonalNoteStore`
      (insert `ON CONFLICT DO NOTHING` → 409, compare-and-set on version, history pruned in the same transaction).
    - API `GET/PUT/DELETE /me/notes/{kind}/{target}` (`DELETE ?version=`), `GET …/history`; `notes` on map and shared-map responses
      (additive; oasdiff no breaking change).
    - Web: `NoteEditor` (disclosure, Markdown with sanitised preview, versions, delete with confirmation) on the artist page, per release
      group in the discography and per route step; `NoteMarkdown` (react-markdown 10.1.0, no raw HTML, element allow-list, safe links only);
      BFF `/api/me/notes/[kind]/[target]`; notes on the map and shared-map pages; `useAccount` (one account request per page); en/nl.
      fast-check 4.11.0 property test for the sanitiser (Vitest now also runs `.test.tsx`).
    - Security review by a sub-agent: no High/Medium; three Lows fixed (share hint now names the notes, history capped at 50 versions,
      invisible format characters refused); a per-user note cap and an editor badge → BACKLOG.
    - Verified: .NET Domain 412, Application 206, Architecture 8, Integration 300; coverage gate passed (Critical 100 %); Stryker 100 %;
      Vitest 232; Playwright + axe full suite 59 passed (three runs); no pending model changes; local DB migrated.
34. 2026-12-06 — **Slice 3.4 personal links, tags, favourites (FR-093, FR-094).**
    - Domain `MarkRules.cs`: `personal-link-v1` (two different artists, label 1–60, ≤ 1,000 per user, undirected: canonical pair order by the
      ids' text) and `tag-v1` (1–40 letters/digits/space/-/_//, case-insensitive key, 20 per artist, 200 tags, 5,000 tagged artists,
      1,000 favourites; unused tags removed). Artists only in Phase 3 (Claude; links to release groups/relations → BACKLOG).
    - Application `PersonalMarkService`; map views carry links (also shared) and marks (owner only). Infrastructure: migration
      `LinksTagsFavourites` (`personal_link`, `tag`, `artist_tag`, `favourite`; forced RLS; `personal_link_shared_read` needs both ends on the
      shared map), `PostgresPersonalMarkStore` (per-user advisory lock before every bound). Architecture rules 4b/4c: the personal and
      catalog adapters never reference each other.
    - API: `/me/links` (GET ?artist=, POST, PUT/DELETE `{linkId}`; was a 501 placeholder, oasdiff ignore added), `/me/artists/{mbid}/marks`
      (GET/PUT), `/me/tags`; `personalLinks`, `favourites`, `tags` on map responses, `personalLinks` (no ids) on shared maps.
    - Web: "Yours" (favourite + tags) and "Your links" (typeahead picker via the new `SearchBox.onChoose`, rename, delete) on the artist page;
      personal links drawn dotted in aurora pink (`personal` edge style) as an overlay that is not part of the layout (NFR-02); map page lists
      links, favourites and tags and filters the list (`?only=favourites`, `?tag=`); shared map shows the links only; BFF helper `lib/me-bff.ts`.
    - e2e: two hydration races fixed (gate demo typed before hydration; Phase 2 demo moved the slider before hydration) by waiting for the
      account menu to leave "loading"; nested tag chips made `li` counts ambiguous (`:scope > li`).
    - Security review by a sub-agent: no High/Medium; two Lows fixed (tagged-artist bound; links cleared from the sky when signed out); the
      missing-`Sec-Fetch-Site` hardening → BACKLOG. CI on `phase-3` through slice 3.3 green (run 47640323879).
    - Verified: .NET Domain 427, Application 225, Architecture 10, Integration 308; coverage gate passed (Critical 100 %); Stryker 100 % (one
      equivalent mutant ignored with its reason); Vitest 237; Playwright + axe full suite 61 passed (five runs after the fixes); no pending
      model changes; local DB migrated.
35. 2026-12-06 — **Slice 3.5 Obsidian export (FR-096, NFR-02).**
    - Domain `ObsidianVault` = rule `obsidian-export-v1`: index note + one note per artist `{slug}--{short-mbid}.md` (NFKD/ASCII slug ≤ 60;
      on a stem collision both get the full MBID), YAML frontmatter (always double-quoted; `exported_at` omittable), the owner's note between
      `<!-- sonstellation:note -->` markers, facts and relations with attribution through `LicensePolicy` (channel ObsidianExport: no Last.fm;
      no genres in commercial mode), relations as `[[wikilinks]]` grouped by type, personal links apart. Golden files + `SONSTELLATION_UPDATE_GOLDEN=1`.
    - Application `VaultArchive` (deterministic ZIP: order, fixed 1980 entry time, UTF-8 no BOM; Critical tier) and
      `PersonalMapService.ExportObsidianAsync` (owner-access-v1 via the map view). API `POST /me/maps/{id}/export/obsidian?locale&exportedAt`
      live (was 501; contract additive); `Site__PublicUrl` (required outside Development; compose + `.env.example`).
    - Web: "Obsidian vault" section on the map page — plain form post to the BFF (auth and a 4 KB body cap first, slug-only file name,
      303 back with a message on failure); en/nl. e2e `vault.spec.ts` unzips the download (small reader on `node:zlib`) and checks names,
      frontmatter, note, every wikilink, byte-identical reproducible export and the Dutch links; artists Deep Purple + Ian Gillan so no other
      personal spec touches the same note.
    - Security review by a sub-agent: no High/Medium; Lows fixed (HTML/`%` in catalogue text neutralised, marker text in notes defused, BFF
      reads the body only after auth and a size cap, `Site__PublicUrl` required outside Development).
    - Phase 2 demo: the year-slider URL checks get 15 s — the App Router writes the URL when the server render commits, which under the
      full parallel suite sometimes took longer than 5 s (not reproducible alone: 8/8).
    - Verified: .NET Domain 464, Application 229, Architecture 10, Integration 308; coverage gate passed (Critical 100 %); Stryker 100 %
      (one equivalent mutant ignored with its reason); oasdiff no breaking change; Vitest 240; Playwright + axe full suite 62 passed (three
      runs); no pending model changes.
36. 2026-12-06 — **Slice 3.6 GDPR export and delete (NFR-06, D-42).**
    - D-42 (user): the Keycloak user is removed **by hand** by an admin; the API has no Keycloak admin rights.
    - Application `PersonalDataService`: export = ZIP (`README.md`, `tables/{table}.json` for **every** personal table read generically from
      `information_schema` under the owner's RLS, `notes/{kind}--{id}.md`, `ai-usage.json`); delete = the account row (everything cascades),
      then the queue entry `admin.account_deletion` (migration `AccountDeletionQueue`; local DB migrated). Repeatable, never creates an account.
    - Admin: `GET/DELETE /admin/account-deletions` (audit `account_deletion_handled`, names no user). Resolving also deletes an account the
      person started again meanwhile and only then renames their AI usage bucket to `deleted` (counts toward the cap, quota not resettable).
    - API `POST /me/export` (no-store ZIP) and `DELETE /me` live (were 501). Web: `/[locale]/me/account` ("Your data" in the account menu;
      download, delete with a required confirmation box), BFF routes `/api/me/export` and `/api/me/delete` (same origin, 4 KB cap, then the
      RP-initiated sign-out now shared in `lib/auth/sign-out.ts`), `/[locale]/goodbye`, admin section "Deleted accounts to remove in
      Keycloak"; en/nl. `docs/privacy/processing-register.md` added.
    - e2e `data.spec.ts` uses its own Keycloak user `e2e-leaver@example.invalid` (password = `E2E_USER_PASSWORD`; added to
      `provision-dev-users.sh`) because it deletes that account every run; the ZIP reader moved to `e2e/zip.ts`.
    - Security review by a sub-agent: no High. Medium: a re-created account after deletion would survive, and deleting reset the daily AI
      quota → fixed by the clean-up on resolve. Lows: data deleted before queueing with no cancellation after the first write; late usage
      rows caught on resolve; the README warns about live share tokens; admin names in the audit kept and registered. Export rate limit,
      admin pseudonymisation and a sign-in block while queued → BACKLOG.
    - Verified: .NET Domain 464, Application 242, Architecture 10, Integration 310 (export holds every personal table; delete leaves no row
      in any of them; resolve clean-up); coverage gate passed; Stryker 100 %; oasdiff no breaking change; Vitest 241; Playwright + axe full
      suite 64 passed, 5 skipped (twice); no pending model changes for either context.
37. 2026-12-06 — **Slice 3.7 natural-language questions (FR-080, AI-04, AI-06, NFR-08; ADR 0007 amendment 3.7).**
    - Domain `Query/`: `QueryReader` = rule `query-schema-v1` (strict reader of `contracts/query-schema.json`, paths in errors, at most 20),
      `QueryRules` = `query-validate-v1` (relation depth ≤ 3, ≤ 16 predicates, known values, `label` refused), `QueryWriter` (canonical
      JSON); both Critical, Stryker 100 %, parity test with the JSON schema.
    - Infrastructure: `QuerySql` = `query-execute-v1` (parameterised EXISTS per relation, `strpos` for contains), `PostgresQueryExecutor`
      (read-only, 3 s, no parallel workers, cap 50 + 1, at most 4 at once → `busy`); parity-tested against a reference evaluator on
      Testcontainers (36 queries × 4 orders).
    - Application: `QueryService` (ledger kind `query`, quota `QueriesPerUserPerDay`, `ModelCallSettlement` extracted from `PathNarrator`),
      prompt `nl-query-v1`; the model's schema had to be unrolled to one relation level ("compiled grammar is too large" beyond that).
    - API `POST /api/v1/query` live (was 501): question or edited query, outcome found / cannot_express / invalid / timed_out, 429/503 with a
      code; own rate-limit window `RateLimiting__QueryPermitPerMinutePerIp` (20; raise it for local e2e), 16 KB body limit.
    - Evals `evals/query` (16 scenarios incl. 3 injections), runner `query-check` / `query-record`, CI step. Live: Haiku 5.5 16/16 → stays.
    - Web: `/[locale]/ask` (examples, chips with editable values and remove, free re-run, `?query=` shareable, refusals explained), BFF
      `/api/query` (same origin, 8 KB, shape check), `lib/auth/bearer.ts` shared with narration, link on the landing page; en/nl.
    - Security review by a sub-agent: H1 (edited queries could hold the database) and M1 (body size, error amplification) fixed as above;
      L1 lone surrogate → error not 500; L2 docs corrected (query values do reach the visitor, the model's reason never); L3 anonymous
      budget drain → BACKLOG. **Incident:** a heredoc edit script emptied the untracked `QueryReader.cs`; restored from the session
      transcript and verified (tests, Stryker). Lesson: edit untracked files with the Edit tool, not heredoc scripts with backslashes.
    - `gate-demo` hop check gets 15 s (server render under the full parallel suite, as the Phase 2 demo in 3.5).
    - Verified: .NET Domain 569, Application 258, Architecture 10, Integration 360; coverage gate passed (Critical 100 %); Stryker 100 %;
      oasdiff no breaking change (pre-live `/query` changes ignored); eval checks exit 0; Vitest 248; Playwright + axe 69 passed, 5 skipped
      (twice); no pending model changes.
38. 2026-12-06 — **Slice 3.8 AI consent (FR-111, ADR 0011 amendment 3.8).**
    - Domain `ConsentRules.cs`: rule `personal-data-consent-v1` (`MayIncludePersonalData`: signed in, own content, active consent per scope
      `notes` / `personalLinks`, `providerDpaConfirmed`; MC/DC, Stryker 100 %). `AdminSettings.ProviderDpaConfirmed` (audited; cleared when the
      provider or base URL changes; missing = false).
    - Application: `PersonalNarrationSource` (Critical tier; reads nothing without the rule), `PersonalConsentService`; `PathNarrator` builds
      the bundle with `yourNotes` / `yourLinks` (note cut at 2,000 characters), prompt `narration-personal-v1`, key kind `path-personal` with
      the input hash, stored only in the owner's store; start event `personalDataIncluded` (contract additive).
    - Infrastructure: migration `AiConsent` (`personal.ai_consent` one row per grant, `revoked_at` stamped once by trigger, no DELETE for the
      personal role; `personal.narration` with consent ids; forced RLS); a withdrawal or any note/link change deletes the owner's personal
      narrations in the same transaction. Local DB migrated (the review's grant/trigger SQL applied by hand, as in the migration).
    - API `GET /me/consents`, `PUT|DELETE /me/consents/{scope}`. Web `/[locale]/me/ai` ("AI and your notes": what is sent, provider, retention,
      withdrawal, third parties; form posts to BFF `/api/me/consents`), badge and link in the narration panel, link on "Your data", admin
      checkbox; en/nl. `docs/privacy/processing-register.md` §6 added.
    - Security review by a sub-agent: no High; M1 docs (register, ADR amendment) done; Lows fixed (save under the withdrawal lock, consent
      record immutable, narrations forgotten on note/link changes, no input hash of a personal bundle in logs); live evals with notes → BACKLOG.
    - Verified: .NET Domain 577, Application 271, Architecture 10, Integration 370 (consent store, RLS/grants/trigger, end-to-end personal
      narration over SSE incl. other listener and withdrawal); coverage gate passed (Critical 100 %); Stryker 100 %; oasdiff no breaking change;
      eval check exit 0; Vitest 256; Playwright + axe full suite 71 passed, 5 skipped (five runs; `marks.spec` journey gets 60 s — it took
      25–35 s under the full parallel suite); no pending model changes.
39. 2026-12-06 — **Slice 3.9 playlist builder (FR-095, D-43; Spotify export → BACKLOG).**
    - **D-43 (user):** Spotify's 2026 development-mode rules (5 users, owner needs Premium, artist top tracks removed, extended quota only for
      organisations ≥ 250 k MAU) made the export a poor fit; the user chose the playlist builder only. D-37 revised; plan and BACKLOG updated.
    - Domain `PlaylistRules.cs` = rule `playlist-v1`: per service in D-05 order the map's artists in map order, an entry only for a link of
      the exact artist-page shape (as the embeds), URL rebuilt from the parsed id on the canonical host; `missing` lists the rest.
    - Port `IArtistLinks` (one `ANY(@ids)` read, streaming kinds only), `PlaylistService` (map through `GetMapAsync`, owner-access-v1);
      API `GET /me/maps/{id}/playlist` (contract additive). Web: "Listen along" section on the map page — links in a new tab, no player,
      never one queue (RK-18), `safePlaylistUrl` re-checks host and scheme; en/nl. Not on the shared view (Claude).
    - Coverage on the full dump, top 10 k artists with a link of that kind: Spotify 88.5 %, Deezer 79.8 %, YouTube 55.4 %.
    - Security review by a sub-agent: no High/Medium; Lows fixed (`\z` anchors, only streaming kinds read, unknown kind/source skipped,
      "links from MusicBrainz" in the intro); the double map read per page view → BACKLOG.
    - Verified: .NET Domain 590, Application 272, Architecture 10, Integration 371; coverage gate passed; Stryker 100 % (PlaylistRules);
      oasdiff no breaking change; Vitest 259; Playwright + axe full suite 72 passed, 5 skipped (three runs); no migrations.
40. 2026-12-06 — **Slice 3.10 vault re-import (FR-097, D-39).**
    - Export rule **`obsidian-export-v2`**: `note_version` and `note_id` in a note's frontmatter (text, version and identity from one read,
      `IPersonalNoteStore.GetArtistNoteRecordsAsync`); golden files updated.
    - Domain `VaultImport` = rule `vault-import-v1` (Critical): a file is matched by its frontmatter `mbid`, never its name; only the text
      between the note markers is read; three-way `Decide` in the exported form — unchanged / apply (only when the very exported note, identity
      and version, is still current) / conflict. An emptied note deletes; a pruned version, a deleted or re-created note, or a vault from
      before v2 is a conflict.
    - Application: `VaultArchive.Read` (8 MB upload, 1,000 entries, 256 KB per file, 32 MB counted while unpacking, unsafe paths incl.
      text-direction characters reported, strict UTF-8; nothing written out), `VaultImportService` (≤ 250 notes, note-v1 checked before the
      decision, compare-and-set on the version read; a lost race is a conflict). API `POST /me/vault/import` (multipart `vault`, contract
      additive), own rate-limit window per signed-in user (5/min) and at most 2 imports at once per instance (429 `busy`); `UseRateLimiter`
      now runs after `UseAuthentication`.
    - Web: "Bring notes back from Obsidian" on the map page (Claude: not tied to the map — notes are per artist, nothing is added to a map);
      BFF `/api/me/vault/import` (raw ZIP body, capped, forwarded as multipart); report with applied, conflicts (both texts, "keep the vault's
      version" = an ordinary note save against the version shown, so a third change is refused) and skipped files; en/nl. e2e
      `vault-import.spec.ts` builds the edited ZIP with a small writer in `e2e/zip.ts` (Black Sabbath + Ozzy Osbourne, used by no other spec).
    - Security review by a sub-agent: no High. M1 (small upload → huge report and memory) and M2 (a note deleted and written again restarts at
      version 1 and could be overwritten) fixed as above; Lows fixed (archive errors → `notAZip`, bidi/invisible characters in paths, report
      keyed by position, upload length checked first and read once); central-directory pre-check and a cross-instance limit → BACKLOG.
    - Verified: .NET Domain 628, Application 298, Architecture 10, Integration 375; coverage gate passed (Critical 100 %); Stryker 100 %
      (VaultImport, ObsidianVault); oasdiff no breaking change; Vitest 270; Playwright + axe full suite 74 passed, 5 skipped; vault specs twice
      in a row (sequential); no migrations.
41. 2026-12-06 — **Slice 3.11 verification + ⛔ Phase 3 gate report** `docs/reports/phase-3-gate.md` (G3-1..G3-4; Phase 4 proposal "ready for
    a public demo", 4.1–4.7).
    - `e2e/phase-3-demo.spec.ts`: notes on Ronnie James Dio and Rainbow, a personal link Elf ↔ Dio, a map of the four; the exported vault's
      wikilinks all resolve; read-only share shows notes and link; an Obsidian edit comes back via the re-import. `PHASE3_VAULT_OUT` keeps the
      vault (unpacked in `artifacts/phase-3-demo-vault/`, git-ignored, for the user's Obsidian check), `PHASE3_TIMINGS_OUT` the timings.
    - Measured: k6 search p95 80 ms, neighbourhood 23, filtered 24, artist 15, surprise 361, paths 210 (0 errors); personal endpoints through
      the web tier p95 11–30 ms.
    - **e2e flakes found and fixed** (the demo made the suite heavier): `vault*.spec` navigated before the add-to-map request was answered;
      the time-slider journeys moved the slider before hydration (now wait for the account menu); `notes`, `data`, `maps` journeys get 60 s.
      Full suite then five runs in a row green (75 passed, 5 opt-in skipped). The local e2e user has ~40 maps left by aborted runs.
    - **CI had not run since slice 3.3** (the workflow runs on PRs and `main`; `phase-3` had no draft PR). Run 47668348995 on `1d3ca49` was
      red: `ObsidianVaultTests` (golden files) and `QueryTests` (schema parity) located files through `CallerFilePath`, which is `/_/…` under
      `ContinuousIntegrationBuild`; the Critical mutation score fell to 91.3 % with them. Both now walk up to `global.json` (as
      `ArtistSearchTests`). Locally with `CI=true`: Domain 628/628, Stryker whole Critical scope 100 %. Never use `CallerFilePath` for paths.
    - Verified: .NET 1,311 (628 + 298 + 10 + 375), coverage gate passed, Vitest 270, evals `check` and `query-check` exit 0; CI run
      47668979858 on `a766ecd` green.
42. 2026-12-06 — Phase 3 gate answered by the user: approved (D-44), Obsidian check passed, Phase 4 = ready for a public demo (D-45), merge
    via PR and a draft PR per phase branch from now on (D-46).
43. 2026-12-06 — PR #11 merged (`edf6bd1`), `phase-3` deleted, branch `phase-4`. The user opened the app and found the UI far from the design
    (stacked artist page instead of the side panel, landing without sky): **D-47**, Phase 4.0 design fidelity first. `e2e/design-gap.spec.ts`
    (`DESIGN_GAP=1`) photographs every design screen into `artifacts/design-gap/`; gap list `docs/design/gap-2026-12-06.md`.
44. 2026-12-06 — **Slice 4.0a artist page: side panel + sky (D-47, design 02/03).**
    - `ArtistPanel` (client): right-hand glass panel from `lg` (480 px) over a full-height sky, tabs Listen · About · Facts · Line-up ·
      Discography · Links (WAI-ARIA tabs, `?tab=` via `history.replaceState`, every tab server-rendered), close/open; below `lg` an ordinary
      block under the sky. `ArtistSections`: About, **Facts** with a source chip per fact (from the API's attributions) and a prominence bar,
      Sources, external links. Surprise me moved to the header; filters under the title; breadcrumbs and time slider at the bottom of the sky.
    - Sky: port `setViewInset(right)` (camera view offset, so the centre sits left of the panel; `PANEL_TOGGLED` re-centres when closed);
      **`sky-layout-v2`**: ForceAtlas2 gives only the angle, the ring radius comes from the relation type (members inner); larger centre
      sun with a wide glow (sprite windowed so no square shows); edges between neighbours at 14 % instead of 30 %. Thick rays → BACKLOG.
    - e2e: `openPanelTab` fixture; discography, listen, line-up and personal-link journeys open their tab. **`.env` sets
      `SONSTELLATION_API_URL=` empty, which beats the Playwright default** — export `SONSTELLATION_API_URL=http://127.0.0.1:8080` before e2e.
    - Verified: Vitest 274; Playwright + axe 75 passed, 8 skipped (opt-in); screenshot next to design 02/03 (`artifacts/design-gap/`).
45. 2026-12-06 — **Slice 4.0b landing (D-47, design 01).** `LandingSky`: a 2D canvas (not WebGL, started when idle so the title stays the
    LCP) with seeded twinkling dust, faint constellation lines and twelve named stars of well-known artists (`lib/landing-stars.ts`, real
    MBIDs; names are links out of the tab order), pointer parallax, one still frame under reduced motion. *Surprise me* inside the hero
    search (`SearchBox.trailing`; random named start chosen at the click), "Try" chips (King's X, Bo Diddley → QOTSA, Björk), header links
    How it works / Sources (`SiteHeader.links`) to two new sections, Discogs in the footer; en/nl. Not done: the artist/connection counts in
    the footer (need a new API read) — question for 4.0g. Filter panel on the artist page widened to 560 px.
    - e2e `landing.spec.ts`; URL and vault-import checks get 15 s under the full suite, and the vault upload waits for hydration.
    - Verified: Vitest 274; Playwright + axe 77 passed, 8 skipped, twice in a row; screenshot next to design 01.
46. 2026-12-06 — **Slice 4.0c path page (D-47, design 04).** Pickers in the header; the route fills the screen under it; travel-via chips,
    title and summary over the sky top left; a right-hand panel (same inset as the artist panel) holds the narration and the sourced steps
    with notes; a step strip along the bottom. Renderer: edge style **`route`** (gold core line + a wide gold band + photons) and soft bands
    under the centre's rays on the artist page (ribbons got a per-band tint/width; the aurora keeps its shimmer) — this closes the "thick
    rays" BACKLOG item of 4.0a. **`path-layout-v2`**: narrower (span 1.6) and on a baseline at −0.2, so the route stays clear of the title.
    Not done: the "other routes" card (the API only counts alternatives) and numbered badges in the sky (BACKLOG).
    - Verified: Vitest 274; Playwright + axe 77 passed; screenshot next to design 04.
47. 2026-12-06 — **Slice 4.0d time panel (D-47, design 05).** `TimeSlider` is now the time panel at the bottom of the sky: *Play through
    time* (one year per 1.2 s after the previous render, stops at the last year; `nextPlayYear`), the year large, the joins/leaves caption,
    event dots per year with a line-up change (`lineupEvents`; green joins, rose leaves, gold both; pointer shortcut out of the tab order —
    caption and Line-up table carry the same), and with a year chosen the server-rendered `LineupStrip`. Sky: `SkyNode.mark` +
    `withLineupMarks` ring the members who join or leave, with the word (renderer overlay; not part of the layout, NFR-02). Captions use
    ICU plurals ("… join", "… komen erbij").
    - Found: the panel's text runs together in `textContent` ("joinAll years"), so assert on `time-caption`, not on the panel.
    - Verified: Vitest 278; Playwright + axe 78 passed (three runs in a row); screenshot next to design 05.
48. 2026-12-06 — **Slice 4.0e mobile (D-47, design 07).** Phones now get the sky too (Claude's choice, to match the design; slice 1.7 had
    left it out): tier `reduced` (no spikes, no photons; `static` under reduced motion), sky 52 svh with a fade, title centred under it,
    the focus card right below the title. The card steers the sky's focus ring through the window event `SKY_FOCUS` (remembered, so a
    renderer that starts later still rings it). `ArtistPanel` below `md` is a bottom sheet (`data-sheet`): only the handle and tabs until a
    tab or the handle opens it (≤ 85 svh), Escape closes it. Mobile breadcrumbs at the top of the sky. Not done: the one-row header (4.0g).
    - Found: the page scrolled sideways on phones (scrollWidth 645 at 390): the relations table's `sr-only` spans are `absolute` and escaped
      the unpositioned `overflow-x-auto` wrapper — wrapper now `relative`; the mobile spec asserts no sideways scrolling.
    - Verified: Vitest 278; Playwright + axe 79 passed (twice); screenshot next to design 07 at 390×844.
49. 2026-12-06 — **Slice 4.0f map page (D-47, design 08).** Header: "Your maps › name", private/shared chip, *Export to Obsidian* (the same
    form post as the vault section). From `lg` the sky fills the screen between a left card (your maps, current one marked; legend with
    counts of sourced connections, your links, notes) and a right panel (444 px; `MapContents` stacked); the trail kept as this map runs
    along the bottom (`/me/trails`, `keptMapId`). Map tools (rename, share, vault, playlist) below. Port: `setViewInset(right, left)`, so a
    map is centred between both panels. Maps list and trails are extras: if they fail, the page works without them. Replay trail → BACKLOG.
    - Found: on desktop the hidden mobile focus card still sent `SKY_FOCUS`, which could pre-empt the keyboard's first focus (explore spec);
      the sky now honours it only on phones. The map page re-render after share/revoke takes longer (four reads) → 15 s in `maps.spec`.
    - The dev overlay's "1 Issue" was a hydration warning for `caret-color: transparent`, which Playwright injects when it takes a
      screenshot — not an app bug.
    - Verified: Vitest 279; Playwright + axe 79 passed (three runs in a row); screenshot next to design 08.
50. 2026-12-06 — **CI red since slice 4.0a, found at 4.0g:** `git add -A` had committed the Playwright MCP folder `.playwright-mcp/` (page
    snapshots, console logs, screenshots of the local app, never signed in; checked: no personal data, gitleaks clean) and Prettier failed on
    its YAML. Untracked and git-ignored; history left as is (nothing sensitive, public repo). Lesson: after each push check `gh pr checks`,
    not only local tests; `npm run format:check` from the repo root is what CI runs.
51. 2026-12-06 — **Slices 4.0h–4.0k in three parallel lanes (D-48; the user asked for several agents).** Worktrees `MusicBrain-wt/lane-a|b|c`,
    merged `--no-ff` into `phase-4` (B, C, A); then an independent + security review of the merged diff.
    - 4.0h list view (06): modal `<dialog>` over the sky at `?view=list` (header icon or `L`), mini map, "Show" chips, key legend, gold focus
      ring; the table stays at `#connections` without JavaScript. 4.0i: one-row phone header with lens and menu popovers (`<details>`).
    - 4.0j: `GET /api/v1/catalog/stats` (every `catalog.relation` row = 13,507,047 connections, 3,058,617 artists on the full dump; counted
      once per data version, ~2.2 s cold, then ms) and the landing footer counts en/nl. No Privacy link (no page yet).
    - 4.0k: `alternatives` on `GET /paths` (`path-alternatives-v1`, Domain `PathAlternatives`, Critical tier + Stryker), `?route=N`, the
      "other routes" card, narration on route 1 only; **`path-layout-v3`** (zigzag 0.18, baseline −0.02) keeps the start clear of the card.
      k6-style 50 pairs: p95 first call 215 ms, warm 117 ms (unchanged main routes, path ids and counts).
    - Integration (Claude): `route-label-v1` names a route by the artist that sets it apart, plus the relation where routes over the same
      artists differ (Discogs producer/performer twins); `?route=N` beyond the answer redirects to the canonical URL.
    - Review fixes: the stats count is shared and no longer runs on the request's token (aborted requests restarted the full scan); ETags
      include the API build's module version id (a deploy that changes a response shape never revalidates an old body); `L` ignores held
      keys and ARIA text fields and closes open header popovers; the dialog's native `close` keeps state, URL and focus in step.
      `PathFinder` 500 when an import swaps data mid-request and the doubled connections payload on the artist page → BACKLOG.
    - e2e under the heavier suite: signed-in waits get 15 s; the vault import reloads the map page after the export download (the page
      sometimes never hydrated after the form-post download under load).
    - The running API locks `bin/Release`: stop it before `dotnet build`, restart after.
    - User request (2026-12-06): adopt FabricSuite SQL patterns for speed. Research found GeoFabric's version-keyed cache with single-flight,
      a dedicated size-limited cache and one-round-trip reads; slice **4.0l** runs in lane `lane-perf` (see the plan).
52. 2026-12-06 — **Slices 4.0l backend speed and 4.0m external links (user requests), two more lanes merged into `phase-4`.**
    - 4.0l (`docs/reports/perf-4.0l.md`): `CatalogDataVersion` (5 s, single-flight), artist detail in one batch, neighbourhood node set once
      (old SQL kept in the tests as an oracle; full responses compared), search and `PersonalSession` round trips trimmed (`set_config('role',
      …, true)` = `SET LOCAL ROLE`), `ResultCache` in the Api (64 MB, 10 min sliding, single-flight; never personal, narration, query,
      search, 404 or `budget_exceeded`; `Caching__Enabled`, `Caching__SizeLimitMegabytes`); Postgres `jit=off`, `random_page_cost=1.1`,
      `effective_cache_size=4GB`, `work_mem=16MB` in compose. Cache off: artist p95 19.6 → 11.4 ms, neighbourhood 29.5 → 23.4; cache on:
      artist 4.9, neighbourhood 7.1, repeated paths 1.7. The Postgres settings gave little (kept). Measure old code from a worktree under
      the same conditions — the first baseline, taken while lanes built, was ~2× too high. A cached k6 run needs the rate limit at 10^8/min.
    - 4.0m: `ExternalLink` / `ExternalAnchor` (`target="_blank"`, `rel="noopener noreferrer"`, hidden "(opens in a new tab)", G201) on every
      link to another website (sources, licences, MusicBrainz, listen links, external-link chips, note Markdown; mailto stays); e2e guard
      `external-links.spec.ts` over landing, artist tabs and path page, incl. a popup click without `window.opener`.
    - Verified: .NET Domain 636, Application 319, Architecture 10, Integration 409; Vitest 328; Playwright + axe 93 passed twice in a row.
53. 2026-12-06 — Phase 4.0 approved by the user after the last side-by-side check. Next: 4.1 worker and job
    queue (ADR 0018) in lane `lane-worker`, with 4.5 help system in parallel in lane `lane-help` (frontend only; the setup, update and
    maintenance guides follow once 4.2–4.4 exist).
54. 2026-12-07 — **Slices 4.1 worker + job queue and 4.5 help (part 1), two lanes merged into `phase-4`** (handed over to Claude up to 4.6, with the
    rule: never the choice that is merely easier to build).
    - 4.1 (ADR 0018): schema `ops` (job, job_log, installation; own EF context), rules `job-state-v1`, `job-chain-v1`, `disk-check-v2`,
      `checksum-file-v1`, `installation-v1`, `delete-guard-v1` (Critical, Stryker 100 %); lease on the database clock plus a session advisory
      lock per running job; download with allow-list, manual redirects, range resume, SHA-256; MusicBrainz extraction (SharpZipLib 1.4.2,
      MIT); compose `worker` service under `profiles: [worker]`. Independent review: 4 Medium (heartbeat died on one DB error, mass delete
      from a short dump, disk check blind under Docker Desktop, no clean-up) + 8 Low — all fixed test-first.
    - After the merge: the automated security review found `delete-guard-v1` compared one source's deletes with the whole relation table
      (with 12 M Discogs credits MusicBrainz could lose all its relations unguarded) → counted per source. Migrating the local DB found
      every `Ingest` command but `worker` failing DI validation (payload protector without key ring) → it now lives with the key ring;
      composition tests build both graphs. Local DB migrated (`ops` schema; installation still `not_started` until 4.2 adopts it).
    - 4.5 part 1: `/help` (How-to with screenshots, 11 guides, account, administration, architecture SVGs, glossary from
      `docs/Terminology.md` + new `Terminology.nl.md`, release notes from `release.md`/`release.nl.md`, search, print), own small Markdown
      parser (no new dependency). Review: help screenshots missing from the Docker image (`public/` not copied) + Lows (link schemes,
      search caps, reserved ids, focus after search) fixed. Dutch wording settled: trail = "spoor", personal link = "eigen link".
    - e2e: at 12 workers the shared `next start` starved (server renders 8–9 s; a filter navigation never committed in 15 s although its
      RSC answered in 0.2 s — trace network timings). Local workers capped at 6 (`PW_WORKERS`); suite 1.8 → 1.4 min.
    - Verified: .NET Domain 735, Application 361, Architecture 10, Integration 483; Vitest 367; Playwright + axe 101 passed twice in a
      row; CI green. Next: 4.2 setup (lane `lane-setup`) and 4.3 + 4.4 (lane `lane-ops`) in parallel.
55. 2026-12-07 — **Slices 4.3 data updates and 4.4 maintenance, lane `lane-ops` merged into `phase-4`** (ADR 0018 "Slices 4.3 and 4.4" and
    "Review of 4.3 and 4.4").
    - 4.3: daily `update-check` from an `ops.schedule` row in the worker loop (rule `update-check-schedule-v1`; **no Quartz**, deviation from
      kit rule 17 — the queue's own transaction and lock already give "once"), `ops.source_status` (a failed check keeps the last good
      answer; one source failing never stops the others), `ops.disk_probe` from the worker; admin endpoints data status, data updates
      (409 while a chain runs, typed 422 with the shortfall), check now; "Source data" card en/nl.
    - 4.4: rule `maintenance-v2` on schema `catalog` only: invalid `_ccnew`/`_ccold` leftovers dropped on every attempt, `VACUUM (ANALYZE)`
      (never FULL), statistics-based bloat estimate (no extension), `REINDEX INDEX CONCURRENTLY` at >= 30 % and >= 64 MiB; "Database" card.
    - Independent review (no High): the delete-guard lift applied to whatever dump came next -> bound to the refused release
      (`large-delete-override-v2`; the dialog names the version); the reindex disk check had no room for WAL -> `reindex-space-v1`
      (2 x index + `max_wal_size` + max(2 GiB, 5 %); no rebuild when the database disk is unknown — the note 27 incident); five Lows fixed.
    - The user's `next dev` on port 3000 died once while lanes ran (cause not proven; lanes now stop only the exact PID on their own port).
    - Journeys that start jobs are opt-in (`OPS_E2E=1`) so they never enqueue real work on the local stack. The daily check only runs while
      the worker runs and only once the installation is `completed` (4.2 adopts the existing one).
    - Verified after the merge: .NET Domain 840, Application 385, Architecture 10, Integration 525; Vitest 391; Playwright + axe 104 passed
      twice in a row; local DB migrated (`UpdatesAndMaintenance`). Coverage gate and Stryker 100 % ran in the lane on the same code.
56. 2026-12-07 — **Slice 4.2 first-run setup, lane `lane-setup` merged into `phase-4`** (ADR 0018 "Slice 4.2" and "Review of 4.2").
    - Setup wizard `/setup` before the app (data download and import with progress, keys explained and skippable, first admin), rules
      `installation-v2`, `job-lane-v1` (data and control lanes), `setup-finish-v1`, `setup-disk-estimate-v1`; `docs/install.md`,
      `infra/setup/new-env.ps1|.sh`, `infra/setup/break-glass`; compose defaults to Production with `COMPOSE_PROFILES=app,worker`.
    - **D-51 refined by Claude (the user still has to confirm):** the worker never holds the master Keycloak admin. A scoped client
      `sonstellation-setup` (`manage-users` only) creates the first admin and then revokes its own right; the worker revokes again at
      every start once the phase is `completed`. Alternative not taken: the bootstrap admin from `.env` as D-51 says.
    - **D-52 stands (localhost only, no setup code).** Rules `setup-access-v3` / `setup-host-v2` / `setup-origin-v2`: loopback bind, no
      declared proxy (hops > 0 closes setup for everyone), no forwarding headers, loopback Host, same origin incl. port. Residual risk: a
      header-less local proxy that rewrites Host, and any local process — a one-time setup code is on the BACKLOG for the user to reconsider.
    - Two independent reviews (code + security). High: `new-env` would have turned an existing developer `.env` into a self-hosted stack
      → it never sets `SONSTELLATION_ENVIRONMENT` / `COMPOSE_PROFILES` in an existing `.env`, keeps a timestamped backup and every line;
      `-Developer` / `--dev` adds only `SONSTELLATION_SETUP_CLIENT_SECRET`. Mediums: permanent lock when revocation succeeded but the job
      failed (`first-admin-run-v1`: account recorded on `ops.installation.admin_created_at` first), any 404 on status cached as completed
      (status always answers 200 with the phase; otherwise a 503 "starting" page), setup unusable under `next dev`.
    - **Start the web tier with `npm run dev` / `npm start`** (`frontend/scripts/next-with-peer.cjs` stamps the peer address); a bare
      `next dev` shows "Setup cannot tell who is asking". The API container's health check is `/health/startup`.
    - After the merge (Claude): `new-env.ps1 -Developer` run on the local `.env` (one key added, a timestamped backup kept,
      nothing else changed); `Ingest migrate` adopted the existing installation as `completed`. A `next dev` whose shell was stopped kept
      answering on port 3000 with no listener in `netstat` — find it by command line (`Win32_Process`) and stop that process tree.
    - Verified after the merge: .NET Domain 1049, Application 466, Architecture 10, Integration 651; Vitest 540; Playwright + axe 104
      passed twice in a row; format, lint, typecheck clean. In the lane: coverage gate, Stryker Critical 100 %, oasdiff no breaking change,
      the setup journey twice on a fresh isolated stack.
57. 2026-12-07 — **Slice 4.5 part 2 (help) and the 4.6 rehearsal: a real clean install on an isolated stack** (compose project
    `sonst-clean`, own ports and volumes; the user's own run of 4.6 is still open — ⛔).
    - 4.5: `e2e/help-screenshots-signed-in.spec.ts` (`HELP_SCREENSHOTS=1`; `E2E_BASE_URL` points it at another installation) photographs
      My maps, a map, Your data, AI and your notes, the settings, and the Source data and Database cards (taken on the rehearsal stack:
      a card without a worker is no example); names and addresses masked. Found: the Source data card said "next check around 1 Jan
      1970" before the first check → "as soon as the worker runs" (`nextCheck`, server-passed `now`). Release notes en/nl name the
      self-hosted install, source data and database.
    - Rehearsal, `docs/install.md` followed literally, real downloads: MusicBrainz 20261205 (8.3 GB) + Discogs (11.4 GB) downloaded,
      imported and maintained in **55 min**; Docker disk peak 119 GB; 3,061,239 artists, 13,501,910 connections; Bo Diddley → QOTSA 2
      steps. Worker killed mid-download (resumed at the same byte) and mid-import (re-run). Setup closed to a non-loopback client, a
      foreign Host and a spoofed `X-Forwarded-For`; after Finish the scoped Keycloak client holds no role. **Not rehearsed:** Wikimedia
      (needs the user's contact address), the keys step with a real key, a cold image build.
    - **A second checkout started with the guide's literal commands is the same Compose project (`sonstellation`) and the same volumes
      as the development stack** — it would take that stack over. `docs/install.md` "A second installation on the same computer":
      `COMPOSE_PROJECT_NAME`, ports, `Site__PublicUrl` and the subnet in that `.env` before the first `up`. A shell that exports
      `POSTGRES_*`, `KEYCLOAK_*`, `AUTH_*` beats `.env` in Compose: start from a clean shell.
    - Fixed (test first where behaviour changed): extraction progress inside an archive member (the bar stood still for 4 min);
      `break-glass.ps1` reported a refusal after success (PowerShell's trailing CRLF reached bash); the API logged every SQL command in
      Production (`appsettings.Production.json`); OTel host ports settable (`OTEL_GRPC_PORT`, `OTEL_HTTP_PORT`).
    - Follow-up (Claude's choices, ADR 0018 "Slice 4.6 follow-up", ADR 0004 amendment): imports report bytes read (`ImportMeter`,
      Discogs sat 9 min without a percentage) and steps are shown in words en/nl (`lib/job-steps.ts`; no percentage → a moving band);
      the download row names its phase (downloading / checking / unpacking; no new job kind, so `job-chain-v1` and the contract stay);
      **decimal units everywhere** (`formatBytes`, `ByteSize.Format`; a binary threshold is shown as what it is); the Playwright
      redirect `localhost:3100` left the realm file — `provision-dev-users.sh` adds it for developers and no longer overwrites other
      addresses (an existing realm keeps its entries until re-imported); site icon; the Docker Desktop disk setting named as Docker
      names it. Unverified: the import meter on the full dumps (fixtures only), the WSL 2 wording of the disk setting.
    - Docker's disk image grew 35 GB and does not shrink by itself (compacting needs Docker and WSL stopped — left to the user).
    - Verified after the merges: .NET Domain 1049, Application 487, Architecture 10, Integration 660; Vitest 566; Playwright + axe 105
      passed twice in a row; format, lint, typecheck, help sources clean; CI green on the rehearsal merge.
58. 2026-12-08 — **The user's own 4.6 run (stopped by the user after MusicBrainz) and D-56, lane `finish-early` merged into `phase-4`.**
    - The user clicked through setup on the isolated stack `sonst-clean` (all three sources, their own Wikimedia contact): MusicBrainz
      download + unpack 21 min, import 4 min, first admin 1 s, no errors, no 403/429. The Wikimedia fetch then ran 34 min with unchanged
      progress fields and one log line. The user's remarks: the Finish step needs visual progress, and Discogs/Wikimedia need not block
      Finish (**D-56**). Discogs, maintenance and everything after Finish were not reached in that run.
    - Rules `setup-finish-v2` (catalogue usable + admin; `missing` codes are now `catalogue` and `admin`) and `data-additions-v1`. "Usable"
      (Claude): every import ends with a stage `analyse` (`VACUUM (ANALYZE)` of the tables it wrote) instead of waiting for the closing
      maintenance job. Nothing is cancelled at Finish; the chain keeps its order and shows on the Source data card.
    - `GET /api/v1/catalog/additions` (source names only, empty before `completed`, never in `ResultCache`) → BFF `/api/additions` →
      `AdditionsNotice` on every page (fixed overlay so nothing shifts, `role="status"`, dismissible per session, admin link);
      only sources never installed count, so updates show no notice. The About tab says texts are still being added.
    - Finish step: job rows in two groups (needed before Finish / goes on in the background). Wikimedia fetch: a step and an "x of n"
      counter per phase in the existing progress fields, a log line per phase. The realm description names no developer port.
    - Found by the journey: the web tier kept "nothing pending" from before Finish for 10 s → it keeps nothing before `completed`.
    - Not verified: the duration of `analyse` and the import meter on the full dumps, Wikimedia in the fixture journey (unit and
      integration tests only). Open (BACKLOG): the other empty states, the notice over the landing tagline on phones.
    - Lanes twice edited files with `sed`/heredoc against the rule and damaged two regexes (repaired with Edit) — keep it in briefs.
    - Never run `npm ci` in the main checkout while `npm run dev` runs: it fails on a locked file and leaves `node_modules` half removed
      (port 3000 then answers 500). Stop the dev server's process tree first.
    - Verified after the merge: .NET Domain 1071, Application 493, Architecture 10, Integration 665; Vitest 597; Playwright + axe 105
      passed twice in a row; format, lint, typecheck clean. In the lane: coverage gate, Stryker 100 % (`SetupRules.cs`), oasdiff no
      breaking change (additive: `/catalog/additions`), the setup journey twice on a fresh isolated stack. No migration.
59. 2026-12-08 — **4.6 gate approved by the user (D-61)** after their own clean install on `sonst-clean` with the D-56 flow: MusicBrainz
    download + unpack 23 min, import incl. `analyse` 4 min 51 s, first admin < 1 s, Finish pressed 6 min after the import while the
    Wikimedia fetch ran (counter moving: 2,000 of 15,016 pages after 10 min; a log line per phase) and Discogs waited; `/api/additions`
    named both sources. New user decisions the same morning: **D-57** AI keys per user (slice 4.7, lane `lane-keys`), **D-58** sign-in
    wall (slice 4.8, lane `lane-wall`), **D-59** Azure within €45 per month (estimate, Bicep and the "waking up" page prepared in lane
    `lane-azure`; nothing deployed), **D-60** rights matrix with three roles and invitations from the app (slice 4.9, after 4.7 and 4.8
    because it touches the same admin code).
60. 2026-12-08 — **Azure within €45 (D-59), lane `lane-azure` merged; ADR 0019 Proposed; nothing deployed, no call to the subscription.**
    - Estimate `docs/azurecosts` (prices retrieved 2026-12-08, Sweden Central, **excl. VAT**): Container Apps at zero + PostgreSQL
      Burstable B2s (version 18, 64 GiB) + Static Web Apps Free = **€41.88** at 60 awake hours a month (the limit is 78 hours); with B1ms
      €28.64; one VM running Compose €40.65 (4 GiB, probably too small) or €66.54 (8 GiB). Incl. 21 % VAT only B1ms fits — **open
      question for the user: is €45 incl. or excl. VAT, and the sleeping variant or the VM**.
    - `infra/bicep`: subscription scope, creates `rg-sonstellation`, a module per concern, one identity with Key Vault Secrets User, no
      VNet, a budget alert at €45; secrets through `readEnvironmentVariable`; the apps only once image parameters exist. Build and lint
      clean; never applied. The owner's steps are in `infra/bicep/README.md`; the ids go in at run time, never into the repository.
    - `hosting/wake`: the static "waking up" page (no build, no third parties, en/nl, strict CSP, noindex); it forwards only to the
      configured app origin plus its own path (no open redirect); 11 unit tests, 9 Playwright + axe checks.
    - **The product cannot be installed there yet** (all on the BACKLOG): setup does not answer behind a cloud ingress (D-52), the
      worker never stops by itself (a job needs a run-once mode), CI publishes no images, PostgreSQL 19 is not offered in Europe, the
      Data Protection certificate is a file path. Unexplained on Learn: a price meter "Environment Management Hour" (€66.54 a month) —
      check the first invoice lines. Cold starts and the import duration on B2s are unmeasured.
61. 2026-12-08 — **Slice 4.8 sign-in wall (D-58), lane `lane-wall` merged into `phase-4`** (ADR 0004 amendment "Sign-in wall").
    - Rule `sign-in-wall-v1`: one pure classifier (`lib/wall.ts`), deny by default, in `proxy.ts` after the setup gate; a page without a
      session → 307 to `/[l]?returnTo=…`, a BFF route → 401 problem+json. Open: help, shared maps, setup, the auth routes, goodbye,
      health, `/api/account` (200 `signedIn:false`), static files; `/_next/image` and `/api/additions` closed. The entry has two faces:
      the sign-in screen (by rewrite; sky and title of design 01, one button, "accounts are by invitation", a help link) or the landing.
    - Session upkeep on every request behind the wall: one refresh per refresh token per process (the realm rotates them).
    - e2e runs signed in: `test` from `e2e/fixtures.ts` with a `role` option, one Keycloak sign-in per role **per worker** in
      `e2e/.auth/` (rotation rules out one global sign-in); a stranger needs `storageState: ANONYMOUS`; the suite uses `localhost`,
      not 127.0.0.1. Signed in, note editors join a page once the account is known: read text after `signedInHeader` (`path.spec`).
    - Security self-review in the lane: path tricks, `_next/data`, RSC, server actions on open pages, the middleware-bypass headers,
      forged cookies and hosts — all closed; one finding fixed (`/_next/image` was classed as an open asset).
    - Known limitation (BACKLOG): the API itself is not behind the wall; Compose publishes no API port, but anything on the Compose
      network reads the catalogue without a token. The signed-out states inside pages are no longer reachable through the web tier.
    - Verified after the merge on the full dump: Vitest 820; Playwright + axe 118 passed twice in a row (22 opt-in skipped); format,
      lint, typecheck clean. Not run: `setup.spec.ts` (own container stack; adapted to the wall in the lane).
    - Two more races found by repeated runs: `path.spec` "same URL in another context" (same cause, fixed the same way) and axe
      reporting `document-title` right after a server action (the helper now waits for a title first).
62. 2026-12-08 — **Public repository, licence and site (D-62, ADR 0020 Proposed), lane `lane-repo` merged into `phase-4`.**
    - `LICENSE` = the unmodified AGPL v3 text; SPDX `AGPL-3.0-only` in every `package.json` and `Directory.Build.props` (Claude: "only",
      not "or later"). `NOTICE.md` keeps code, music data (ADR 0008) and third-party software apart; `THIRD-PARTY-NOTICES.md` is
      generated by `tools/third-party-notices.mjs` (891 packages; it stops on a licence outside its accepted list; nothing incompatible
      found). Regenerate it after a dependency change (`--check` is not in CI yet → BACKLOG).
    - Community files: README rewritten (developer notes live under "Developing"), CONTRIBUTING (DCO sign-off, no CLA), Contributor
      Covenant 3.0 with a contact placeholder for the owner, SECURITY (private vulnerability reporting), SUPPORT, issue forms, PR template.
    - Site `site/` (its own package, not a workspace): own generator that imports the app's help parser, so guides, glossary and
      release notes cannot drift from the app; `marked` 18.4.1 for plain Markdown; 75 pages en/nl, strict CSP, no third-party
      requests, a broken link fails the build, byte-identical builds. `.github/workflows/pages.yml` checks PRs, deploys from `main`
      and is callable (`workflow_call`) after a deployment. The workflow has never run on GitHub.
    - Not done (BACKLOG): the AGPL §13 "Source" link in the app, licence texts inside the container images, the help diagrams and
      Mermaid on the site.
    - GitHub settings applied on 2026-12-08, each confirmed by the user: Pages source = GitHub Actions (only `main` deploys),
      Discussions on, private vulnerability reporting on, About (description, site, topics). Code of conduct reports go through the
      private reporting form; no e-mail address is published (user's choice).
    - Verified after the merge: site tests and build exit 0, site Playwright + axe 35 passed (1440 and 390), notices up to date,
      format clean. `dotnet build` ran in the lane only (the merge adds licence metadata; no backend change came in with the wall).
    - First run on GitHub: CodeQL flagged the generator (entities decoded in two passes, slash-trimming regexes, a scheme check in
      a test) → `site/lib/text.mjs` (one-pass decode, loop trims) with a test; `pages` check green, deploy waits for `main`.
63. 2026-12-08 — **Slice 4.7 AI keys per user (D-57), lane `lane-keys` merged into `phase-4`** (ADR 0007, 0009, 0011 amendments 4.7;
    ADR 0010 amendment).
    - Rule `own-ai-key-v1` (states not_set / usable / other_endpoint; default monthly cap €5, max €1,000) and
      `personal-data-consent-v2` (an own usable key replaces `providerDpaConfirmed`). `personal.ai_key` + `personal.ai_budget` under
      forced RLS; the ciphertext is bound to owner, provider and endpoint (`OwnAiKeyCipher`). Port `ICallerAiKey` has no user
      parameter; only `PathNarrator` and `QueryService` may use it (architecture rules 9, 9b).
    - Removed: the installation AI key (migration `RemoveInstallationAiKey` deletes the `anthropic` / `openai-compatible` rows of
      `admin.credential` — irreversible; applied to the local database), the global monthly cap, the anonymous bucket and
      `Narration__ClientBucketKey`. Refusals: `sign_in_required`, `no_key`, `key_other_endpoint`, `key_refused`, `cap_reached`,
      `price_unknown`. The shared cache is looked up before the key.
    - Web: `/[locale]/me/ai` "AI and your key" (key, usage, cap, consent), BFF `POST /api/me/ai` (own Origin required), admin
      without AI kinds, the setup keys step is explanation only. Evals `record` take the key from `SONSTELLATION_EVAL_AI_KEY`.
    - Claude's choices (lane): a key is always required, also for a key-less local model; no "test this key" button; daily quotas
      stay installation settings; a user's key is kept but unusable after the admin changes the service; own-key changes are not in
      the admin audit; the export lists the key without ciphertext or hint. Found: nothing reads the remaining admin credential
      kinds (`spotify`, `youtube`, `discogs`, `lastfm`) → BACKLOG. Open for the owner: controller or processor for personal content
      sent on a user's own key (register §5).
    - Fixed in the lane: the admin provider select showed the previous provider after a save. A `const decimal` never counts as
      covered (inlined) — use a static property in Critical code.
    - At the merge: `sign-in-wall-v1`'s route inventory test refused the new `/api/me/ai` until listed (closed by default, as
      meant); `SetupRules.ProjectUrl` now names the renamed repository.
    - Verified after the merge on the full dump: .NET Domain 1095, Application 540, Architecture 12, Integration 690; Vitest 835;
      Playwright + axe 118 passed twice in a row (29 opt-in skipped); format, lint, typecheck, help sources, notices, site build
      clean. In the lane: coverage gate, Stryker 100 %, oasdiff no errors (the breaking removals ignored per D-57), eval checks,
      `own-key.spec.ts` 7/7 twice on a throwaway stack (opt-in `OWN_KEY_E2E=1`: it replaces the price table).
    - Not run: `setup.spec.ts` (adapted in 4.7 and 4.8); help screenshots `ai-consent` and `admin-settings` are outdated.
64. 2026-12-08 — **`phase-4` merged to `main` early (PR #12, merge commit `9fa653c`) so the site could go live** (user's choice; D-46
    says one PR per phase): slices 4.0–4.8 and the repository work are on `main`, the GitHub Pages site is published (the user
    confirmed it is live). Slice 4.9 continues on `phase-4` with a new draft PR at its first push. The trademark check (open topic 2)
    is still open while the name is now public.
    - **AGPL section 13 link built:** `SourceLink` + `lib/source-code.ts`; "Source code (AGPL-3.0)" on the sign-in screen (in view,
      under the help link), at the foot of every help page and in the landing footer. `SONSTELLATION_SOURCE_URL` points it at a
      modified version's own source; anything but a plain https address without credentials falls back to the project's repository.
      The static landing reads the setting when it is regenerated (at most hourly), not per request.
    - Verified: Vitest 838; Playwright + axe 118 passed (the wall journey checks the link en/nl); site build clean.
65. 2026-12-08 — **Slice 4.9 user list, rights matrix and invitations (D-60, D-64), lane `lane-rights` merged into `phase-4`**
    (ADR 0021, ADR 0004 amendment).
    - Domain `Access/` (Critical, Stryker 100 %): rules `rights-matrix-v1` (Administrator, Data manager, User), `user-list-v1`,
      `access-v1`, `access-guard-v1` (nobody changes their own access; the last active administrator stays), `invitation-binding-v1`,
      `temporary-password-v1`, `list-address-v1`. Schema `access` (migrations `UserList`, `InviteAccountKind`; additive).
    - **The whole API is closed**: every endpoint names a right (`RequireRight`) or says why it is open (`Open(why)`); the fallback
      refuses. 401 `sign_in_required`, 403 `no_access` (not listed or disabled: the same answer) or `right_required`; an unknown
      route is 404 only for a listed caller. Services check the right again. The break-glass account is administrator through the
      Keycloak role, not a list row. This closes the 4.8 limitation (catalogue readable on the Compose network).
    - **Nobody is locked out by the list arriving** (Claude's decision as coordinator; the alternative was re-inviting everyone):
      migration `UserList` puts every existing `personal.user_account` on the list once, as an active User without an address;
      setup's administrator becomes Administrator while the `first-admin` job result exists (otherwise they keep the realm role).
      One-off — the marker is the migration itself; a sign-in by somebody who is not listed leaves no account behind. Audit
      `user_adopted` per entry.
    - Binding at first sign-in: Keycloak by subject (the worker made the account), never by an address claim; External ID only on a
      verified address — whether External ID issues such a claim could not be confirmed on Learn, so the default refuses
      (`Access__ProviderVerifiesAddress`, `Access__AddressVerifiedClaim`). No Entra tenant or app registration was made.
    - Invitations: worker job `invite-account` with the lasting client `sonstellation-invitations` (realm-management `manage-users`
      only; broader than needed, see ADR 0021); the temporary password is shown once to the inviting administrator, encrypted in the
      job and cleared afterwards, never in a log, audit, URL or stored payload; nothing is mailed. The API has no Keycloak rights.
    - Web: rule `access-gate-v1` in `proxy.ts` after the wall (10 s memo per token; no-access page by rewrite with 403, 503 while
      the API cannot say), `/[locale]/admin/users`, `/api/account` carries `hasAccess`, `role`, `rights`; menus and pages follow the
      rights; the no-access page offers the source code; en/nl.
    - **Found when the first merge met the long-lived development stack (merge aborted, fixed in the lane):** an adopted entry has
      no address, so the list could not refuse an invitation for that person — a second entry and a queued job. Now the worker reads
      the address from Keycloak by the account's id (`EntryAddressResolver` in the control loop: at start, hourly; no job kind), the
      invitation job folds an invitation whose account already has an entry into that entry (no account made, no password set), and
      `list-user` records a missing address. Typing an address by hand → BACKLOG. Also: an empty value in `.env` (`KEYCLOAK_PORT=`)
      beat every `??` default in the e2e suite — all such reads use `||` now, `SONSTELLATION_API_URL` included (note 44's export is
      no longer needed); a 404 on Keycloak's token endpoint is reported as "no realm at this address". Journeys that write to the
      list clean up after themselves or are opt-in (`RIGHTS_E2E=1`); each one's effect is stated at the top of `rights.spec.ts`.
    - The upgrade was rehearsed in the lane on an isolated stack: phase-4 code and realm first (six accounts through real tokens,
      two then removed from Keycloak), then the branch as `docs/install.md` says; an invitation sent before the address was resolved
      ended as one entry.
    - On the development stack after the merge: `new-env -Developer` (new key `SONSTELLATION_INVITATIONS_CLIENT_SECRET`, backup
      kept), `Ingest migrate` (three accounts adopted), `provision-dev-users.sh` (addresses recorded, the invitations client added).
      k6 needs `API_TOKEN` now (`perf/k6/token.sh`).
    - Verified after the merge on the full dump: .NET Domain 1204, Application 647, Architecture 12 (Integration 772, coverage gate
      and Stryker 100 % ran in the lane on the same tree); Playwright + axe 132 passed twice in a row (45 opt-in skipped), nothing
      left on the list or in the queue; format, notices and site build clean. Not verified: the External ID path beyond tests,
      `setup.spec.ts`, the import/worker path with the closed API on a fresh install (the 4.6-style clean install is due again).
    - Open for the owner: `manage-users` is wider than needed; a forgotten password can only be reset in the Keycloak console;
      somebody disabled or removed can no longer export or delete their own data; the Dutch terms "Databeheerder" and "Regel".
66. 2026-12-08 — **Clean install verified after 4.7–4.9, lane `lane-verify` merged into `phase-4`** (no backend change). The user
    answered two of note 65's questions: **D-65** and **D-66** (slice 4.10, lane `lane-leavers`).
    - `setup.spec.ts` run on a fresh fixture stack for the first time since 4.6: the product held. One assertion of the journey was
      wrong (the notice's empty status region is on every page, also the sign-in screen). The journey now also proves, on a new
      installation: setup's administrator is on the user list as Administrator with all seven rights and is the only entry; an
      invitation completes while the Discogs download still holds the data lane (temporary password shown once, forced new
      password, the person gets in as User and sees the notice without the admin link); "Check now" finds both sources up to date;
      the setup client is refused afterwards. Green twice in a row, a fresh stack each time.
    - Who calls what with the closed API: the worker never calls the API (database and Keycloak only); the web tier asks
      `/api/v1/setup/status` anonymously, the other setup calls with the vouched loopback address, everything else with the user's token.
    - Product wording fixed test-first (en/nl): the welcome step still offered to enter keys (D-57) and the administrator step did
      not name the user list (D-60). Help: two sentences of the administration guide.
    - Help screenshots are now made by the setup journey (`HELP_SCREENSHOTS=1` with `run.sh`): sign-in, AI and your key, the
      administrator's settings, Source data and Database cards, the setup steps, and a new one of Users and rights; helpers in
      `e2e/help-shots.ts` are shared with the two help-screenshot specs (not run: they need the full dump).
    - `docs/install.md` followed literally on a second stack in Production: every page leads to setup, the real probe measures
      MusicBrainz 8.3 GB and Discogs 11.4 GB, both Keycloak clients are scoped to users, the break-glass script works, stop/start is
      clean. **Stopped at the Sources step**: the guide cannot point the downloads at fixtures (`Worker__FixtureOrigin` is
      Testing-only) and the administrator step is only reachable after "Start the import". Guide additions: the Windows wording of
      a taken port, ports below 49152 (higher ones are handed out for outgoing connections — hit twice), how a second
      installation's keys meet the lines `new-env` wrote, and the one expected API error at a first start.
    - BACKLOG: that start-up error (`admin.data_protection_key` does not exist yet), `text-h1` is not a design token (four page
      titles render small), "Open the map" on setup's finished screen leads to sign-in, `run.sh` leaves a half-started stack when a
      port is taken, Keycloak's "Full scope allowed" deprecation, the full-dump help screenshots not remade.
    - Verified: Vitest 971; typecheck, lint, help sources, format clean; site tests 20 and build (76 pages). Not verified: the
      administrator, sign-in and invitation in Production mode and on the full dumps; Wikimedia; the two help-screenshot specs.
    - More answers (user, 2026-12-08): the worker's `manage-users` stays for now, narrowing it is on the BACKLOG (Claude
      recommended this); the Dutch role name stays "Databeheerder". `provision-dev-users.sh` no longer passes any password as a
      command-line argument to kcadm (environment and standard input instead); fresh sign-ins of the test accounts checked.
    - Later the same day (user): **D-67**, **D-68**; the **D-51 refinement of note 56 is confirmed** (the scoped setup client, not
      the bootstrap administrator); **the €45 of D-59 includes VAT** (€37.19 excluding: B1ms fits, B2s does not — the Bicep
      defaults follow); the eval scenario question is closed (`injection-in-artist-name` holds only public artist names from
      the catalogue); the trademark check stays where open topic 2 puts it, before public hosting; the user's 4.6 test
      installation is stopped, not removed — it is upgraded for the full-dump run after 4.10 and asked about again afterwards.
