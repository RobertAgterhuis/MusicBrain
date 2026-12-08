# Backlog

Ideas and deferred work. Nothing here is in scope until it is moved into a phase plan. Newest first within each section.

## Product

| Item | Origin | Note |
|---|---|---|
| AI narration in Dutch | D-06 (2026-12-04) | A language parameter in the narration cache key (AI-05) and Dutch eval scenarios |
| Apple Music embeds and playlist export | D-05 | Needs a paid Apple Developer account |
| Playlist export to YouTube Music and Deezer | D-05 | After Spotify (FR-095) |
| Re-import of an Obsidian vault (FR-097) | Brief, stretch | Conflict report for edited notes |
| "Tell me about my map" — narration over the user's own notes | D-13 | Only with FR-111 consent |

## Platform and operations

| Item | Origin | Note |
|---|---|---|
| Licence texts in the container images | D-62, ADR 0020 | The images ship MIT, Apache-2.0, OFL and possibly LGPL (libvips) components without their notices: copy `LICENSE`, `NOTICE.md`, `THIRD-PARTY-NOTICES.md` into both images; check whether `sharp` is in the standalone output |
| `node tools/third-party-notices.mjs --check` in CI | ADR 0020 | Fails a pull request whose dependencies changed without regenerating the notices, or that brings a licence not on the accepted list; needs the NuGet cache after restore |
| DCO check on pull requests | ADR 0020 | CONTRIBUTING asks for `Signed-off-by`; nothing enforces it yet (a GitHub app or a small workflow) |
| Call `pages.yml` from the deployment workflow | D-62, ADR 0020 | The hook (`workflow_call`) exists; there is no deployment workflow yet (ADR 0019) |
| Help diagrams as data, so the site can draw them | ADR 0020 | The Architecture guide's diagrams live in `HelpDiagram.tsx`; the site shows a note instead. Move the diagram data to a pure module in `lib/help` |
| Mermaid diagrams rendered at build time on the site | ADR 0020 | `docs/domain-model.md` shows its diagrams as source; rendering needs a headless browser in the build or a hand-written SVG |
| Fonts on the site (Inter, Instrument Serif, OFL) | ADR 0020 | The site uses system fonts; self-hosted font files would match the app's look at ~200 kB |
| First numbered release and tags | D-62 | "Release" is the release notes for now; SECURITY.md supports `main` only |
| Custom domain for the site | D-62, open topic 2 | The build takes `--base /`; needs a registered domain and a `CNAME` |
| `.dockerignore`: leave `site/` out of the image build contexts | ADR 0020 | The web image copies `frontend/` and `packages/` only, so nothing ships; the context upload is larger than needed |
| Choose the hosting target and region | D-02 | At the Phase 1 gate; Bicep skeleton exists from Phase 0 |
| Move infrastructure secrets to Key Vault (managed identity) | D-08 | When hosting is chosen |
| Rename the repository folder `MusicBrain` → `sonstellation` | D-04 | Cosmetic; do it when the GitHub repository is created |
| Trademark check (EUIPO / BOIP) and domain registration for *Sonstellation* | D-04 | Before any public launch |
| Full text that behaves like fuzzy search without holding everything in memory | Kit rule 19 (open topic) | Relevant if trigram search misses NFR-01 |
| Least-privilege worker login (today the worker connects as the database owner). Grants it needs: `CONNECT` on the database; `USAGE` on `catalog`, `ingest`, `ops`; the pipelines' DML on `catalog` and `ingest` plus `CREATE` for their staging tables; on `ops` what the migrations grant `sonstellation_ops_worker`; `MAINTAIN` on every catalogue table (or `pg_maintain`) for `VACUUM`, `ANALYZE`, `REINDEX … CONCURRENTLY`; `SELECT` on the catalogue tables for `pg_stats`; `pg_read_all_settings` is not needed (`max_wal_size` is readable by all). Gap: `DROP INDEX` of a leftover needs ownership — a `SECURITY DEFINER` function that accepts only invalid `_cc(new|old)N` indexes in `catalog` | Slices 4.3/4.4 (ADR 0018), with D-20 | Not implemented; decide with the API's least-privilege login |
| "New data available" indicator in the account menu for administrators | Slice 4.3 (ADR 0018) | MusicBrainz publishes twice a week, so it would be lit most of the time; `/api/account` is cookie-only by design |
| A sentence per update-check error code on the Source data card (today the stable code is shown) | Slice 4.3 (ADR 0018) | Codes: `source_unavailable`, `check_failed`, the downloader's own |
| Maintenance: clean up a rebuild copy left by a cancelled rebuild or a lost connection at once (today the next attempt's leftovers step does it); measure the Wikimedia fetch instead of the fixed 1 GiB estimate | Slices 4.3/4.4 review | Small; only matters on a nearly full disk |
| Bytes-per-second model for the update time estimate (today: how long the same update took last time) | Slice 4.3 (ADR 0018) | Needs a few real updates to fit |
| Web session hardening before hosting: `AUTH_SECRET` rotation (list of candidate keys), server-side session revocation (back-channel logout or a session id list) | Slice 2.2b security review (ADR 0004) | Today a stolen cookie works until the Keycloak session ends (≤ 10 h) |

## Data (found during Phase 1)

| Item | Origin | Note |
|---|---|---|
| Discography covers (Cover Art Archive) with per-image rights | Slice 1.7 (FR-040) | CAA images carry no uniform licence; needs a per-image rights check before showing any. The list ships text-only |
| Discography beyond the first 100 release groups (paging) | Slice 1.7 (FR-040) | The panel says "first 100 of N"; a `?offset` on the artist endpoint or a separate discography endpoint |
| Country of origin through the area hierarchy (city → country) | Slice 1.2 | MusicBrainz often sets a city as the artist's area; only countries resolve today |
| Scheduled imports (Quartz.NET) with replication packets | ADR 0014 | Phase 1 runs imports by hand |
| More MusicBrainz link types: subgroup, "is person", tribute bands | Slice 1.2 | Not in mb-relation-map-v1 |
| Fixture compression per ADR 0014 §10 | Slice 1.2 | Fixtures are plain COPY files + MANIFEST today (≈ 4 MB) |
| Wikidata membership dates (P463 + P580/P582) to fill RK-17 gaps | RK-17 | Own source/licence row per relation, never overwriting MusicBrainz |
| solo-project-v2: a real solo project (a separate artist entity a person performs as: MB 'performs as' / 'is person' links, plus single-member groups excluding special-purpose artists such as Various Artists) | User decision 2026-12-04 | v1 removed: it labelled a member's own group as their solo project (130,938 edges duplicating member_of). Needs a fixture case with a member's solo release so the regression test bites on the fixture too |
| Wikipedia bios beyond the top-N most prominent artists (on-demand fetch with cache) | Slice 1.3 | Phase 1 fetches the top N by prominence into a snapshot |

## Frontend (found during Phase 1)

| Item | Origin | Note |
|---|---|---|
| Nonce-based CSP (`script-src 'nonce-…' 'strict-dynamic'`) via `proxy.ts`, dropping `'unsafe-inline'` | NFR-05, `next.config.ts` comment | Artist pages are already dynamic; the landing would become dynamic too |
| Favicon and app icons | Slice 1.6 | `frontend/public/` is empty; every page logs a `/favicon.ico` 404 |
| Keyboard access to edges (focus an edge, open its hover card) | FR-014, slice 1.6 | Today edges are mouse-only in the sky; the list view carries the same facts |
| Keyboard order by graph adjacency instead of clockwise angle | Slice 1.6 | Clockwise is deterministic and simple; adjacency may suit dense skies better |
| Introduce TanStack Query / Zustand (ADR 0005) when client-side server state appears | Slice 1.6 | Not needed yet: SSR passes the neighbourhood; the typeahead uses a plain abortable fetch |
| Sky at 2,000 nodes on high-DPI + integrated GPU: p95 above 20 ms (ADR 0016 amendment). Try labels as WebGL sprites (one canvas instead of two) and an automatic tier step-down when the pixel ratio is already 1 | Slice 1.7 benchmark | Mean ≥ 63 fps; NFR-01 met at DPR 1 |
| Batch artist-summary endpoint (`GET /artists?ids=…`, max 8) so breadcrumb names cost one API call instead of up to 8 | Slice 1.7 security follow-up | Today bounded by MAX_TRAIL and charged to the visitor's rate-limit partition |
| Run Schemathesis (`contracts/tests/schemathesis.sh`) in CI against a fixture-backed API, and widen it to each operation as its phase lands | ADR 0013, slice 1.7 | Runs locally against the full-dump API today (256 cases, 0 failures) |
| Run the e2e job in CI against a fixture-backed API | ADR 0013 | Playwright journeys need the API with data; CI has no dump (D-11) |

## AI narration (found during slice 2.3a)

| Item | Origin | Note |
|---|---|---|
| Server-side refusal fallback (`fallbacks: "default"`, beta `server-side-fallback-2026-07-01`) for `claude-sonnet-5-5` | ADR 0007 amendment, claude-api guidance | Needs the beta Messages namespace in the adapter; a refusal now ends as `validation_failed` |
| Resolve the openai-compatible host and refuse private / link-local addresses unless loopback (DNS-rebinding guard) | ADR 0009 SSRF follow-up | Today the exact host must be on `Ai__OpenAiCompatibleAllowedHosts`; its DNS is trusted |
| OTel span and metric per model call (decision 8) next to the structured log line | ADR 0007 amendment | Kept/dropped, tokens, latency, cost as metrics for the AI dashboard |
| "Test this key" on "AI and your key" | Slice 4.7 (Claude) | Not built: a call that proves a key costs the user money or needs a provider-specific free endpoint; a wrong key shows as `key_refused` at the first story. Needs its own rate limit |
| Key-less calls to a local model on a loopback address (Ollama needs no key) | Slice 4.7 (Claude) | Today a key is always required, one rule without a special case; a user of a local model enters any value |
| A user's own choice of AI provider and model | Slice 4.7 | One AI service per installation, chosen by the administrator; a key entered for another service is unusable |
| Per-user keys for other external services (Spotify, YouTube, Discogs, Last.fm) when a feature first needs one; until then decide whether the unused admin credential kinds stay | Slice 4.7 (D-57: "other API keys the user must create") | Nothing reads `ICredentialStore.GetAsync` today; ADR 0009 amendment 4.7 |
| Tell users in the app when the administrator changed the AI service (their key became unusable), not only on "AI and your key" and at the next story | Slice 4.7 | The admin screen warns the administrator at the save |
| GDPR role of the operator for personal content sent on a user's own AI key | Slice 4.7, ADR 0011 amendment 4.7 | Before any public launch (D-20); processing register §5 |
| Prompt version as an admin setting (select among `Prompts/*.md`) | ADR 0007 §3 | A constant (`narration-v1`) until a second version exists |
| Clean up `reserved` ledger rows left by a crashed process (they count against the cap until the month ends) | Slice 2.3a | Settlement runs in `finally`; only a process crash mid-call leaves one |
| Keycloak: self-registration off, or e-mail verification plus a lower quota for new accounts, before user accounts open (Phase 3) | Security review 2.3a (M1) | `registrationAllowed: true` in the realm; only the admin role is used in Phase 2 |
| Retention for `admin.ai_usage` (blank the bucket after two months) and an entry in the processing register (HMAC of IP = pseudonymous data) | Security review 2.3a | NFR-06 / AVG |
| Own rate limit on `POST /me/export` (the ZIP is built in memory) | Security review 3.6 | NFR-05 |
| Pseudonymise an administrator's name in `admin.audit` / `admin.credential` when they delete their account (now kept for accountability, processing register §4) | Security review 3.6 | NFR-06 |
| Refuse sign-in (or show "account deleted") while an identity waits in the deletion queue, instead of the clean-up on resolve | Claude, slice 3.6 | NFR-06 / D-42 |
| Usage bucket by issuer + subject once a second identity provider exists | Security review 3.6 | NFR-08 |
| Concurrency limit on the narration endpoint (open SSE streams per bucket) | Security review 2.3a (M1, L2) | The 90 s call deadline and the rate limit bound it today |
| NL→query eval scenarios (AI-06) once natural-language queries exist: accuracy against `contracts/query-schema.json` | Slice 2.4 | Narration evals only so far |
| Detect invented facts beyond years (album titles, places) deterministically, e.g. capitalised phrases not in the bundle, report-only first | Slice 2.4 | Years only today |
| A narration prompt that keeps Haiku 5.5 from citing ids in text, if a cheaper narration model is wanted | Slice 2.4 | Haiku fails 15/15 on `narration-v2` |
| "Play through time" (design 05): step the time slider a year at a time, paused by any input, off with reduced motion | Slice 2.5 | Slider and URL year are in place |
| Line-up chart: colour bars by role (vocals, guitar, …) with a legend; keep the shape the carrier (WCAG 1.4.1) | Slice 2.5 | Bars are one colour today |
| Date more derived side projects: a period from MusicBrainz group life spans where member dates are missing, report-only first | Slice 2.5 | 8.5 % of side projects dated (RK-17) |
| Keep the neighbour filters while travelling (opt-in "keep filters" toggle) | Slice 2.6 | Travel resets filters today (Claude) |
| Era filter on a person's active years (first release / first membership) instead of their life span | Slice 2.6 | Life span starts at birth |
| Label filter (FR-021) once release-group → label is ingested (Discogs, slice 2.8, or MusicBrainz labels) | Slice 2.6 | No label data in the read model |
| Surprise from a filtered view (carry genre / country / era into the jump) | Slice 2.7 | The jump uses the lens types only (Claude) |
| Surprise pool uniform over the whole distance-4 ring (random-but-seeded frontier sample instead of the first 2,000 by MBID) | Slice 2.7 | Deterministic cap today |
| PathFinder on `ExpandBoundedAsync` too (one hub batch can exceed its row budget before the check) | Slice 2.7 security review | Same fix as SurpriseFinder |
| ListenBrainz similar artists → `similar_to` (Sound lens), once MetaBrainz publishes a dump or a stable API (D-26 allows the data) | Slice 2.8, D-31 | Only the labs endpoint exists today |
| Discogs labels (label filter FR-021) from `discogs_*_labels.xml.gz` + release labels | Slice 2.8 | ADR 0017 known limitation |

| e2e journeys in CI on the fixture (tagged subset, Compose stack in the job) | Phase 2 gate G2-3 | User chose local only (D-34); revisit when the UI gets contributors or hosting |
| Translated labels for Discogs credit roles (`performer`, `writer`, `producer`, `engineer`) in the relations table | Slice 2.8 | Shown as the raw category today, like MusicBrainz roles |
| MusicBrainz and Wikimedia pipelines drop their staging schema after finalise, as Discogs does (3.5 GB `ingest_stage` stays until the next run) | Slice 2.8 disk incident | Kept today for debugging the last run |
| Least-privilege database login for the API (separate from the migrator; catalog read-only, admin/narration/personal read-write) | Slice 3.1 | Today the API connects as the image superuser; the personal layer is protected by `SET LOCAL ROLE`. Decide with hosting (D-20) |
| URL-state e2e flake: in one full run a `not.toHaveURL` check (in `filters.spec` or `time.spec`, after "Clear filters" / "All years") saw the old URL; not reproduced in two more full runs | Slice 3.1 | Watch; wait for hydration or the settled URL if it recurs |
| Maps: add artists by search on the map page; pinned star positions; releases on a map | Slice 3.2 | Claude kept Phase 3 maps to artists in map order |
| `trail.kept_map_id` is a single-column FK | Slice 3.2 | The owner match is enforced by RLS, not by the key; a composite FK with SET NULL would also null `owner_id` |
| Saving a map drops artists that have left the catalogue | Slice 3.2 | The view no longer lists them, so a save sends the list without them; keep unknown ids if catalogue removals become common |
| Per-user daily cap on trail steps | Slice 3.2 security review (Low) | Within the per-address rate limit a script can still write many 500-step trails, kept 90 days; add a cap or quota if abuse appears |
| Cache the shared-map view per (map, version, data version) | Slice 3.2 security review (Low) | Each anonymous read expands up to 20,000 adjacency rows; a tighter rate limit is in place |
| Per-user cap on the number of notes | Slice 3.3 security review (Low) | History is capped at 50 versions per note; the number of notes is bounded only by the rate limit and the catalogue size |
| "Visible on shared map" badge in the note editor | Slice 3.3 security review (Low) | The share hint says notes on the map's artists are shown; the editor itself does not show whether its artist is on a shared map |
| Note editor on the map page and for personal links | Slice 3.3 | Notes are edited on the artist page, per release group and per route step; the map page shows them read-only |
| Personal links to release groups and relations; links and tags on a map's own items | Slice 3.4 | Claude kept Phase 3 personal links, tags and favourites to artists (maps hold artists only) |
| Dim, rather than keep, artists outside the map filter in the map sky | Slice 3.4 | The filter narrows the list; the sky keeps every artist so the fixed layout stays the same |
| Refuse state-changing BFF requests without `Sec-Fetch-Site` | Slice 3.4 security review (Low, pre-existing) | `isSameSiteRequest` accepts a missing header; the session cookie's `SameSite=Lax` is the real CSRF defence — keep it |
| Obsidian vault in the visitor's language (headings and fact labels) | Slice 3.5 | Claude kept the vault English; only the links back follow the UI language |
| Export release groups and relation notes into the vault | Slice 3.5 | The vault holds artist notes only (maps hold artists); notes on release groups and relations stay in Sonstellation |
| One public-URL setting shared by the API (`Site__PublicUrl`) and the web tier (`AUTH_URL`) | Slice 3.5 | Two settings with the same value today; unify at the hosting decision (D-20) |
| NL questions: a flat node-list schema for the model (conditions as a list with ids), so the model can express nested relations and `timing` within the provider's grammar limit | Slice 3.7 (Claude) | Unrolled schema limited to one relation level (ADR 0007 amendment 3.7) |
| NL questions: cache the question → query answer per prompt version and model, so a repeated question costs nothing | Slice 3.7 (Claude) | Personal questions are not stored now (privacy) |
| Rate limiting of the `public` policy per /64 for IPv6, like `/query` and the AI buckets | Security review 3.7 (H1) | Existed before this slice |
| Spotify playlist export (FR-095 second half): OAuth code + PKCE, scope `playlist-modify-private`, tracks via `GET /artists/{id}/albums` + `GET /albums/{id}/tracks` or `/search` (limit 10), `POST /me/playlists` + `/playlists/{id}/items` | D-43 (2026-12-06) | Development mode: 5 users, owner needs Premium; extended quota only for organisations — revisit at a public launch (D-20) |
| Map page reads the map twice (map + playlist, both through `GetMapAsync`); load the playlist on demand or from one view | Security review 3.9 (L3) | Private pages, ≤ 200 artists; acceptable locally
| Playlist builder from a trail directly (now: keep the trail as a map first) and on the shared map view | Slice 3.9 (Claude) | Keeps the shared view minimal |
| ⛔ Before a public launch: zero data retention with Anthropic for the organisation, and refuse models with 30-day retention for personal-data narrations (ADR 0011 §7) | Slice 3.8 | The admin's DPA confirmation gates personal content now |
| Eval scenarios with `yourNotes` / `yourLinks` (incl. an instruction inside a note) recorded live, so the "your note says" framing is graded | Security review 3.8 (L4) | Output goes to the owner only; URLs and UUIDs are refused already |
| Vault import: check the ZIP's entry count from the end-of-central-directory record before `ZipArchive` parses the directory (now bounded by the 8 MB upload and the per-user rate limit) | Slice 3.10 security review (L1) | Accepted for now |
| Vault import concurrency limit across API instances (now a per-instance semaphore of 2) | Slice 3.10 security review (M1) | Revisit with D-20 hosting |
| A confirmation dialog on the admin screen linking to the provider's current data terms when the provider or model changes (ADR 0011 known limitations) | Slice 3.8 | The DPA checkbox and its hint for now |
| Numbered stop badges on the route in the sky (design 04) | Slice 4.0c | The step strip and the panel carry the numbers; badges need projected positions from the renderer port |
| Replay trail on the map page (design 08): animate the kept trail's steps in the sky | Slice 4.0f | The strip lists the steps; replay needs a timed focus walk through the renderer port |
| Public hosting (former Phase 4.1–4.7 of D-45): hosting target and region, least-privilege DB login, SonarQube/Sigrid tokens, backups, legal | D-49 | The user chose the self-hosted Docker variant first (2026-12-06) |
| Paths and surprise: read a BFS level's batches in parallel on separate connections, merged in batch order (deterministic) | Slice 4.0l research | Paths p95 210 ms against a 1.5 s SLO; budget accounting must stay per level |
| In-memory index of the notable search terms (kit rule 19 D) with a parity test against search-ranking-v2 | Slice 4.0l research | Search p95 80 ms against 150 ms; only worth it if search becomes the bottleneck |
| `PathFinder`: an import that swaps the data between the search and the fetch can answer 500 (dictionary lookup); re-check the data version or answer `budget_exceeded` | Review of 4.0k | Pre-existing; more ids are fetched since alternatives |
| Artist page: the connections model is in the HTML twice (server table + list-view props) | Review of 4.0h | Page weight only, bounded by the neighbourhood cap |
| Help search: snippet offsets come from the normalised text and can start a few words off on punctuation-heavy text | Review of 4.5 | Cosmetic |
| Whole-API `AllowedHosts` (and the web tier's equivalent) set from the deployment's host names | Slice 4.2 (ADR 0018) | Setup has its own host rule (`setup-host-v2`); the rest of the API accepts any `Host`. A hosting-time setting (D-20) |
| One-time setup code printed in the worker log, on top of localhost-only | Slice 4.2, review S-M1 | The user chose localhost only (D-52). It would close the two residuals `setup-access-v3` cannot see: a header-less proxy that rewrites the host name, and other programs on the same computer |
| Admin job list: readable labels and details for the `probe` and `first-admin` job kinds | Slice 4.2 | They show with their raw kind; the setup screen is their real surface |
| Remove the rightless `sonstellation-setup` client from the realm after setup | Slice 4.2 | Needs `manage-clients`, a wider right than the one given up; now a manual Keycloak action, and the worker proves at every start that the client holds no rights |
| Wikimedia fixture for the setup journey (contact step + Wikimedia job chain on the isolated stack) | Slice 4.2 | Covered by unit and integration tests; the journey imports MusicBrainz and Discogs fixtures only |
| Wipe an expired first-administrator payload by a database job, not only when the wizard polls or the worker picks the job up | Review of 4.2 (S-L6) | With both the worker stopped and the wizard closed the encrypted password stays in `ops.job` past the hour, until either comes back |
| Run API and worker as least-privilege database roles (the `ops` setup gate and column grants already assume one) | Slice 4.2, ADR 0018 "A least-privilege worker" | Both still connect as the image's superuser; with D-20 |
| Key-ring certificate readable by the container user only on Linux and macOS (now mode 644 behind its password) | Review of 4.2 (S-L2) | Needs the image's uid to own the file or a Compose secret with `uid`; Windows is already owner-only |
| Setup on Podman / rootless Docker and with user-defined IPv6 networks: verify what address the web container sees for the host's browser | Slice 4.2 | Measured on Docker Desktop (Windows) only; another gateway address fails closed (*Setup is in progress*) |
| While data is still being added (D-56): the Credits and Sound lenses, Facts, "no route" and Surprise me say so too, as the About tab does | Lane finish-early, 2026-12-08 | Only the About tab's empty state refers to the notice now |
| The "still adding data" notice lies over the landing tagline on phones | Lane finish-early, 2026-12-08 | A fixed overlay avoids layout shift; reserve its space under the phone header or move it |
| Web tier with more than one container: the additions memo is per process | Lane finish-early, 2026-12-08 | A visitor could see the notice up to 10 s longer on one container than on another |
| Azure within EUR 45 per month (D-59): update `docs/azurecosts` for the 20 GB database and the worker as a scheduled job, price one small VM running the Compose variant, and build the free static "waking up" front page for scale to zero | User, 2026-12-08 | With D-57 the AI cost is no longer the installation's; the 2026-12-05 estimate gives about EUR 42 in Sweden Central with web and API scaled to zero |
| Azure (D-59): worker run-once mode (`worker --drain`: do what is queued and due, then exit) | Lane azure, 2026-12-08, ADR 0019 | As a scheduled job the worker is ended by a 20-minute timeout for a check of seconds; a fifth of the free grant each month |
| Azure (D-59): admin cards without an always-on worker — "The worker has not reported its disks" shows nearly always, no free-disk check before a download, and "Update now" only queues (someone must start the import job) | Lane azure, 2026-12-08, ADR 0019 | `ops.disk_probe` is fresh for 5 minutes; nothing is refused on it |
| Azure (D-59): setup behind a cloud ingress, incl. the first administrator (a one-time setup token; ADR 0018 lists it as not taken; revisits D-52) | Lane azure, 2026-12-08, ADR 0019 | `setup-access-v3` answers nobody with a declared proxy; today only a hand-run import plus adoption works, without a first admin. Blocks any hosted install |
| Azure (D-59): publish the web, API and worker images from CI (GitHub Container Registry), referenced by digest | Lane azure, 2026-12-08, ADR 0019 | CI builds `…:ci` images and pushes none |
| Azure (D-59): Data Protection certificate from Key Vault or a base64 setting, not only a PFX file path | Lane azure, 2026-12-08, ADR 0019 | The template mounts an Azure Files share only to deliver one file |
| Azure (D-59): run the tests on PostgreSQL 18 as well as 19 (CI matrix) | Lane azure, 2026-12-08, ADR 0019 | Managed PostgreSQL 19 is a preview outside Europe; no 19-only SQL was found by reading, nothing was run on 18 |
| Azure (D-59): client address and rate limits behind the Container Apps proxy (`ForwardedHeaders` known networks, `Setup__TrustedProxyHops`) | Lane azure, 2026-12-08, ADR 0019 | No fixed proxy address there; all visitors may share one rate-limit bucket (unverified) |
| Azure (D-59): one cheap, CORS-readable readiness address that means "web and API answer" | Lane azure, 2026-12-08, ADR 0019 | The front page now reads `/en/help` through the ingress's CORS rule; `/api/health` is liveness of the web tier only |
| Azure (D-59): no timers that keep a hidden tab calling the server (admin cards poll) | Lane azure, 2026-12-08, ADR 0019 | With scale to zero every awake hour costs EUR 0.17; a forgotten tab is EUR 122 a month |
| Azure (D-59): measure cold starts of web, API and Keycloak; a pre-built (optimised) Keycloak image if it dominates | Lane azure, 2026-12-08, ADR 0019 | Unmeasured; the front page waits three minutes |
| Azure (D-59): `TrailRetentionWorker` remembers its last run | Lane azure, 2026-12-08, ADR 0019 | It runs one minute after every start, so after every cold start |
| Azure (D-59): custom-domain bindings in the template, and the front page's addresses from one setting instead of three edited literals | Lane azure, 2026-12-08, ADR 0019 | A binding made with the CLI may be dropped by a redeploy (unverified); a test checks the three literals agree |
| Azure (D-59): traces and metrics in the budget variant (NFR-04) | Lane azure, 2026-12-08, ADR 0019 | The collector and Grafana are not deployed; only console logs, capped at 0.15 GB a day |
| Password reset for an active user from "Users and rights" (today: the Keycloak console) | Slice 4.9, ADR 0021 | Without SMTP there is no reset mail; a temporary password for a used account is the impersonation path ADR 0021 closes, so this needs its own design (the person's consent, or a reset the administrator never sees) |
| Narrow the Keycloak right of the client `sonstellation-invitations`: `manage-users` also sets any user's password and maps realm roles (incl. `sonstellation-admin`) | Slice 4.9, ADR 0021 decision 6 | Keycloak's fine-grained admin permissions (manage only users the client created, no role mapping); which Keycloak version offers what is needed is unverified |
| Data download and account deletion for somebody who is disabled or no longer on the user list (both need the right `use-app` today) | Slice 4.9, ADR 0021; processing register §1 | Today the administrator gives access back for as long as it takes |
| The user-list entry in the data download (NFR-06) | Slice 4.9, processing register §1 | The export reads the `personal` schema only; the entry (address, role, status, who invited) lives in `access` |
| Remove `IIdentityAdmin.GrantAdminRoleAsync` and its Keycloak adapter method | Slice 4.9, ADR 0021 decision 7 | Unused since setup lists the first administrator instead of granting the realm role; its integration test goes with it |
| Entra External ID (D-64): confirm on a real external tenant which token claim proves a verified address, then set `Access__AddressVerifiedClaim` or `Access__ProviderVerifiesAddress` | Slice 4.9, ADR 0021 decision 5 | Could not be verified on Microsoft Learn; until then nobody can take up an invitation there (default deny). Needs the tenant and app registration, which need the owner's confirmation |
| Invitations by e-mail as an option (SMTP, or the provider's own action e-mail) | Slice 4.9, ADR 0021 alternatives | The self-hosted variant has no mail server; today the administrator hands the temporary password over personally |
| The address of an adopted entry under Entra External ID: record the verified address of the person's own token at their next sign-in | Slice 4.9, ADR 0021 "Addresses of adopted entries" | The worker reads addresses from Keycloak only; no hosted installation from before the user list exists |
| Typing the address of an "address unknown" entry by hand | Slice 4.9, ADR 0021 "Addresses of adopted entries" | Not offered: an unverified address typed for the wrong entry would keep its real owner from being invited; it would never bind a sign-in |
| `list-user <address>` when the entry with that address is bound to another account (a realm made anew): today it reports the mismatch and exits 1 after raising that entry's role if asked for a higher one | Slice 4.9 | A developer command; the entry must be removed on the screen first |
| The user-list terms in the help's glossary (`docs/Terminology.md` section "Access and administration") | Slice 4.9 | Needs entries in `frontend/src/lib/help/glossary-meta.ts` and the two sections added to the glossary parser |
| A help guide of its own for "Users and rights" and a screenshot of the "No access" page | Slice 4.9, D-55 | Today a section of *Administration* / *Your account*; "Users and rights" has its screenshot since the clean-install verification (made by `setup.spec.ts`); with the PDF manuals at the first version bump |
| The one-time adoption of existing accounts under a least-privilege migration login | Slice 4.9, ADR 0021 assumption A1 | It reads `personal.user_account` past forced row-level security, which only a superuser or the owner does; see the least-privilege rows above (slices 3.1, 4.1, 4.2) |
| The API logs an error at the very first start of a new installation (`relation "admin.data_protection_key" does not exist`, *An error occurred while reading the key ring*) | Clean-install verification after 4.7–4.9 (present since slice 4.2) | The API and the worker start together and the worker migrates; the key ring is read again on first use, so nothing breaks (the setup journey passes). Let the API's start wait for the schema, or warm the key ring after the installation can be read; `docs/install.md` says the line is expected once |
| The page titles of "AI and your key", "Your data", a map and the goodbye page render at body size | Clean-install verification (seen on the new `ai-consent` screenshot) | Their `h1` uses the class `text-h1`, which the design tokens do not define (`text-display*` exist); a design decision on the size, then the four pages and the screenshots `ai-consent`, `your-data`, `map` |
| "Open the map" on setup's finished screen leads to the sign-in screen since the sign-in wall | Clean-install verification, D-58 | Works (after signing in the landing opens), but the label promises the map; one button, or "Sign in" twice with different destinations — wording for the owner |
| `run.sh` of the setup journey leaves a half-started stack behind when a port is taken, and the suite's global setup prints "Signed-in journeys are skipped" for the setup journey | Clean-install verification | `up` fails before the journey and before the tear-down (`set -e`); the notice is about the other journeys and misleads here. Cosmetic |
| Keycloak warns at every token that `sonstellation-web` has "Full scope allowed", which Keycloak has deprecated | Clean-install verification (Keycloak 26.8 log) | Switch it off in the realm file and give the client the scopes it needs; existing realms need the same change by hand or by script |
| The help screenshots that need the full catalogue (`landing`, `artist`, `path`, `my-maps`, `map`, `your-data` and the other How-to shots) were not remade after slices 4.7–4.9 | Clean-install verification | The account menu is masked on all of them, so the visible change is small; `help-screenshots*.spec.ts` now sign in through the sign-in screen but were not run (they need the development stack with the full dump) |
