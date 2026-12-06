# Phase 3 — Personal layer and intelligence (plan)

**Demo at the gate (brief §8):** build a map, add notes and personal links, export it to an Obsidian vault and open it in Obsidian with
working wikilinks and graph view.

## Requirements in scope

- **Personal layer:** FR-090 (accounts), FR-091 (trails saved per session, kept as maps), FR-092 (Markdown notes on artists, releases and
  relations), FR-093 (personal links, never merged into the source graph, private unless the map is shared), FR-094 (tags and favourites),
  FR-095 (playlist builder from a trail or map, export to Spotify), FR-096 (Obsidian export), FR-097 (vault re-import with a conflict
  report), FR-070 extended with maps.
- **Intelligence:** FR-080 (natural-language questions → `contracts/query-schema.json` → deterministic execution, interpreted query shown
  and editable), AI-04, AI-06 (NL→query evals), FR-111 (consent before personal content reaches a prompt; ADR 0011).
- **Non-functional:** NFR-06 (data minimisation, export my data, delete my account, retention, processing register), NFR-05 (owner scoping
  in the application layer **and** row-level security; ASVS L2 for the signed-in surface), NFR-08 (NL-query quota, D-07 default 20 per user
  per day), NFR-02 (Obsidian export byte-identical for identical input).

Out of this phase: hosting (D-20); social features beyond a map's share link (brief §9); Apple Music (BACKLOG, D-05); Dutch narration
(BACKLOG, D-06); e2e in CI (D-34).

## Starting point (2026-12-06)

- Domain model for the personal layer exists (`docs/domain-model.md`: `User`, `Trail`, `Map`, `Note`, `PersonalLink`, `Tag`, `Favorite`,
  `AiConsent`), with a small `Sonstellation.Domain/Personal/PersonalModel.cs`; `/api/v1/me/*` endpoints answer 501 (Phase 0 sketch).
- Keycloak runs locally with the realm as code; the web tier signs in with `openid-client` (D-29), the API is a JWT resource server
  (`ICurrentUser`, `AdminOnly`). Self-registration is **on** in the realm today.
- `contracts/query-schema.json` (ajv strict) and ADR 0011 (personal data in prompts) are Accepted; the eval runner of slice 2.4 can take
  NL→query scenarios.

## Slices (each ends green: build, tests, browser check where UI changed, CLAUDE.md note)

Order **risk first** (D-40): the ownership and privacy foundation everything else stands on, then the user-facing personal features, the
export the demo needs, the GDPR functions, then the AI and the external integrations, the stretch last.

| # | Slice | Delivers | Key tests |
|---|---|---|---|
| 3.1 | **Accounts + owner scoping** (FR-090, NFR-05, NFR-06) — done 2026-12-06 | `SignedIn` policy; first sign-in creates `personal.user` (issuer + subject, display name, locale; no e-mail, ADR 0004/NFR-06); `personal` schema with **row-level security forced** (`FORCE ROW LEVEL SECURITY`, policy `owner_id = current_setting('app.user_id')::uuid`, set per transaction by one infrastructure helper); repositories take the caller's `UserId` first; realm: **registration off** (D-36), the admin creates users (provision script extended), Keycloak login pages in en/nl; sign-in / sign-out for every user in the site header | Critical: owner predicate MC/DC (token × user × owner); RLS proven on Testcontainers (a query without `app.user_id`, or with another user's id, returns nothing — also for a deliberately unscoped repository call); first-sign-in idempotent under concurrency; Playwright: sign in as a normal user, no admin entry |
| 3.2 | **Trails + maps + share link** (FR-091, FR-070, D-38, D-41) — done 2026-12-06 | the artist trail of a signed-in session saved automatically (debounced, ordinal steps with lens/year); "keep as map" with name and description; map page `/[locale]/map/{id}` (sky + list, FR-100); **read-only share link** (random token, revocable, no account needed, no personal data of the owner beyond the map itself); **retention**: unkept trails deleted after 90 days by an idempotent job (time injected) | trail order deterministic; share token unguessable (≥ 128 bits) and revocation immediate; another user cannot read a private map (API + RLS); retention job deletes exactly the expired unkept trails; axe on the map page |
| 3.3 | **Notes** (FR-092) — done 2026-12-06 | Markdown notes on an artist, release group or relation; one note per owner and target, versioned (optimistic concurrency, history rows); rendered **sanitised** (CommonMark subset, no raw HTML, links `rel="nofollow noopener"`, no images in Phase 3); editor in the side panel with preview; en/nl | sanitiser property test (script/HTML/`javascript:` never survives); 409 on a stale version; history row per change; notes of another user invisible |
| 3.4 | **Personal links, tags, favourites** (FR-093, FR-094) — done 2026-12-06 | `PersonalLink` (own label, between any two nodes, optionally on a map) as a separate type and table — never a `Relation`; drawn in the user accent colour, dotted, in the sky and listed separately ("Your links"); tags (owner-scoped names, many-to-many with targets) and favourites; filter "my favourites / tag" on the map page | architecture rule: no code path writes a personal link into `catalog`; personal links absent for anonymous and other users; shown on a shared map only when the map is shared; axe on the new list |
| 3.5 | **Obsidian export** (FR-096, NFR-02) — done 2026-12-06 | `POST /me/maps/{id}/export/obsidian` → ZIP: one Markdown file per node `{slug}--{short-mbid}.md` (rule `obsidian-export-v1`: slug = NFKD, ASCII, lower case, hyphens; short MBID = first 8 hex), YAML frontmatter (`mbid`, `type`, `years`, `genres`, `sources`, `exported_at` (omittable), `sonstellation_url`), body = user notes, then a sourced facts section with attribution, relations as `[[wikilinks]]` grouped by type, personal links in their own section; an index note; fixed ZIP entry order, timestamps and compression | golden-file test: identical input → byte-identical ZIP (with `exported_at` omitted); slug collisions resolved deterministically; every wikilink resolves to a file in the vault; attribution present for every fact |
| 3.6 | **GDPR: export and delete** (NFR-06) | `POST /me/export` → ZIP (JSON of every owned row + the notes as Markdown); `DELETE /me` → hard delete of every owned row (one transaction) and sign-out; Keycloak account removal through the admin API (or documented manual step if the admin API is not used — decided in the slice); `docs/privacy/processing-register.md` (purposes, categories, retention, processors); retention documented | export contains every owned table (a test fails when a new personal table is not covered); after delete no row with the user's id exists in any schema; delete is idempotent |
| 3.7 | **Natural-language questions** (FR-080, AI-04, AI-06, NFR-08) | `IQueryInterpreter` port (adapters from slice 2.3), prompt `nl-query-v1`; the model's output validated against `query-schema.json` + semantic checks (depth, predicate count, value ranges) before a deterministic executor runs it with a result cap and time-out; the interpreted query shown as editable chips before and after running; quota kind `query` (D-07: 20/user/day); NL→query eval scenarios with recorded outputs (CI) and a live run locally; model chosen by the evals (Haiku 5.5 per D-09 unless it fails, as in 2.4) | schema + semantic validator MC/DC; executor deterministic and capped; injection scenarios (instructions inside the question) produce a valid query or a refusal, never a free query; eval check in CI |
| 3.8 | **AI consent** (FR-111, ADR 0011) | Settings page: consent per scope (`Notes`, `PersonalLinks`) with plain explanation, timestamps, instant revocation; `MayIncludePersonalData` (Critical); the one consumer in Phase 3: a route narration may include the signed-in user's own notes on the route's artists — such narrations are stored owner-scoped, never in the shared cache, deleted on revocation or account deletion; `providerDpaConfirmed` admin flag | Critical: predicate MC/DC + mutation; property test with unique markers in personal fields: none reaches a bundle without consent; revocation takes effect on the next request; personal narrations absent from the shared cache |
| 3.9 | **Playlists + Spotify export** (FR-095, D-37) — done 2026-12-06 as the playlist builder only (D-43) | playlist builder from a map or trail (ordered artists → a track list per provider, shown with links); Spotify OAuth (authorization code + PKCE, user-authorised, scopes `playlist-modify-private` only), Spotify client id/secret entered on the admin screen (write-only, D-08), user tokens encrypted and owner-scoped, revocable; export creates a private playlist; one player/queue rule of RK-18 unchanged | token never reaches the browser; export idempotent per (map, version); revoke removes the stored token; adapter tests on an HTTP stub (no network in CI); one live export locally |
| 3.10 | **Vault re-import** (FR-097, D-39) — done 2026-12-06 | upload an exported vault ZIP; notes matched by the MBID in the frontmatter (never by file name); changed notes applied when the note has not changed in Sonstellation since the export, otherwise listed as a conflict (both versions shown, user chooses); a report of applied / conflicting / ignored files; nothing else is imported (no new nodes, no relations) | zip-slip and zip-bomb guards (size, entry count, path); round trip export → edit → import applies exactly the edits; conflict detection by note version; foreign files ignored and reported |
| 3.11 | **Verification** — done 2026-12-06, report `docs/reports/phase-3-gate.md` | demo journey as a Playwright test (sign in, build a map, notes, personal links, export, check the vault's files and links), the vault opened in Obsidian by the user, SLO measurements, ⛔ gate report | — |

## Decisions by the user (2026-12-06)

- **D-36 Registration: invite only** while Sonstellation is not public — realm registration off; the admin creates accounts (Keycloak
  admin console or the provision script). Revisit with the hosting decision (D-20).
- **D-37 Spotify playlist export in Phase 3.** The user registers a Spotify developer app and enters its client id/secret on the admin
  screen; development mode allows at most 25 manually added users. **Revised by D-43.**
- **D-43 Playlist builder only, no Spotify export** (2026-12-06, at the start of slice 3.9). Spotify's development-mode rules changed in
  2026 (February migration guide, quota-modes page): at most 5 allow-listed users, the app owner needs Premium, `GET /artists/{id}/top-tracks`
  removed, extended quota only for organisations (≥ 250 k MAU). Creating a playlist (`POST /me/playlists`) and adding items
  (`POST /playlists/{id}/items`) still work. The user chose the playlist builder without OAuth or export; the export is on the BACKLOG.
- **D-38 Trail retention: 90 days** for trails not kept as a map; maps, notes, links and tags stay until the user deletes them.
- **D-39 Vault re-import (FR-097) in Phase 3**, as the last feature slice.
- **D-40 Order: risk first** (as D-25).
- **D-41 Maps can be shared** through a revocable, read-only secret link; no account is needed to view it.

## Decisions taken by Claude in this plan (recorded; changeable)

- **RLS is forced** (`FORCE ROW LEVEL SECURITY`) and the API reaches `personal` only as the non-login role `sonstellation_personal`
  (`PersonalSession`: one transaction per unit of work, `set_config(…, true)` + `SET LOCAL ROLE`). Found in slice 3.1: the API connects as the
  Postgres image's **superuser**, which bypasses even forced RLS, so the role switch is what makes the policies hold. A transaction without a
  caller sees no rows. A least-privilege login for the whole API → BACKLOG (with D-20).
- **No display name or e-mail stored** (slice 3.1): with e-mail as the Keycloak user name the token's user name is the address; the account is
  issuer + subject + created at. The header shows the name from the user's own session cookie.
- **Trails (slice 3.2):** a step is recorded by the browser after an artist page has loaded (one per artist, lens and year), not by the
  server render, so the indexable artist page stays the same for everyone and crawlers record nothing; a repeat of the same artist is one
  step; a trail ends after 30 minutes without a step, at 500 steps, or when it is kept as a map (rule trail-session-v1).
- **A map holds artists only** in Phase 3 (no releases, no pinned positions); its sky uses a fixed layout `map-layout-v1` rather than the
  force layout, so a shared map looks the same for everyone (NFR-02).
- **The share page** sends no referrer onwards, is not indexed and never cached, and shows nothing about the owner; the share token stays
  the same when sharing is switched on again, a revoke clears it (a new share gives a new token).
- **Deleting a map deletes the trail it was kept from** (security review of slice 3.2): otherwise an old trail would become "unkept" and
  disappear silently at the next retention run; names and descriptions refuse control and text-direction characters (they could make a
  shared map read differently); the trail list shows at most 50 artists per trail.
- **"Add to map"** on the artist page is a small disclosure for signed-in visitors (existing map or a new one); removing an artist and
  renaming happen on the map page. Adding artists by search on the map page → BACKLOG.
- **One note per owner and target** (editing replaces it, with history) rather than many notes per artist: matches the Obsidian file per
  node and keeps re-import unambiguous.
- **No images and no raw HTML in notes** in Phase 3 (XSS surface, per-image rights); links only.
- **Personal links on a shared map are visible to the viewer** (FR-093: "unless the map is shared"); notes on a shared map are visible too,
  tags and favourites are not (they are about the owner, not the map).
- **Notes (slice 3.3):** rule `note-v1` (text required, at most 10,000 characters, no control or text-direction characters except line
  breaks and tabs); targets artist, release group and relation, checked against the catalogue before saving (unknown → 404). Rendered with
  `react-markdown` without raw HTML, with an element allow-list (no images, headings rendered as bold paragraphs so a note never outranks the
  page), links only to http(s) and mailto with `rel="nofollow noopener noreferrer ugc"`. A save carries the loaded version (none for a new
  note); a stale version is reported (409), never overwritten. **Deleting a note deletes its history.** A share viewer sees the map owner's
  **artist** notes on the map's artists only (policy `note_shared_read`), never history, release-group or relation notes. The editor is a
  disclosure on the artist page, per release group in the discography and per route step; the note loads only when opened. The account
  status is fetched once per page and shared (`useAccount`), so many editors make one request. After the security review: a note keeps its
  newest 50 versions (older ones go in the same transaction), the share hint says notes on the map's artists are shown, and personal text
  also refuses invisible format characters (zero-width space, LRM/RLM, BOM; zero-width (non-)joiner and soft hyphen allowed).
- **Obsidian export (slice 3.5):** rule `obsidian-export-v1` in the domain (`ObsidianVault`), the ZIP in `VaultArchive` (entries in order
  under one folder `sonstellation-{map-slug}/`, one fixed DOS time, UTF-8 without BOM). File stems `{slug}--{first 8 hex}`; when two
  artists would share a stem, **both** get the full 32-hex MBID (no ordering-dependent suffix). Frontmatter values are always YAML
  double-quoted; tags with spaces become hyphenated (Obsidian tags cannot hold spaces); `favourite: true` and the owner's tags are in the
  frontmatter. The owner's note sits between `<!-- sonstellation:note -->` markers so the re-import (3.10) finds it exactly; marker text
  inside a note is defused. Facts and relations pass `LicensePolicy` for the export channel (Last.fm never; genres not in commercial mode),
  each line carrying its attribution. Catalogue text is inlined with brackets, pipes, `<`, `>`, `&`, `%` neutralised so no name can create
  a wikilink, HTML or an Obsidian comment. Headings are in English in both languages (the UI language only sets the links back, `/{locale}/`)
  — Claude's choice. The export is a plain form post (works without JavaScript); "leave out the export time" gives the same bytes for the
  same map. The API needs `Site__PublicUrl` outside Development. Golden files in `backend/tests/Sonstellation.Domain.Tests/Golden/obsidian`
  (`SONSTELLATION_UPDATE_GOLDEN=1` rewrites them).
- **GDPR export and delete (slice 3.6, D-42):** the export is **generic**: it lists the tables of the `personal` schema from
  `information_schema` and dumps each one under the owner's row-level security, so a table added later is in the download without code
  (a Testcontainers test fails when any personal table is missing or has none of the test user's rows). The ZIP holds `README.md`,
  `tables/{table}.json`, the notes as Markdown (`notes/{kind}--{id}.md`, latest version) and `ai-usage.json` — Claude's choice of layout.
  Deleting is one `DELETE` of the account row; everything else cascades. It is idempotent and never creates an account. **Keycloak user
  removal is manual (D-42, user's choice):** the API records issuer + subject in `admin.account_deletion` (it holds no Keycloak admin rights);
  the admin screen lists them, the admin removes the user in Keycloak and confirms, and the audit entry names no user. The data goes first,
  then the queue entry (both repeatable). Confirming also deletes an account the person started again in the meantime and only then renames
  their AI usage bucket to `deleted`, so the costs keep counting toward the monthly cap and the daily quota cannot be reset by deleting
  (security review; Claude chose this clean-up over refusing sign-in while queued). The README of the download warns that `map.json`
  holds working share tokens. The admin audit keeps administrators' names for accountability. The web tier asks for a ticked confirmation box, deletes, then ends the session like sign-out and lands on `/goodbye`.
  Processing register: `docs/privacy/processing-register.md`.
- **Personal links, tags, favourites (slice 3.4):** a personal link joins **two artists** (rule `personal-link-v1`: label 1–60 characters,
  no control or invisible characters, at most 1,000 per user) and is **undirected** — the pair is stored in the canonical text order of the
  ids, so A–B and B–A are one link; it has **no map field**: it shows on every map that holds both artists (the brief's "optional map" is
  covered that way). Links to release groups or relations → BACKLOG. Tags and favourites are on artists only (rule `tag-v1`: 1–40 letters,
  digits, spaces, hyphens, underscores or slashes so they survive as Obsidian tags; compared case-insensitively, first spelling kept;
  20 per artist, 200 per user, 1,000 favourites; a tag without artists is removed). The artist page lists "Your links" apart from the
  sourced relations and draws them in the sky as dotted aurora lines when both ends are in view — fetched after the page and **not part of
  the layout**, so the sky's layout stays the same for everyone (NFR-02). The map page filters its artist list by "favourites only" or one
  tag (`?only=favourites`, `?tag=`); the sky keeps every artist. An architecture rule keeps the personal and catalog adapters apart.
  After the security review: at most 5,000 tagged artists per user, and the sky drops personal links as soon as the visitor is signed out.
- ~~Spotify scope `playlist-modify-private` only~~ — no Spotify OAuth in Phase 3 (D-43).
- **Playlist builder (slice 3.9, rule `playlist-v1`):** per map, one listening list per service in D-05 order (YouTube → Spotify →
  Deezer), artists in map order, each a link to the service's own artist page in a new tab — never an embed or one queue across services
  (RK-18). An artist is on a list when one of its MusicBrainz links has that service's exact artist-page shape (the same shapes as the
  embeds, FR-041); the URL is rebuilt from the parsed id on the canonical host and checked again in the web tier. Maps only: a trail is
  kept as a map first (FR-091). Not on the shared view (Claude: the owner's choice of listening services stays theirs). Coverage of the
  top 10 k artists on the full dump (any link of that kind): Spotify 88.5 %, Deezer 79.8 %, YouTube 55.4 %.
- **NL→query model by evals**, as in slice 2.4: Haiku 5.5 first (D-09, cheaper and faster), Sonnet 5.5 if Haiku fails the deterministic
  gates. **Outcome (slice 3.7):** Haiku 5.5 passed 16/16 scenarios (median ≈ 1.2 s) and stays.
- **NL questions (slice 3.7):** one endpoint takes a question *or* an edited query; an edited query never calls the model. The model's
  schema is unrolled to one relation level with one and/or level and no `timing` — the most the provider's grammar compiler accepted
  (measured); deeper questions get `cannot_express`, an edited query may go to the validator's full depth (ADR 0007 amendment 3.7). The
  `label` field is refused until there is label data. Results capped at 50 and ordered by the query's order, then prominence, then MBID
  (deterministic). The web page `/[locale]/ask` shows the query as chips: a field's value can be changed and any condition removed, then
  run again for free; the canonical query goes into `?query=` so an answer can be shared and runs on arrival without AI. Questions are
  not stored (a cache → BACKLOG). After the security review: own rate-limit window (20/min per address, per /64 for IPv6), at most 4
  queries at once (`busy`), 3 s statement time-out without parallel workers, 16 KB body limit, at most 20 errors reported.
- **AI consent (slice 3.8):** the consent page is its own page `/[locale]/me/ai` ("AI and your notes"), linked from "Your data" and from
  the narration panel, with plain form posts (works without JavaScript); no extra item in the crowded header. Only route narrations use
  personal content (NL questions never do). A note enters the prompt cut at 2,000 characters. A change of provider or base URL *clears*
  the admin's agreement confirmation instead of being refused while consents exist (ADR 0011 amendment 3.8). Stored personal narrations go
  with a withdrawal, with any change to a note or personal link, and with the account. Zero data retention and model retention checks are a
  gate before a public launch (BACKLOG).
- **Vault re-import (slice 3.10, rule `vault-import-v1`):** the export gains `note_version` and `note_id` in each note's frontmatter when
  the artist has a note (rule `obsidian-export-v2`; text, version and identity come from one read). The identity is needed because a note
  deleted and written again starts at version 1 again (security review, M2): only the very note the export wrote, at that version, is
  overwritten or deleted. A file is matched by its `mbid`, never by its name; only the text
  between the note markers is read. The decision is three-way against the export: the vault's note equal to Sonstellation's → unchanged;
  Sonstellation's version still the exported one → the vault's note is written with compare-and-set on that version (an emptied note
  deletes it); Sonstellation changed it and the vault did not → unchanged; both changed, or the exported version is no longer among the 50
  kept → a **conflict** with both texts, and the person keeps one (keeping the vault's text is an ordinary note save against the version
  shown, so a third change in between is refused, not overwritten). Comparison is in the exported form (marker text defused, LF line
  endings), so an untouched round trip is always "unchanged". The import is not tied to a map (Claude): notes are per artist, the upload
  is offered on the map page next to the export, and nothing is added to any map. Upload guards: 8 MB, 1,000 entries, 256 KB per file and
  32 MB in total counted while unpacking, unsafe paths (also text-direction and invisible characters) reported and never opened, strict
  UTF-8, at most 250 notes per upload, a vault note over note-v1's 10,000 characters is `invalid` and not echoed, reported paths cut to
  512 characters (security review, M1). Rate limit per signed-in user (`RateLimiting__VaultImportPermitPerMinutePerUser`, 5 a minute) and
  at most 2 imports at once per API instance (`busy`, 429); the rate limiter now runs after authentication so a policy can partition per
  user. The browser sends the ZIP as the raw body to the BFF, which forwards it as multipart (`vault`) to the API; the report UI keys items
  by position, as a ZIP may repeat a name.
- **Signed-in e2e journeys run locally only** (D-34; CI has no Keycloak); owner scoping and RLS stay covered in CI by Testcontainers tests.

## Assumptions (to verify in the slice that needs them)

- ~~Spotify's Web API still offers … the artist's top tracks~~ — checked in 3.9: top tracks removed for development mode (D-43).
- MusicBrainz external links give a Spotify artist id for enough artists — measured in 3.9: 88.5 % of the top 10 k.
- Obsidian opens the exported folder as a vault with resolved wikilinks and a graph view without plugins (checked by the user in 3.11).
- ~~Keycloak's admin REST API can delete a user from the API~~ — not used: removal is a documented manual step (D-42, slice 3.6).

## Known limitations going in

- **Vault notes in English only** (headings, fact labels); purely numeric tags are not tags in Obsidian (it ignores `#1994`).
- **Playlists only for artists with a Spotify link** in MusicBrainz; other providers stay "open on …" links (RK-18: never a combined queue).
- **No playlist export to a service (D-43)**: the listening list links to artist pages; it does not pick tracks or create playlists.
- **NL questions are limited to the fields of `query-schema.json`** (artists by kind, name, country, genre family, genre, begin/end year,
  label, plus relation predicates); `label` has no data yet (FR-021 limitation). Other questions get a polite "cannot express this"
  instead of a guess.
- **Keycloak login pages** get basic en/nl texts, not the Sonstellation look (theming on the BACKLOG).
- **Re-import imports notes only**; edits to frontmatter, facts, relations or file names are not read. A note deleted in Sonstellation
  after the export comes back as a conflict (its history is gone with it). Vaults exported before slice 3.10 have no `note_version` /
  `note_id`: a note that exists in Sonstellation then always compares as a conflict unless the texts are equal. ASP.NET Core spools a
  multipart upload over 64 KB to a temporary file while reading it (the archive's content is never written out). The import concurrency
  limit is per API instance. Text a person typed as
  `sonstellation&#58;note` in a note is read back as `sonstellation:note` when that note is edited in the vault.
- Signed-in journeys are not tested in CI (D-34).
- **After "delete my account" the Keycloak user stays until an administrator removes it (D-42)**; signing in again in that window starts a
  new, empty account.
