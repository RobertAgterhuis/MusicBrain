-- Stage "project" of the Discogs pipeline (ADR 0017): desired state from the staged credits + the identifier map. No clock, no randomness.
-- Parameters (set_config): sonstellation.import_run_id, sonstellation.relation_namespace.

-- credit (Credits lens): one relation per (credited artist, release artist, category) over all their releases, from the credited artist to
-- the release's artist like MusicBrainz's own credits. A work counts once however many releases (pressings) it has: the master when there
-- is one, else the release. The period runs from the first to the last year they worked together (undated releases do not count towards
-- it). CC0; confidence-rules.v1 (ADR 0008 §3): Discogs credit 0.8. The role is the category of rule discogs-credit-role-v1.
CREATE UNLOGGED TABLE dc_stage.relation AS
WITH resolved AS (
    SELECT f.mbid AS from_id, t.mbid AS to_id, c.category, c.year,
           CASE WHEN c.master_id IS NOT NULL THEN 'm' || c.master_id ELSE 'r' || c.release_id END AS work,
           c.credited, c.main
    FROM dc_stage.credit c
    JOIN dc_stage.discogs_artist f ON f.discogs_id = c.credited
    JOIN dc_stage.discogs_artist t ON t.discogs_id = c.main
    JOIN catalog.artist fa ON fa.mbid = f.mbid
    WHERE f.mbid <> t.mbid
      -- discogs-credit-filter-v1 (a): not on a release dated after the credited artist's end (a composer's repertoire, a reissue after a
      -- band split); an undated release or an artist without an end year keeps the credit.
      AND (c.year IS NULL OR fa.end_year IS NULL OR c.year <= fa.end_year)
), pair AS (
    SELECT r.from_id, r.to_id, r.category, count(DISTINCT r.work) AS works, min(r.year) AS first_year, max(r.year) AS last_year,
           min(r.credited) AS credited, min(r.main) AS main
    FROM resolved r
    GROUP BY r.from_id, r.to_id, r.category
)
-- id = RelationId.For(Discogs, source_record_id, credit). The record id names the lowest Discogs ids of the pair (an artist may have
-- more than one Discogs page); each Discogs id resolves to one artist only, so the record id is unique per relation.
SELECT uuid_generate_v5(current_setting('sonstellation.relation_namespace')::uuid,
                        'Discogs|artist/' || p.credited || '/' || p.category || '/artist/' || p.main || '|credit') AS id,
       'credit'          AS type,
       p.category        AS role,
       'Artist'          AS from_kind,
       p.from_id,
       'Artist'          AS to_kind,
       p.to_id,
       p.first_year AS begin_year, NULL::smallint AS begin_month, NULL::smallint AS begin_day,
       p.last_year  AS end_year,   NULL::smallint AS end_month,   NULL::smallint AS end_day,
       p.last_year IS NOT NULL AS ended,
       'Discogs'         AS source,
       'artist/' || p.credited || '/' || p.category || '/artist/' || p.main AS source_record_id,
       'CC0-1.0'         AS license,
       0.8::double precision AS confidence,
       current_setting('sonstellation.import_run_id')::uuid AS import_run_id,
       -- Evidence columns are for relations derived from other relations (side projects); a Discogs credit is a source fact. The role
       -- rule version is part of the pipeline version recorded with the import run.
       NULL::text AS evidence_rule_id, NULL::text AS evidence_rule_version, NULL::uuid[] AS evidence_relation_ids,
       p.works
FROM pair p
-- discogs-credit-filter-v1 (b): members are not credits of their own band — MusicBrainz's member_of already says it, either way round.
WHERE NOT EXISTS (SELECT 1 FROM catalog.relation m WHERE m.from_id = p.from_id AND m.type = 'member_of' AND m.to_id = p.to_id AND m.source = 'MusicBrainz')
  AND NOT EXISTS (SELECT 1 FROM catalog.relation m WHERE m.from_id = p.to_id AND m.type = 'member_of' AND m.to_id = p.from_id AND m.source = 'MusicBrainz');
CREATE UNIQUE INDEX ON dc_stage.relation (id);
