# Domain model

Phase 0 deliverable (brief §8). This is the **language of the domain**, independent of storage: the C# records live in
`backend/src/Sonstellation.Domain` and have no dependency on PostgreSQL, ASP.NET Core or any AI SDK (ADR 0001, enforced by architecture tests).
Storage mapping is in ADR 0002. Terms follow `docs/Terminology.md` (code in American English, D-14).

Legend: **Decision (Claude)** = chosen by Claude during Phase 0, open to change at the gate.

## Overview

```mermaid
classDiagram
  direction LR
  class Artist { Mbid Id; ArtistKind Kind; string Name; string SortName; string? Disambiguation; CountryCode? Country; LifeSpan LifeSpan; GenreFamily? PrimaryGenreFamily; Prominence Prominence }
  class Person
  class Group
  Artist <|-- Person
  Artist <|-- Group
  class Relation { RelationId Id; RelationType Type; EntityRef From; EntityRef To; Period Period; SourceId Source; string SourceRecordId; LicenseId License; Confidence Confidence; ImportRunId ImportRun; Evidence? Evidence }
  class ReleaseGroup { Mbid Id; string Title; ReleaseKind Kind; PartialDate? FirstReleased }
  class Release { Mbid Id; Mbid ReleaseGroup; string Title; CoverArt? Cover }
  class Recording { Mbid Id; string Title; Duration? Length }
  class Label { Mbid Id; string Name; CountryCode? Country; LifeSpan LifeSpan }
  class Source { SourceId Id; string Name; LicenseId License; string AttributionText; Uri Homepage }
  class ImportRun { ImportRunId Id; SourceId Source; string SourceVersion; ImportRunState State; Counts Counts }
  class TextSnippet { EntityRef Subject; SourceId Source; string Language; string RevisionId; string Text }
  class ExternalLink { EntityRef Subject; LinkKind Kind; Uri Url; SourceId Source }
  Relation --> Source
  Relation --> ImportRun
  Artist "1" -- "*" Relation : from/to
  ReleaseGroup "1" -- "*" Release
  TextSnippet --> Source
```

## Catalog (the source graph — read model, written only by Ingest)

| Type | Fields | Rules |
|---|---|---|
| `Mbid` | `Guid Value` | The MusicBrainz identifier; the public key of artists, releases, recordings, labels (kit rule 02: GUID keys outward). |
| `EntityRef` | `EntityKind Kind` (`Artist`, `ReleaseGroup`, `Release`, `Recording`, `Label`, `Relation`), `Guid Id` | Points at any node or edge; used by notes, personal links, trails and narration evidence. |
| `PartialDate` | `int Year`, `int? Month`, `int? Day` | MusicBrainz dates are often partial. Comparison by year is what the time slider needs (FR-030). |
| `Period` | `PartialDate? Begin`, `PartialDate? End`, `bool Ended` | Named predicate **`IsActiveIn(year)`**: `(Begin is null or Begin.Year <= year) and (End is null ? !EndedWithoutDate : End.Year >= year)` — the one place the "> 3 conditions" rule (brief §7) is applied for time. |
| `LifeSpan` | same as `Period` | For artists and labels. |
| `Artist` (abstract) | `Mbid Id`, `ArtistKind Kind` (`Person`, `Group`, `Orchestra`, `Choir`, `Character`, `Other`), `Name`, `SortName`, `Disambiguation?`, `CountryCode? Country`, `Area? BeginArea`, `LifeSpan`, `IReadOnlyList<GenreRef> Genres`, `GenreFamily? PrimaryGenreFamily`, `Prominence`, `Identifiers` (Wikidata QID, Discogs ID) | `Person` and `Group` are the two the brief names; orchestra/choir map to `Group` behaviour (they have members). Disambiguation data for FR-001: country, years active, genre. |
| `Prominence` | `double Score` (0–1), `string MetricVersion` | FR-012. **Decision (Claude):** a deterministic, versioned formula over counts in the graph (e.g. log-scaled number of releases + distinct relations + external links), normalised per data version. The exact formula is an ADR in Phase 1, with a test fixing the scores of the fixture set. No popularity data from Spotify/Last.fm unless an ADR allows it. |
| `GenreFamily` | enum-like value (`Rock`, `Metal`, `Punk`, `Pop`, `Electronic`, `HipHop`, `Jazz`, `Blues`, `Soul/RnB`, `Folk`, `Country`, `Classical`, `Reggae`, `Latin`, `World`, `Other`) | Node colour (FR-012). A versioned mapping table from MusicBrainz/Wikidata genres to families; deterministic tie-break (highest vote count, then alphabetical). |
| `ReleaseGroup` | `Mbid Id`, `Title`, `ReleaseKind Kind` (album, single, EP, …), `PartialDate? FirstReleased`, `ArtistCredit` | The **discography unit** in the side panel (FR-040). The brief's *Release* is shown per release group; individual releases carry cover art. **Decision (Claude).** |
| `Release` | `Mbid Id`, `Mbid ReleaseGroup`, `Title`, `PartialDate? Date`, `CountryCode? Country`, `CoverArt? Cover` | `CoverArt` = Cover Art Archive image id + whether display is permitted (§4: per-image rights). |
| `Recording` | `Mbid Id`, `Title`, `TimeSpan? Length`, `ArtistCredit` | Needed for credits (`credit` relations on recordings) and `featured_on`. |
| `Label` | `Mbid Id`, `Name`, `CountryCode?`, `LifeSpan` | Filter by label (FR-021). |
| `Relation` | `RelationId Id`, `RelationType Type`, `string? Role` (e.g. *producer*, *drums*), `EntityRef From`, `EntityRef To`, `Period Period`, `SourceId Source`, `string SourceRecordId`, `LicenseId License`, `Confidence Confidence`, `ImportRunId ImportRun`, `Evidence? Evidence` | **R-02**: every relation carries type, source, source record id, licence, confidence, valid from/to, import run. `RelationId` is **deterministic**: UUIDv5 over (source, source record id, type) so a re-import yields the same id (R-03, NFR-02). |
| `RelationType` | `MemberOf`, `SideProject`, `SoloProject`, `Collaboration`, `FeaturedOn`, `Credit`, `SimilarTo`, `InfluencedBy` | FR-011. `SimilarTo` is marked `IsOpinion` (rendered as glow, never a line). `InfluencedBy` comes from Wikidata (§4). |
| `Evidence` | `IReadOnlyList<RelationId> BasedOn`, `string RuleId`, `string RuleVersion` | For **derived relations**. MusicBrainz has no "side project" relation: **Decision (Claude):** `SideProject` and `SoloProject` are *derived* deterministically (e.g. group B is a side project of group A when a member of A was a member of B; a person's own artist credit is a solo project — **solo-project-v1 removed 2026-12-04 by user decision**, see BACKLOG solo-project-v2), with source `derived`, the evidence relations listed, and confidence = the minimum of the evidence. Rules are versioned and tested. |
| `Confidence` | `double Value` (0–1) | Documented rules per source in ADR 0008 (R-02). |
| `Source` | `SourceId Id` (`musicbrainz`, `wikidata`, `wikipedia`, `listenbrainz`, `discogs`, `coverartarchive`, `lastfm`, `derived`), `Name`, `LicenseId License`, `AttributionText`, `Homepage`, `TermsUrl`, `AllowedUses` | Attribution on every fact category (FR-042, NFR-07). |
| `License` | `LicenseId Id` (`CC0-1.0`, `CC-BY-SA-4.0`, `CC-BY-NC-SA-…`, `proprietary-terms`), `bool RequiresAttribution`, `bool ShareAlike`, `bool NonCommercialOnly` | R-05: licence enforcement is a Critical-tier rule. |
| `TextSnippet` | `EntityRef Subject`, `SourceId Source` (Wikipedia), `Language`, `RevisionId`, `Text`, `Uri Url`, `DateTimeOffset RetrievedAt` | Bio (FR-040) and grounding material (AI-02); CC BY-SA, so always shown with attribution and link. |
| `ExternalLink` | `EntityRef Subject`, `LinkKind Kind` (`Spotify`, `YouTube`, `Deezer`, `AppleMusic`, `Official`, `Wikipedia`, `Discogs`, …), `Uri Url`, `SourceId Source` | Embeds (FR-041, D-05) come from these MusicBrainz URL relations. |
| `ImportRun` | `ImportRunId Id`, `SourceId Source`, `string SourceVersion` (dump date / replication sequence), `string PipelineVersion`, `ImportRunState State` (`Requested` → `Processing` → `Completed` / `Failed`), `Counts` (inserted, updated, deleted, unchanged), `string InputChecksum`, timestamps, `string RequestedBy`, problems | Kit rule 17 state machine; transitions logged (ADR 0014). |
| `DataVersion` | `string Value` | A hash over the completed import runs in effect. Part of every ETag and of the narration cache key (NFR-02, AI-05). |

## Exploration (computed, not stored as entities)

| Type | Fields | Rules |
|---|---|---|
| `NeighborhoodQuery` | `Mbid Center`, `int Depth` (1–2), `RelationTypeSet Types`, `int? At` (year), `int Limit` (default 40, max configurable), `Lens` | Validated at the boundary; FR-013 cap. |
| `Neighborhood` | `ArtistSummary Center`, `IReadOnlyList<NodeSummary> Nodes`, `IReadOnlyList<RelationSummary> Edges`, `IReadOnlyList<Cluster> Clusters`, `DataVersion` | **Deterministic ordering**: prominence desc, then MBID asc. Clusters: "+N more {type}" per relation type over the cap. |
| `PathQuery` / `PathResult` | from, to, types, at, max hops; result: `PathId` (hash of query + data version), hops (relation ids), alternatives | FR-050: breadth-first search, deterministic tie-break (fewest hops, then lowest sum of `1 − confidence`, then lexicographic MBID sequence). |
| `ExplorationState` | center, expanded nodes, lens, filters, year, path, seed | FR-070: serialised into the URL by the frontend; the API is stateless. |
| `SurpriseQuery` | `Mbid From`, `long Seed` | FR-060: seeded choice at distance 2–4; same seed + data version → same target. |

## Narration and NL query (Phase 2/3)

| Type | Fields | Rules |
|---|---|---|
| `GroundingBundle` | relations (with sources), text snippets, path; **no personal data** unless `AiConsent` (ADR 0011) | AI-02. Built by deterministic code with a field allow-list. |
| `NarrationSegment` | `string Text`, `IReadOnlyList<RelationId> EvidenceRelationIds` | Segments without valid evidence are dropped (AI-02, AI-07). |
| `NarrationRecord` | cache key, input hash, model id, prompt version, data version, language, segments, validation result, tokens, latency | AI-05, AI-08. Cache key = hash(path/relation ids + data version + model + prompt version + language). |
| `InterpretedQuery` | the JSON object of `contracts/query-schema.json` | AI-04: validated before execution; whitelist of fields/operators; max result size and time-out. |

## Personal layer (schema `personal`, owner-scoped, row-level security)

| Type | Fields | Rules |
|---|---|---|
| `User` | `UserId Id` (internal GUID), `OidcIdentity` (issuer + subject), created at, `AiConsent?` | Data minimisation (NFR-06, slice 3.1): no display name and no e-mail — with e-mail as the Keycloak user name, the token's user name *is* the address; the web tier shows what the session carries. First signed-in request creates the row (`personal.user_account`). Delete-my-account removes every owned row (hard delete). |
| `Trail` | `TrailId`, owner, started at, last step at, step count, kept map id, `IReadOnlyList<TrailStep>` (ordinal, `EntityRef`, lens, year, at) | Saved automatically (FR-091), rule **trail-session-v1** (slice 3.2): a signed-in visit to an artist page continues the latest trail unless that trail was kept as a map, has 500 steps, or its last step is more than 30 minutes old; the same artist twice in a row is one step. Steps of one person are serialised (advisory lock), so ordinals have no gaps. Rule **trail-retention-v1** (NFR-06, D-38): a trail not kept as a map is deleted 90 days after its last step, with its steps, by a daily idempotent job (time injected). |
| `Map` | `MapId`, owner, name (1–100), description (≤ 1,000), version, `IReadOnlyList<MapNode>` (ordinal, `EntityRef`; ≤ 200 distinct artists), visibility (`Private`, `SharedLink`), share token | A trail can be kept as a map once (its distinct artists in first-visit order, FR-091); deleting the map deletes that trail. Name and description refuse control and text-direction characters (line breaks and tabs allowed in the description). Changes carry the loaded version (stale → 409). The view adds the catalogue relations among the map's artists (all types, writer credits included; ≤ 500, `relationsComplete` says when the cap or the 20,000-row read budget cut it short). Drawn with **map-layout-v1** (sunflower spiral in map order, first artist in the middle). **D-41 share link:** 16 random bytes, base64url (22 characters); sharing again keeps the token, revoking clears it at once. |
| `Note` | `NoteId`, owner, `EntityRef Target` (artist, release group, relation), Markdown body, version, created/updated | FR-092, rule `note-v1`. One per owner and target; every save adds a `note_version` row (history), deleting the note deletes its history. Forced RLS; a share viewer reads only the owner's artist notes on that map's artists. |
| `PersonalLink` | `PersonalLinkId`, owner, artist pair (canonical order), label | FR-093, rule `personal-link-v1`: **never** a `Relation`; a different type and table so it cannot be merged into the source graph by construction (architecture rules 4b/4c). Undirected; artists only in Phase 3; shown on every map holding both ends, and on such a map when shared. |
| `Tag`, `Favorite` | owner, name + case-insensitive key / artist | FR-094, rule `tag-v1`. Artists only in Phase 3; a tag without artists is removed; never shown on a shared map. |
| `AiConsent` | granted at, revoked at, scope (`Notes`, `PersonalLinks`) | FR-111. |

Owner scoping is enforced twice (brief §6.1): every use case checks rule `owner-access-v1` (`OwnerAccess.Allows`: signed in × caller id ×
owner) and its repository takes the caller's `UserId` (domain/application layer), and PostgreSQL row-level security is **forced** on every
personal table with a policy on `owner_id = personal.current_user_id()` (database). The API reaches the schema only through
`PersonalSession`: one transaction per unit of work, `set_config('app.user_id', …, true)` and `SET LOCAL ROLE sonstellation_personal` — a
non-login role that is no superuser, owns nothing and cannot bypass RLS (slice 3.1; the API's own login is the image superuser locally, which
would bypass every policy). Critical tier, MC/DC tests; RLS proven on Testcontainers.

Two narrow non-owner readers exist (slice 3.2), each its own `PersonalSession` mode with its own policies: a **share viewer**
(`app.share_token`) sees exactly the one map with that token and its nodes — no trails, no other maps, no account; the API answer carries
neither the owner nor the map id — and the **trail retention** job (`app.purpose = trail-retention`, `app.retention_cutoff`) may read and
delete only trails that were never kept and whose last step is older than the cut-off (steps follow by cascade). Map nodes and trail steps
reference their parent by `(id, owner_id)`, so a row can never hang under someone else's map or trail.

## Administration (schema `admin`)

| Type | Fields | Rules |
|---|---|---|
| `AdminSetting` | key, typed value (JSON), updated by, updated at | FR-110: AI provider/model, global monthly cap, per-user quotas, node cap. History + audit. |
| `ExternalCredential` | service (`anthropic`, `openai-compatible`, `spotify`, `youtube`, `discogs`, `lastfm`), encrypted value, hint (last 4 of long secrets), updated by/at | D-08: write-only, never returned, never logged. |
| `AiUsage` | user (or anonymous bucket), day, kind (narration, query), tokens in/out, estimated cost | NFR-08 quotas, deterministic accounting. |
