-- Stage "prepare" of the MusicBrainz pipeline (ADR 0014): a fresh ingest_stage schema and the versioned mapping tables.
-- Pure function of mb_raw + ingest_stage.genre_family (classified in code) + the parameters below. No clock, no randomness (NFR-02).
-- Parameters (set by the pipeline with set_config): sonstellation.import_run_id, sonstellation.relation_namespace.
-- Licences per input file (ADR 0008 §1): core tables CC0-1.0; artist_tag/release_group_tag/tag/release_group_meta come from mbdump-derived: CC-BY-NC-SA-3.0.

DROP SCHEMA IF EXISTS ingest_stage CASCADE;
CREATE SCHEMA ingest_stage;

-- Genre → family classification is written by the pipeline (GenreFamilies.Classify, versioned) before this script runs.
CREATE UNLOGGED TABLE ingest_stage.genre_family (genre text PRIMARY KEY, family text NOT NULL);

-- Relation-type mapping v1 (ADR 0014 §2, versioned as "mb-relation-map-v1"): MusicBrainz artist–artist link type name → our type.
-- Unmapped link types (personal relations, "is person", "subgroup", "tribute", …) are skipped and counted.
CREATE UNLOGGED TABLE ingest_stage.link_type_map (link_type_name text PRIMARY KEY, relation_type text NOT NULL, role_prefix text);
INSERT INTO ingest_stage.link_type_map VALUES
  ('member of band', 'member_of', NULL),
  ('collaboration', 'collaboration', NULL),
  ('supporting musician', 'credit', 'supporting musician'),
  ('vocal supporting musician', 'credit', 'supporting vocals'),
  ('instrumental supporting musician', 'credit', 'supporting musician');
