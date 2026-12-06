# 0008 — Data licensing per source

- **Status:** Accepted (Phase 0 gate, 2026-12-04)
- **Date:** 2026-12-04
- **Decision makers:** the user (product owner), Claude (proposal)
- **Related:**
  - Decisions: D-01 (non-commercial, all sources allowed; Last.fm only after its own ADR — this one), D-05.
  - Brief: §4, R-01…R-05, FR-040…FR-042, NFR-07.
  - ADRs: 0011, 0014; `docs/domain-model.md` (`Source`, `License`, `Confidence`).

## Context

Every stored fact carries its source and licence, and attribution is rendered where required (NFR-07, R-02). Licence-incompatible data is
never mixed into outputs that would violate the licence (R-05). The launch is **non-commercial** (D-01). This ADR records what each source
allows, the conditions under which we use it, and how confidence is assigned.

**This is not legal advice.** The licences below were checked on 2026-12-04 from the sources linked. **Assumption:** these terms still apply
when an ingest pipeline for the source is built. Each pipeline's ADR or README re-checks its source's terms and records the date.

### Facts per source

| Source | Licence / terms found | Source |
|---|---|---|
| **MusicBrainz** — core data (artists, groups, relations, releases, recordings, labels, URLs) | **CC0 1.0** | [MusicBrainz Database docs](https://musicbrainz.readthedocs.io/en/latest/musicbrainz_database/index.html), [About / Data licence](https://musicbrainz.org/doc/About) |
| MusicBrainz — supplementary data: **tags, genres, ratings**, annotations, edit history, derived dumps | **CC BY-NC-SA 3.0** | same; [JSON data dumps](https://wiki.musicbrainz.org/Development/JSON_Data_Dumps) |
| MusicBrainz — **Live Data Feed (replication packets)** | **CC BY-NC-SA 3.0**; commercial use via MetaBrainz | [MusicBrainz Database](https://mb.videolan.org/doc/MusicBrainz_Database) |
| MusicBrainz web API | ~1 request/s, meaningful User-Agent; gap-filling only (brief §4) | brief §4 |
| **Wikidata** | **CC0** (structured data) | brief §4; Wikidata licensing |
| **Wikipedia** text | **CC BY-SA 4.0** (new edits; older text BY-SA 3.0): credit, link to the licence, indicate changes, share-alike for adaptations | [CC: Wikipedia moves to 4.0](https://creativecommons.org/2023/06/29/wikipedia-moves-to-cc-4-0-licenses/), [Terms of use CC 4.0 FAQ](https://meta.wikimedia.org/wiki/Terms_of_use/Creative_Commons_4.0/FAQ) |
| **ListenBrainz** | Listens data published **CC0**; **no explicit licence found for similar-artist datasets** | [ListenBrainz data dumps](https://listenbrainz.readthedocs.io/en/latest/users/listenbrainz-dumps.html), [MetaBrainz derived dumps](https://metabrainz.org/datasets/derived-dumps) |
| **Discogs** monthly data dumps | **CC0** | [Discogs API Terms of Use](https://support.discogs.com/hc/en-us/articles/360009334593) |
| Discogs API | CC0 data plus **Restricted Data** under a limited, revocable licence; API Terms of Use (updated 27 May 2025) | same |
| **Cover Art Archive** | **No blanket licence**: images remain copyrighted by their owners; takedown on request | [coverartarchive.org](https://coverartarchive.org/), [MusicBrainz: Cover Art Archive](https://musicbrainz.org/doc/Cover_Art_Archive) |
| **Last.fm** API | **Non-commercial use only** (clause 2.3); commercial/research needs an agreement; breach ends access (clause 3.2). Attribution expected (wording to verify in the full terms) | [Last.fm API Terms of Service](https://www.last.fm/api/tos) |
| **Spotify** embeds | Spotify Developer Terms + Developer Policy (updated 15 May 2025); Widget Terms of Use for embeds | [Developer Terms](https://developer.spotify.com/terms), [Developer Policy](https://developer.spotify.com/policy/), [Widget Terms](https://developer.spotify.com/documentation/embeds/terms) |
| **YouTube / Deezer** embeds | Not verified in this round (YouTube API Services Terms; Deezer widget terms) | to verify before Phase 1 embeds |

## Options

### A — Licence-aware store with per-source rules and deterministic enforcement
- Every row carries `source` and `license`.
- A **licence policy** (code + a versioned table) decides per output channel what may be shown, exported or sent to AI, and which attribution
  is required.
- Sources are enabled per pipeline after their terms are recorded here.

### B — Only CC0 sources (MusicBrainz core, Wikidata, Discogs dumps, ListenBrainz listens)
- No attribution or share-alike obligations.
- But no bios (Wikipedia), no genres/tags (MusicBrainz CC BY-NC-SA, needed for node colour FR-012), no cover art and no Last.fm.

### C — Use everything with a generic footer "data from …"
- The least work.
- But it fails R-05 and per-fact attribution (FR-042), and it is unsafe for share-alike text and per-image cover rights.

## Evaluation

| Criterion | A — licence-aware + policy | B — CC0 only | C — generic footer |
|---|---|---|---|
| Determinism | + policy is a pure function of (source, licence, channel) | + | 0 |
| Technology independence | + policy in domain, no vendor | + | + |
| Modularity | + one `LicensePolicy` component | + | − |
| Coupling | + channels ask the policy; sources unaware of channels | + | − |
| Idempotency | + licence stored per row by ingest; re-import same state | + | 0 |
| Security | + (compliance) Critical-tier tests | + | −− |
| Scalability | 0 a column per row | + | + |
| Observability | + attribution coverage metric | 0 | − |
| Testability | + MC/DC on the policy | + | − |
| Maintainability | 0 a table to keep current | + | − |
| Operational complexity | 0 | + | + |
| TCO | 0 | + but product loses FR-012/FR-040 | − (legal risk) |

## Decision

1. **Option A.** Every catalog row and every `Relation` stores `source`, `source_record_id`, `license`, `import_run_id` (R-02).
2. **Use per source (non-commercial launch, D-01):**

| Source | Used for | Conditions |
|---|---|---|
| MusicBrainz core (CC0) | Core graph (P1) | Full dump + **replication packets** (CC BY-NC-SA: allowed while non-commercial). No web crawling; API only for gap-filling at ≤ 1 req/s with a `Sonstellation/<version> (<contact URL>)` User-Agent (contact is a project URL, not a personal e-mail). |
| MusicBrainz tags/genres (CC BY-NC-SA 3.0) | Genre families (FR-012), filters | Attribution "Genres: MusicBrainz (CC BY-NC-SA 3.0)". **Share-alike:** derived genre data published by us (API, exports) carries the same licence. **Must be dropped or re-licensed before any commercial launch.** |
| Wikidata (CC0) | Influences, identifiers, Wikipedia links, genres | Attribution as courtesy. |
| Wikipedia (CC BY-SA 4.0) | Bio text (FR-040), grounding snippets (AI-02) | Stored with `revision_id`, language, URL. **Shown with** title, link to the article (revision), "CC BY-SA 4.0" with a licence link, and "excerpt/shortened" when we truncate. **Share-alike:** any text *derived* from it (an AI bio summary) is published under CC BY-SA 4.0 with the same attribution; narration that uses snippets carries the attribution of every snippet used. Never mixed into outputs under a more restrictive licence. |
| ListenBrainz | `similar_to` (P2) | Allowed (amendment 2026-12-05, user decision D-26). Attribution "ListenBrainz"; re-review before any commercial use. |
| Discogs dumps (CC0) | Deep credits (P2) | Dumps only; **no API** (Restricted Data). |
| Cover Art Archive | Cover images (FR-040) | **Hotlinked, never stored or re-hosted**; shown at thumbnail size with "Cover: Cover Art Archive" and a link; a per-release **suppress list** (admin) honours takedown requests within one working day. |
| Last.fm | Tags/similarity (optional, P2+) | **Only while non-commercial**; API calls cached within the terms' limits; attribution "Powered by Last.fm" with a link on every surface that shows Last.fm data (wording to be checked against the full terms before use); marked `NonCommercialOnly` so the policy removes it automatically if the commercial flag is ever set. |
| Spotify / YouTube / Deezer | Embeds (FR-041), Spotify playlist export (FR-095) | Official embed players only, ids from MusicBrainz URL relations. **Not data sources**. Spotify's Developer Policy restrictions on combining Spotify content with other services must be checked before showing a Spotify embed next to another service's player (open item). YouTube/Deezer terms to be verified before Phase 1 embeds. |

3. **Confidence rules (R-02), versioned as `confidence-rules.v1`:**
   - MusicBrainz relation: **1.0** (curated, sourced edits). 0.9 if the relation has the *"ended"* flag without dates (period uncertain).
   - Wikidata statement: **0.9** with a reference, **0.7** without.
   - Discogs credit: **0.8**.
   - ListenBrainz similarity: the dataset's score normalised to 0–1, capped at **0.8** (it is an opinion).
   - Last.fm similarity: normalised match × **0.7**.
   - Derived relation (side/solo project): the **minimum** of its evidence.

   The rules are documented in code (`ConfidenceRules`), tested per branch, and their version is stored with each import run.
4. **Licence policy (Critical tier, R-05).**
   - `LicensePolicy.Decide(source, license, channel)` returns `{ allowed, attributionText, licenseUrl, shareAlike }`.
   - Channels: `UiDisplay`, `ApiResponse`, `ObsidianExport`, `AiPrompt`, `PlaylistExport`.
   - The policy is a pure function with MC/DC-designed tests and a mutation-testing gate.
   - Every API response that contains facts includes an `attributions[]` block computed by the policy (FR-042). The UI renders it per fact
     category.
5. **A global setting `commercialMode`** (default `false`). When `true`, the policy refuses every `NonCommercialOnly` source and every
   CC BY-NC-SA dataset (MusicBrainz tags/genres, replication packets, Last.fm). Turning it on is a deliberate admin action with a confirmation.

## Consequences

- **Positive:**
  - Compliance is checked by code, not by memory.
  - A later commercial switch is a visible, testable change, not a rewrite.
- **Negative:**
  - The non-commercial share-alike data (genres) makes FR-012 colours depend on a CC BY-NC-SA source. A commercial launch needs another genre
    source (Wikidata genres, CC0) or a MetaBrainz agreement.
  - Hotlinked cover art depends on the Cover Art Archive being available.
- **Next:**
  - Phase 1: `Source`/`License` seed rows, `LicensePolicy` with tests, and attribution in the neighbourhood and artist responses.
  - Phase 2: ListenBrainz and Discogs pipelines (after the open items).
- **Open items:**
  - the Spotify Developer Policy on combining services;
  - YouTube and Deezer embed terms;
  - the exact Last.fm attribution wording.

## Known limitations

- Per-image rights of Cover Art Archive images cannot be checked automatically. We rely on the archive's display practice and on takedown.
- Licence versions change (Wikipedia mixes BY-SA 3.0 and 4.0 text). We record 4.0 for new revisions and keep the revision id so the exact
  terms can be traced.
- This ADR does not cover the users' personal data (see ADR 0011 and NFR-06).

## Amendment (2026-12-05): ListenBrainz similar artists allowed (D-26 revised)

The user decided that the "Open source" statement on listenbrainz.org is enough. It says the music and listen data its users contribute "is all
open source", which anyone may "copy and modify … for their own use". The user takes this as permission for this non-commercial project
(D-01). Claude checked the ListenBrainz docs, the dumps directory and its `labs/` folder on 2026-12-05 and found no formal licence for the
similar-artists data. So the facts carry a licence id of their own, `listenbrainz-open-data`, that points to that statement and shows
"ListenBrainz" as the attribution. Before any commercial launch this must be re-reviewed, preferably with written confirmation from
MetaBrainz.

