# 0014 — Ingest: declarative, idempotent pipelines as a state machine

- **Status:** Accepted (Phase 0 gate, 2026-12-04)
- **Date:** 2026-12-04
- **Decision makers:** the user (product owner), Claude (proposal)
- **Related:** R-02, R-03, R-04, R-05, NFR-02, NFR-03; D-01, D-11; ADR 0001, 0002, 0003, 0008; kit rules 11, 17, 18

## Context

- R-03: ingest pipelines are idempotent and declarative (desired state per source version). Re-running an import with the same input yields
  the same store state.
- R-02: every relation stores type, source, source_record_id, licence, confidence, valid_from, valid_to and import_run_id.
- R-04: entity resolution across sources is deterministic first. AI match proposals are never auto-merged.
- The kit (rule 17) fixes these mechanisms:
  - **Quartz.NET** for time-based jobs, with a database lock that is **released explicitly**;
  - a **state machine** with persisted instances and logged transitions for multi-step processes;
  - restart recovery.
- The kit (rule 18): stream large input, dispose everything, and give memory back after every large job.
- MusicBrainz facts:
  - the full dumps (`mbdump.tar.bz2`, core, CC0) are published twice a week (**assumption**, to verify at implementation);
  - replication packets are published hourly ([Replication Mechanics](https://musicbrainz-docs-development.readthedocs.io/en/latest/musicbrainz_database/replication_mechanics.html));
  - the replication packets and the derived dump (tags, ratings) are **CC BY-NC-SA 3.0**, not CC0 ([Download](https://musicbrainz.readthedocs.io/en/latest/musicbrainz_database/download.html));
  - D-01 (non-commercial) allows them; the licence must be recorded per relation (R-02, ADR 0008).
- D-11: the full dump runs locally; CI runs on fixtures.

## Options

### A — Imperative incremental sync (apply source deltas directly to `catalog`)
Apply MusicBrainz replication packets to a raw mirror and translate each changed row into `catalog` updates as it arrives.

### B — Declarative desired-state projection per source version (staging → diff → apply)
For each source version:
1. Load the raw input into staging.
2. Compute the **complete desired state** of that source's slice of `catalog` with deterministic projection rules.
3. Diff it against the current state.
4. Apply only the differences in one transaction per batch.

The raw MusicBrainz mirror may itself be kept current by replication packets; the projection step is always desired-state.

### C — Full rebuild of `catalog` per import (blue/green swap)
Build a fresh `catalog_next` schema from all sources and swap it in.

## Evaluation

| Criterion | A — imperative deltas | B — desired-state diff | C — full rebuild + swap |
|---|---|---|---|
| Determinism | − result depends on the order and completeness of the applied deltas | ++ state is a pure function of (source versions, pipeline version) | ++ same |
| Technology independence | − tied to MusicBrainz's replication format | + raw formats only at the adapter edge | + |
| Modularity | − per-source change logic tangled | ++ one projector per source, one shared diff/apply | + |
| Coupling | − | + | + |
| Idempotency | − re-applying a delta needs care | ++ re-run = empty diff (tested) | ++ |
| Security | + | + | + |
| Scalability | ++ small hourly work | + diff over a full slice takes minutes–hours; incremental by partition possible | − hours for every change; double storage |
| Observability | 0 | ++ counts of inserted/updated/deleted/unchanged per run | + |
| Testability | − needs delta sequences | ++ input fixture → expected state; run twice → same state | + |
| Maintainability | − | ++ | + |
| Operational complexity | 0 | + | − swap, double disk |
| TCO | + | + | − |

## Decision

**Option B.** It runs in the `Sonstellation.Ingest` host (ADR 0001), a separate process with its own entry point.

1. **Pipeline per source**:
   - each source has an `ISourceAdapter`: it reads a source version as a **stream**, never buffered whole;
   - each source has an `IProjector`: it maps records to desired `catalog` rows with deterministic rules;
   - the `pipelineVersion` changes whenever a rule changes.
2. **Stages per run**:
   - `fetch`: checksum the input files;
   - `load staging`: `COPY` into `ingest.stg_*`, one unlogged table per entity;
   - `project`: build the desired rows in `ingest.desired_*`;
   - `diff`: anti-joins on the deterministic key plus a row hash;
   - `apply`: per batch, `INSERT … ON CONFLICT DO UPDATE` where the hash differs, and `DELETE` of rows of this source no longer desired;
   - `derive`: the derived relations (point 5);
   - `finalise`: update `catalog.data_version`, prominence and the search name table.
3. **Deterministic identities**:
   - `RelationId` = UUIDv5 with a fixed project namespace over `source | source_record_id | type` (as `docs/domain-model.md`). **Correction
     (2026-12-04, Phase 1):** the role is *not* part of the id — an edited instrument attribute on the same MusicBrainz record must keep the id
     stable; the role is an updatable column;
   - entity ids are the source's MBIDs;
   - cross-source links use shared identifiers only (MBID ↔ Wikidata QID ↔ Discogs ID, R-04);
   - AI match proposals go into `ingest.match_proposal` with status `Proposed` and never into `catalog`.
4. **`ImportRun` state machine** (kit rule 17):
   - states: `Requested → Processing → Completed | Failed`;
   - every transition is logged in `ingest.import_run_transition` (when, from → to, actor, outcome, stage, counts);
   - the current stage is stored on the run;
   - at start-up, a run still `Processing` whose lock is free moves to `Failed` with actor `Sonstellation (start-up)`. Staging is truncated;
     `catalog` is untouched because apply is transactional per batch and the data version only advances in `finalise`.
   - **Decision (Claude):** a failed run in the middle of `apply` leaves `catalog` partly at the new state. This is safe because re-running the
     same source version converges to the desired state (idempotent) and the data version is not advanced until `finalise`.
5. **Derived relations** (`SideProject`, `SoloProject`, see `docs/domain-model.md`):
   - versioned rules (`RuleId`, `RuleVersion`) evaluated after all sources are applied;
   - stored with source `derived`, evidence relation ids, and confidence = minimum of the evidence;
   - recomputed desired-state like any source.
6. **Scheduling**:
   - a Quartz.NET job per source (`[DisallowConcurrentExecution]`, never throws, records the run);
   - the cron comes from configuration: empty = off, invalid = start-up fails;
   - never at start-up; misfire = do nothing;
   - *Run now* through a CLI command of the ingest host.
7. **Lock**: `pg_try_advisory_lock(<source key>)` on a dedicated connection, released with `pg_advisory_unlock` in `DisposeAsync`. Disposing a
   pooled connection does not end the session, which is the kit's `sp_getapplock` lesson. A test checks that another session can take the
   lock right after disposal.
8. **Memory** (kit rule 18):
   - `IAsyncEnumerable` streaming;
   - `COPY` binary import via Npgsql;
   - no full materialisation of a source;
   - `MemoryRelease.AfterLargeJob(stage)` after each heavy stage;
   - an opt-in memory test on the full dump.
9. **Licence per row**: each source adapter declares the licence of each input file (core CC0, derived/replication CC BY-NC-SA 3.0, …). The
   licence is written per relation (R-02) and enforced on output (ADR 0008, R-05).
10. **Fixtures**:
    - CI fixtures are produced by **the same pipeline** with a subset filter (seed artists King's X, Bo Diddley, Queens of the Stone Age,
      plus their 3-hop neighbourhood);
    - the subset is exported to versioned, compressed files in `ingest/fixtures/<source>/<version>/`, with a manifest and checksums;
    - tests load them with the same adapters.
11. **Required tests**:
    - idempotency per pipeline: run twice → identical `catalog` hash and an empty second diff;
    - determinism: same fixture + pipeline version → same `DataVersion` and same relation ids;
    - the state machine refuses unknown transitions;
    - restart recovery;
    - lock exclusivity and release;
    - derived-rule unit tests;
    - licence assignment per input file.

## Consequences

- Positive: any `catalog` state can be reproduced from (source versions, pipeline version) (NFR-03), and audits are easy because the counts
  per run are explicit.
- Negative:
  - a full projection of MusicBrainz takes long (**assumption:** tens of minutes to hours on a laptop);
  - hourly freshness is not a goal in Phase 1. Updates are per dump version; replication packets keep only the raw mirror current, and the
    projection runs on a schedule (default daily, configurable).
- Next:
  - Phase 1: the MusicBrainz and Wikidata adapters and the fixture exporter;
  - Phase 2: ListenBrainz and Discogs, after their licence ADRs (ADR 0008).

## Known limitations

- Desired-state diffing needs staging space about the size of the slice. Disk planning goes in the runbook (D-11: 60–100 GB).
- Within one data version, deletes in a source show up only at the next projection. There is no real-time propagation.
- The projection rules for MusicBrainz link types to `RelationType` (e.g. which `link_type`s count as `member_of`, `collaboration` or
  `credit`) are a Phase 1 deliverable with their own tests. The quality of side-project derivation depends on them.

## Amendment (2026-12-05, slice 2.5): side-project-v2 (D-30)

The derived side project now carries a period: begin = the earliest year in which a shared member had been in both groups (per member the
later of their two start years), no end (a shared member stays shared history), unknown as soon as one shared member lacks a start year in
either group (an undated member could have made the link earlier). Same relation ids as v1 (the identity is the pair), so a re-import
updates the period and the rule version in place: 425,873 derived relations updated on the full dump, 36,375 of them dated. Recomputed
independently from the member_of facts in `MusicBrainzPipelineTests`.

