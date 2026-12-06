# 0017 — Discogs credits from the monthly CC0 dumps

- **Status:** Accepted (2026-12-05; D-27 by the user, the design choices below by Claude)
- **Date:** 2026-12-05
- **Decision makers:** the user (product owner: D-27, D-31), Claude (proposal and design)
- **Related:** D-01, D-27, D-31; R-02, R-03, R-04, R-05; FR-020 (Credits lens), FR-042; ADR 0008 (licensing, confidence-rules.v1), ADR 0014
  (pipeline pattern)

## Context

- The Credits lens has 11,170 MusicBrainz credit relations on the full dump: too thin to explore (plan, slice 2.8).
- D-27: Discogs comes in Phase 2 as the last data slice, from the **dumps only** (no API: its Restricted Data has a revocable licence).
- **Licence re-checked on 2026-12-05** at [data.discogs.com](https://data.discogs.com/): *"This data is made available under the CC0 No Rights
  Reserved license"*. The December dump is `discogs_20261201_*`: artists 480 MB, labels 88 MB, masters 609 MB, releases 10.6 GB (gzipped XML).
- A release lists its artists, release-level credits (`extraartists`: artist id, name, role) and track-level credits. Roles are free text from
  a long Discogs vocabulary, several per field, with details in brackets ("Guitar [Lead], Vocals").
- D-31 (user, 2026-12-05): ListenBrainz is **not** in this slice. It has no downloadable similar-artists dataset (checked 2026-12-05: neither
  the ListenBrainz dumps nor the MetaBrainz derived dumps have one); only the labs endpoint, which is not declared ready for external use.

## Options

### A — Resolve through MusicBrainz's Discogs links, aggregate credits to artist level (chosen)
Stream the releases dump, keep only credits whose two artists the catalog knows by their Discogs id, and aggregate them per artist pair.

### B — Import Discogs artists as new catalog artists
More coverage, but it needs fuzzy entity resolution against MusicBrainz (R-04 forbids automatic merges) and doubles artists.

### C — Store every release credit as its own relation
Faithful, but tens of millions of edges between the same pairs; the graph and the sky would be dominated by pressings and reissues.

## Decision

1. **Option A**, pipeline `dc-pipeline-v2` in the ADR 0014 pattern: prepare (identifier map) → stage (stream, filter) → project → apply
   (generated, scoped to `source = 'Discogs'`) → finalise. Run it after a MusicBrainz import.
2. **Entity resolution (R-04): identifiers only.** A Discogs artist id resolves when exactly one catalog artist links to
   `discogs.com/artist/<id>` in MusicBrainz; an id linked from two artists resolves to nobody. "Various" (194) is never an artist, and
   neither are MusicBrainz's special-purpose artists (`[unknown]`, `[traditional]`, … and Various Artists).
3. **Which credits (rule `discogs-credit-role-v1`, `DiscogsCreditRole`):** each role in a field is classified on its own. Artwork,
   photography, liner notes, mastering and cutting, management and business, companies, crew, film and "other" give nothing. Production
   and remixing give `producer`; engineering, recording and mixing `engineer`; writing, composing, lyrics and arranging `writer`; anything else
   (instruments, vocals, featuring, conducting) `performer`.
4. **Aggregation:** one `credit` relation per (credited artist, release artist, category), from the credited artist to the release's
   artist, as MusicBrainz's own credits. Track credits go to the track's artists, or the release's when the track names none. A work counts
   once however many pressings it has (master, else release). The period runs from the first to the last release year; undated releases do
   not count towards it.
5. **Filters (rule `discogs-credit-filter-v1`, added after the first full-dump run; Claude):**
   - (a) no credit on a release dated after the credited artist's end year — on the first run 1.57 M relations were such, 1.31 M of them
     composers as "writer" on recordings made long after their death (repertoire, not collaboration) and the rest reissues after a split;
   - (b) no credit between a pair that MusicBrainz already links by `member_of` (either way round): a member credited on their own band's
     releases says nothing new.
6. **Facts (R-02, ADR 0008):** source `Discogs`, licence `CC0-1.0`, confidence **0.8** (confidence-rules.v1), record id
   `artist/<credited>/<category>/artist/<main>` (the lowest Discogs ids of the pair), id `RelationId.For(Discogs, record id, credit)`. The
   evidence columns stay empty: they describe relations derived from other relations; the role rule version is part of the pipeline version.
7. **Version (R-03):** `dc-<dump date>-<first 16 hex of the SHA-256 of the file as read>.<pipeline hash>`; a second run of the same file
   changes nothing.

## Consequences

- **Positive:**
  - The Credits lens gets real depth from a CC0 source without new entity-resolution risk.
  - Attribution needs nothing new: CC0 gives a courtesy credit, and each edge carries its source and licence (FR-042).
- **Negative:**
  - Only artists MusicBrainz links to Discogs take part (1.3 M Discogs links on the full dump).
  - A MusicBrainz import that changes Discogs links leaves Discogs relations stale until the Discogs pipeline runs again.
  - The 10.6 GB dump is streamed once per run (tens of minutes).
  - Writer credits on cover versions connect a songwriter to every act that recorded the song, so routes get much shorter: Bo Diddley →
    Queens of the Stone Age is now 2 hops (Bo Diddley wrote songs the Dwarves recorded; the Dwarves share members with QOTSA) instead of 4.
    **Amendment 2026-12-06 (D-33, Phase 2 gate):** `path-rule-v2` leaves Discogs writer credits out of a route unless the user switches
    them on (`writerCredits=true`, chip on the path page); performer, producer and engineer credits stay. On the 50 fixed pairs
    connectivity stays at 46, routes get slightly longer (3 hops: 21, 4 hops: 14). *Surprise me* still walks every credit.
- **Measured on the full dump (2026-12-06, after a rebuild of the local database):** filters v1 keep **12,385,481** relations (performer
  5,387,263; writer 3,699,511; producer 1,909,319; engineer 1,389,388) of the 14,280,174 the first run made; 14 min for the first run,
  10.7 min for the second, which changed nothing (same data version). k6 with the credits loaded: neighbourhood p95 23 ms, filtered 24 ms,
  artist 16 ms, search 78 ms, surprise 355 ms, paths 215 ms (all within D-21).

## Known limitations

- The role rule is a keyword classifier over an open vocabulary: an unusual non-musical role may count as a performance. Tests pin the
  common ones; widen the rule (new version) when the data shows misses.
- Labels (for the FR-021 label filter) are not imported yet.
- Duplicate pairs: a pair credited by both MusicBrainz and Discogs shows two `credit` relations (one per source).
