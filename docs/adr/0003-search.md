# 0003 — Search: PostgreSQL full-text + `pg_trgm` behind `IArtistSearch`

- **Status:** Accepted (Phase 0 gate, 2026-12-04)
- **Date:** 2026-12-04
- **Decision makers:** the user (product owner), Claude (proposal)
- **Related:** FR-001, NFR-01, NFR-02; D-15; ADR 0002; kit rule 19

## Context

- FR-001 asks for one search field with typeahead across artists (persons and groups), with disambiguation (country, years active, genre) for
  duplicate names.
- The brief (§6.1) asks to start with PostgreSQL full-text and trigram search behind a port, and to write an ADR for a dedicated engine if needed.
- Kit rule 19 says: choose the technique by the business case. Its in-memory fuzzy search (technique D) is "only for a bounded set" (ScreenFabric:
  ~45–80 k names, ~185 MB).
- **Assumption:** MusicBrainz has about 2.5 M artists plus aliases and sort names, which is well beyond that bound.

Search needs:
- **prefix typeahead** while typing ("king" → King's X, King Crimson);
- **typo tolerance** ("Quens of the stone age");
- **accent folding** ("Motorhead" = "Motörhead", "Bjork" = "Björk");
- **aliases** (MusicBrainz artist aliases and sort names);
- a **deterministic ranking** that puts the well-known artist first among duplicates.

PostgreSQL facts:
- `pg_trgm` provides trigram similarity, the `%` / `<%` / `<<%` operators and GIN/GiST index support for similarity and `LIKE`/`ILIKE`
  ([pg_trgm docs](https://www.postgresql.org/docs/current/pgtrgm.html)).
- `unaccent` removes diacritics. It is not `IMMUTABLE` by default, so an index needs an immutable wrapper function
  ([unaccent docs](https://www.postgresql.org/docs/current/unaccent.html)).
- Full-text search uses `tsvector`/`tsquery` with prefix matching (`:*`) ([text search docs](https://www.postgresql.org/docs/current/textsearch.html)).

## Options

### A — PostgreSQL: normalised name table, trigram GIN index, prefix + similarity, ranked with prominence
### B — Dedicated search engine (OpenSearch / Meilisearch / Typesense)
### C — Kit technique D: in-memory fuzzy index in the API process

## Evaluation

| Criterion | A — PostgreSQL FTS + trigram | B — dedicated engine | C — in-memory fuzzy |
|---|---|---|---|
| Determinism | ++ explicit `ORDER BY` with a final MBID tie-break | 0 relevance scoring can shift between engine versions | + deterministic, but rebuild-dependent |
| Technology independence | + behind `IArtistSearch`; standard SQL plus two contrib extensions | − engine-specific query DSL | + own code |
| Modularity | + Search module reads `catalog` names only | + | + |
| Coupling | + same data version as the graph (one store) | − index must be kept in sync with the catalog per data version | − in-process memory coupled to the API |
| Idempotency | ++ index rebuilt from the same rows gives the same results | 0 re-index jobs needed | + |
| Security | ++ no extra service | − extra service, extra credentials | + |
| Scalability | + GIN trigram scales to millions of short strings | ++ | −− ~2.5 M names × aliases in every API instance's memory; violates kit rule 19 |
| Observability | ++ in the same DB traces | 0 another exporter | + |
| Testability | ++ Testcontainers PG with fixtures | − extra container, slower tests | + |
| Maintainability | ++ | − | − custom index code |
| Operational complexity | ++ none extra | −− cluster/service to run and back up | − start-up index build of minutes |
| TCO | ++ | −− | − memory cost per instance |

## Decision

**Option A.** Search goes through the port `IArtistSearch.SearchAsync(SearchQuery, CancellationToken)`. The PostgreSQL adapter lives in
`Sonstellation.Infrastructure.Persistence.Search`.

1. **Table `catalog.artist_name`:** one row per searchable name: the name, the sort name and each alias, with the locale of the alias.
   Columns: `artist_id`, `name`, `normalized` (lower case, unaccented via an immutable wrapper `catalog.f_unaccent`, punctuation and `the `
   prefix folded), `kind` (`name` / `sort_name` / `alias`). Ingest fills it (ADR 0014).
2. **Indexes:** a GIN `gin_trgm_ops` index on `normalized`, and a B-tree `text_pattern_ops` index on `normalized` for pure prefix matches.
3. **Query (≥ 2 characters, normalised the same way):**
   - candidates = prefix matches ∪ trigram matches (`normalized % q`, similarity threshold configurable, default 0.3);
   - one row per artist (best matching name);
   - limit 10 (max 25).
4. **Deterministic ranking:**
   - exact normalised match first;
   - then prefix match;
   - then trigram similarity desc (rounded to 3 decimals so floating-point noise cannot reorder);
   - then prominence desc (ADR 0002 / domain model);
   - then MBID asc.

   The ranking is a named function, tested with fixtures.
5. **Disambiguation payload per hit (FR-001):** kind (person/group), country, life span years, primary genre family, MusicBrainz
   disambiguation comment.
6. **Validation:** the query string is at most 100 characters. Control characters are refused. The endpoint is rate-limited (NFR-05).
7. Search shares the `DataVersion` of the catalog. Responses carry an ETag and cache headers.

Kit rule 19 reasoning: of the four techniques (LIKE, search field, full text, fuzzy), only full text with trigram similarity fits an unbounded,
growing set of names that need typo tolerance. Rule 19's *open topic* is exactly this: full text that behaves like fuzzy search without holding
everything in memory. From the fuzzy-search reference we reuse the *name preparation* (accent folding, punctuation and article folding).

## Consequences

- Positive:
  - no extra service;
  - search is consistent with the graph's data version;
  - fixtures make ranking tests exact.
- Negative:
  - Trigram similarity is weaker than a tuned engine for multi-word relevance and for transliteration (Cyrillic, Japanese names via aliases only).
  - The GIN index adds storage. **Assumption:** a few GB on the full dump.
- Next: search scenario 5 in the benchmark plan of ADR 0002 (typeahead p95 target **assumed** < 100 ms warm). A fixture test set with typo,
  accent, alias and duplicate-name cases.
- Revisit trigger: typeahead p95 above target after tuning, or relevance complaints that ranking rules cannot fix → a new ADR for option B.

## Known limitations

- Search covers artists only (FR-001). Releases and labels are a later extension of the same pattern.
- No language-specific stemming. That is intentional for names; it would matter only for bio text search, which is out of scope.

## Amendment 2026-12-04 — search-ranking-v2 (measured on the full dump)

- **Context.** On the full MusicBrainz dump (3.06 M artists, 5.08 M search terms) v1 met the target for specific input but not for short,
  common input: `King's X` ≈ 220 ms, `nirv` ≈ 170 ms, `the` ≈ 1.4 s warm (local Docker, Release API). The cause is unbounded candidate sets:
  `the` matches 434 k terms by prefix or trigram, and every one is scored and sorted (`EXPLAIN ANALYZE`, 2026-12-04). Two implementation
  faults made it worse: (1) EF Core folded the unnamed `HasIndex(x => x.Normalised)` calls into **one** index, so the prefix
  (`text_pattern_ops`) index never existed; (2) the query normalised its input inside the SQL, so the planner could not treat the pattern as
  a constant and fell back to sequential scans. Fixed: named indexes (migration `SearchIndexesNamed`), and the input is normalised first by
  the same SQL expression and then bound as a value.
- **Decision (Claude, recorded; changeable).** Terms carry `notable` = the artist is in the top 5 % by prominence-v1 (≈ 153 k artists).
  Two partial indexes (prefix `text_pattern_ops`, trigram GIN) cover notable terms only. A query takes **exact matches from all terms**
  (equality is cheap, so a less prominent exact namesake is never hidden), and **prefix/trigram candidates from notable terms**; only when that
  gives fewer hits than asked does it repeat over all terms. The order within a result is the v1 rule (score, prominence, MBID).
- **Determinism.** Still a pure function of the data version and the request: `notable` is computed at ingest from the versioned prominence.
- **Trade-off.** For common input a less prominent *prefix/typo* match ranks below the limit when enough notable matches exist — which is
  what the v1 order would have done anyway (prominence breaks ties), except for prefix scores that differ by similarity. Accepted for
  typeahead; the full result over all terms is one refinement keystroke away.
- **Measured after the change** (k6 v2.4.0, pinned digest, `perf/k6/explore.js`, 4 + 4 VUs, 60 s, local Docker, Release API, 2026-12-04):
  search p95 **60 ms**, neighbourhood p95 **21 ms** (500 random prominent seeds), 25,989 requests, 0 failures, max 728 ms (first touches).
  Single requests: specific names ≈ 15 ms, `the` / `a` / `nirv` ≈ 80–120 ms. NFR-01 (< 200 ms warm) met; the ADR's own assumed < 100 ms
  typeahead target is met at p95 but not for every one-letter query.
