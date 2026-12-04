-- Stage "project" of the Wikimedia pipeline (ADR 0014): desired state from the snapshot + the current catalog. No clock, no randomness.
-- Parameters (set_config): sonstellation.import_run_id, sonstellation.relation_namespace.

-- R-04: identifiers only. A QID resolves to an artist when exactly one catalog artist carries it (from its MusicBrainz URL relation);
-- an ambiguous QID resolves to nobody rather than to a guess.
CREATE UNLOGGED TABLE wm_stage.qid_artist AS
SELECT wikidata_qid AS qid, (array_agg(mbid))[1] AS mbid
FROM catalog.artist WHERE wikidata_qid IS NOT NULL
GROUP BY wikidata_qid HAVING count(*) = 1;
CREATE UNIQUE INDEX ON wm_stage.qid_artist (qid);

-- influenced_by (FR-011, Sound lens): Wikidata P737 between two resolved artists. CC0. confidence-rules.v1 (ADR 0008 §3):
-- 0.9 when the statement has a reference, 0.7 without. Influences have no period (always shown; the time slider does not hide them).
CREATE UNLOGGED TABLE wm_stage.relation AS
SELECT uuid_generate_v5(current_setting('sonstellation.relation_namespace')::uuid,
                        'Wikidata|' || i.subject_qid || '-P737-' || i.object_qid || '|influenced_by') AS id,
       'influenced_by'  AS type,
       NULL::text       AS role,
       'Artist'         AS from_kind,
       s.mbid           AS from_id,
       'Artist'         AS to_kind,
       o.mbid           AS to_id,
       NULL::smallint AS begin_year, NULL::smallint AS begin_month, NULL::smallint AS begin_day,
       NULL::smallint AS end_year,   NULL::smallint AS end_month,   NULL::smallint AS end_day,
       false            AS ended,
       'Wikidata'       AS source,
       i.subject_qid || '-P737-' || i.object_qid AS source_record_id,
       'CC0-1.0'        AS license,
       CASE WHEN bool_or(i.referenced) THEN 0.9 ELSE 0.7 END::double precision AS confidence,
       current_setting('sonstellation.import_run_id')::uuid AS import_run_id,
       NULL::text AS evidence_rule_id, NULL::text AS evidence_rule_version, NULL::uuid[] AS evidence_relation_ids
FROM wm_stage.influence i
JOIN wm_stage.qid_artist s ON s.qid = i.subject_qid
JOIN wm_stage.qid_artist o ON o.qid = i.object_qid
WHERE s.mbid <> o.mbid
GROUP BY i.subject_qid, i.object_qid, s.mbid, o.mbid;
CREATE UNIQUE INDEX ON wm_stage.relation (id);

-- Bios (FR-040): Wikipedia lead sections, CC BY-SA 4.0, with revision and URL (ADR 0008). One text per artist and language.
CREATE UNLOGGED TABLE wm_stage.artist_text AS
SELECT q.mbid AS artist_mbid, s.lang AS language, 'Wikipedia' AS source, s.title, s.revision_id, s.extract AS text, s.url,
       s.retrieved_at, 'CC-BY-SA-4.0' AS license, current_setting('sonstellation.import_run_id')::uuid AS import_run_id
FROM wm_stage.summary s
JOIN wm_stage.qid_artist q ON q.qid = s.qid;
