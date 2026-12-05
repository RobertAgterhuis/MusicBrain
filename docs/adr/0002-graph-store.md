# 0002 — Graph store: PostgreSQL behind `IGraphReadModel`, with a benchmark plan

- **Status:** Accepted (Phase 0 gate, 2026-12-04)
- **Date:** 2026-12-04
- **Decision makers:** the user (product owner), Claude (proposal)
- **Related:** NFR-01, NFR-02, R-02, R-03, FR-010, FR-013, FR-030, FR-050; D-11, D-15; ADR 0001, 0003, 0014; kit rules 02, 11, 18

## Context

- The brief (§6.1) asks to start with PostgreSQL behind a port `IGraphReadModel`, with an ADR containing a benchmark plan, and to move to a
  dedicated graph database only if NFR-01 cannot be met.
- NFR-01: neighbourhood API p95 < 200 ms warm, < 800 ms cold.
- MusicBrainz ships as a PostgreSQL database. Its core data (`mbdump.tar.bz2`) is CC0; the derived, edit, editor and stats dumps and the
  live-feed replication packets are CC BY-NC-SA 3.0. Sources: [MusicBrainz Database / Download](https://musicbrainz.readthedocs.io/en/latest/musicbrainz_database/download.html),
  [Live Data Feed](https://musicbrainz-docs-development.readthedocs.io/en/latest/products/live_data_feed.html).
- Replication packets are published hourly, and a mirror applies them to stay about an hour behind
  ([Replication Mechanics](https://musicbrainz-docs-development.readthedocs.io/en/latest/musicbrainz_database/replication_mechanics.html)).
- The MusicBrainz schema is normalised for editing: relations are spread over `l_<entity>_<entity>` tables with `link`, `link_type` and
  `link_attribute`. A neighbourhood query against it joins many tables.
- PostgreSQL 18 is the current major version (released 2025-09-25; 18.6 on 2026-08-13)
  ([release notes](https://www.postgresql.org/docs/current/release-18.html)).
- Apache AGE (openCypher on PostgreSQL) 1.7.0 (21 Jan 2026) has a PG 18 build; there is no upgrade path for its PG 18 1.7.0
  ([AGE release notes](https://age.apache.org/release-notes)). It is not available on every managed PostgreSQL service.
- D-11: the full MusicBrainz dump runs locally; CI uses fixtures.

**Assumptions:**
- About 2.5 M artists and tens of millions of relations including recording-level credits. This must be measured at the first import.
- The degree distribution is heavy-tailed. "Supernodes" exist: session musicians, prolific producers, and orchestras with thousands of credits.

## Options

### A — Query the raw MusicBrainz schema at request time
Import the dump as-is (`musicbrainz` schema) and write neighbourhood/path queries over `l_artist_artist`, `l_artist_recording`, …

### B — Own compact read model in schema `catalog` on PostgreSQL 18, projected by Ingest
Ingest projects the sources into a few narrow tables: `catalog.artist`, `catalog.relation` (one adjacency table for every relation type, with
R-02 columns), `catalog.release_group`, `catalog.release`, `catalog.recording`, `catalog.label`, `catalog.text_snippet`,
`catalog.external_link`, `catalog.data_version`. Neighbourhood = indexed lookups on `relation(from_id, type)` / `relation(to_id, type)`;
paths = bidirectional BFS in application code over the same index (or a recursive CTE for depth ≤ 2).

### C — Option B plus Apache AGE for Cypher queries
Same read model, mirrored into an AGE graph for path and pattern queries.

### D — Dedicated graph database (Neo4j, Memgraph)
A second store for the graph, fed by Ingest; PostgreSQL keeps personal data.

## Evaluation

| Criterion | A — raw MB schema | B — own read model on PG 18 | C — B + Apache AGE | D — graph DB |
|---|---|---|---|---|
| Determinism | + | ++ explicit ordering in every query, data version per import | + Cypher ordering must be forced explicitly | + |
| Technology independence | −− couples the API to MusicBrainz's internal schema | ++ our own schema behind `IGraphReadModel`; sources are mapped in Ingest | − AGE-specific Cypher dialect | − vendor query language, licences (Neo4j Enterprise) |
| Modularity | − Catalog depends on the source's layout | ++ sources (MB, Wikidata, ListenBrainz, Discogs) unified at ingest | + | + |
| Coupling | −− every MB schema change breaks queries | + only the ingest mapping changes | 0 extension version coupled to the PG major | − two stores to keep consistent |
| Idempotency | + replication applies deltas | ++ desired-state projection per source version (ADR 0014) | + | 0 dual-write must be idempotent too |
| Security | + | ++ one store, schema roles, RLS for personal | + | − second store, second set of credentials |
| Scalability | − wide joins on huge tables | + compact rows, covering indexes, cap per expansion (FR-013) | + | ++ native traversal |
| Observability | + | ++ one store in the traces | + | 0 second exporter |
| Testability | − full schema needed in tests | ++ small fixtures in Testcontainers PG | − AGE image in tests | − second container |
| Maintainability | − | ++ | 0 young extension, no upgrade path for its PG 18 line | − |
| Operational complexity | + | ++ one engine | − extension availability on hosting | −− second engine to run and back up |
| TCO | + | ++ | 0 | −− |

## Decision

**Option B.** PostgreSQL 18 (image `postgres:18`, the minor version pinned by digest) with an own read model in schema `catalog`. Ingest
writes the schema; the API reads it only through `IGraphReadModel`. The raw MusicBrainz database is only a **staging input** for Ingest, in
a separate database or schema (`mb_raw`) that the API role cannot read.

Rules that a review or test can check:

1. `catalog.relation` holds every relation type in one table:
   - columns: `id uuid` (deterministic UUIDv5, ADR 0014), `type`, `role`, `from_kind`, `from_id`, `to_kind`, `to_id`, `begin_year`,
     `begin_month`, `begin_day`, `end_year`, `end_month`, `end_day`, `ended`, `source`, `source_record_id`, `license`, `confidence`,
     `import_run_id`, `evidence jsonb`;
   - indexes: `(from_id, type, to_id)` and `(to_id, type, from_id)`, plus a partial index on `type = 'similar_to'`.
2. The neighbourhood query returns at most `limit` nodes per relation type. It is ordered by `prominence desc, mbid asc` (deterministic,
   NFR-02). The rest is returned as cluster counts (FR-013), computed in the same SQL with window functions. A node's degree never forces
   a full scan of its edges beyond the cap.
3. Time filter (`at`, FR-030) uses the year columns, through the same predicate as `Period.IsActiveIn` (`docs/domain-model.md`).
4. Paths (FR-050) use **bidirectional BFS in application code**: frontier batches of up to 1,000 node ids per SQL round trip, capped at 6
   hops and a configurable node budget. Tie-breaking follows `docs/domain-model.md`. Supernodes above a configurable degree are expanded
   last.
5. Every response carries the `DataVersion`. ETags are `hash(dataVersion + normalised request)`.
6. Apache AGE (option C) and a dedicated graph DB (option D) are only considered after a benchmark run shows option B misses NFR-01 (see
   the revisit trigger below).

### Benchmark plan (NFR-01)

| Item | Plan |
|---|---|
| Dataset | Full MusicBrainz core dump (D-11), projected into `catalog` by the Phase 1 ingest, plus Wikidata links. The data version is recorded in the report. |
| Hardware | The developer laptop via Docker Compose, recorded: CPU, RAM, disk, Docker memory limit. **Assumption:** this is representative of the "mid-range" class. The rerun on the hosting target happens at the Phase 1 gate. |
| Database | PostgreSQL 18, `shared_buffers` 25 % of the container memory, `effective_cache_size` 75 %, `work_mem` 16 MB. The settings are versioned in `infra/local/postgres.conf`. |
| Sample sets | Artist MBIDs drawn with a fixed seed from 4 degree strata: p50 (typical band), p90, p99, and the top 100 (supernodes: session musicians, prolific producers, orchestras). Plus fixed demo artists: King's X, Bo Diddley, Queens of the Stone Age. |
| Scenarios (k6) | (1) `GET /neighborhood?depth=1&limit=40` per stratum; (2) the same with `types=member_of,side_project`; (3) the same with `at=1994`; (4) `depth=2`; (5) search typeahead (ADR 0003); (6) `GET /paths` for 50 fixed pairs incl. Bo Diddley → QOTSA (Phase 2). |
| Load | 20 virtual users at constant arrival rate for 5 min after a 1-min warm-up. **Cold** = after a container restart with OS caches dropped, first request per artist. **Warm** = the repeated run. |
| Pass criteria | Warm p95 < 200 ms and cold p95 < 800 ms for scenarios 1–4 in **every** stratum. Path queries: target p95 < 1.5 s (no NFR yet — **assumption**, to be agreed). Errors < 0.1 %. |
| Output | `docs/benchmarks/YYYY-MM-DD-graph-store.md` with the k6 summary, `EXPLAIN (ANALYZE, BUFFERS)` of the slowest query per stratum, and the database size per table and index. |
| When | First at the end of Phase 1 (before the gate), and again when a source is added (Phase 2) or the read model changes. |

**Revisit trigger:** if the warm p95 for scenario 1 or 4 stays above 200 ms after index and query tuning, a new ADR evaluates in this order:
- a materialised neighbourhood cache table per data version;
- Apache AGE (option C);
- a dedicated graph DB (option D).

## Consequences

- Positive: one engine for catalog, personal data and admin data; our own schema hides the source layouts; small fixtures make fast,
  deterministic integration tests.
- Negative:
  - Ingest has to project every source; the projection is real work (ADR 0014).
  - Storage roughly doubles locally, because the raw MusicBrainz database and the `catalog` read model both exist.
  - **Assumption:** the raw dump imported into PostgreSQL is tens of GB.
- Next: the `catalog` DDL as EF Core migrations, Phase 1. The benchmark scripts go into `perf/k6/`; the k6 run stays out of CI because it
  needs the full dump (D-11). A smaller smoke variant on fixtures does run in CI.

## Known limitations

- Path search over the whole graph with supernodes can exceed the target latency. The node budget then returns "no path found within
  budget", which must be shown as such and not as "no path exists".
- Laptop measurements do not prove hosted performance. The rerun on the hosting target is part of the Phase 1 gate (D-02).
- `similar_to` volumes from ListenBrainz (Phase 2) are unknown and may need their own top-N truncation per artist.

## Amendment 2026-12-05 — PostgreSQL 19 (D-24)

PostgreSQL 19 (image `postgres:19.0`, pinned by digest in `infra/docker-compose.yml` and the Testcontainers tests) replaces 18. The decision
(option B, own read model in `catalog`) is unchanged; pg_trgm 1.6, unaccent 1.1 and uuid-ossp are available. The local full-dump database
was upgraded in place with `pg_upgrade --link` (image `tianon/postgres-upgrade:18-to-19`): the official image refuses to start on another
major version's data directory. Afterwards: copy the old `pg_hba.conf` (the new cluster is not initialised by the official entrypoint),
run `vacuumdb --all --analyze-in-stages --missing-stats-only` and `--analyze-only`, verify (counts, data version, a full re-import with zero
changes, k6), then delete the old cluster. A fresh database needs none of this: start Compose and run the ingest (D-11).

