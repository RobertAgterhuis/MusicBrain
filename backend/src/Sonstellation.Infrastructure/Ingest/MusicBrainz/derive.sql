-- Stage "derive" (ADR 0014 §5, docs/domain-model.md Evidence): versioned rules over the projected member_of relations.
-- Source "Derived"; evidence = the member_of relation ids it rests on (sorted, at most 8 — the narration schema's limit);
-- confidence = minimum of the evidence (Confidence.MinOf).
-- solo-project-v1 was removed (user decision 2026-12-04): it linked a member to their own group as "solo project" whenever the member
-- had a release under their own name — the same pair as member_of, with a wrong label. A v2 is on the BACKLOG.

-- Fresh statistics for the planner: the staging tables were just created (autovacuum may not have analysed them yet).
ANALYZE ingest_stage.relation; ANALYZE ingest_stage.artist_final; ANALYZE ingest_stage.release_group; ANALYZE ingest_stage.artist_release_group;

-- side-project-v2: two groups that share a member. One edge per pair; From = the less prominent group (ties: MBID), To = the more prominent.
-- Dated (v2, user decision 2026-12-05, slice 2.5): the link exists from the first year in which a shared member had been in both groups
-- (per member the later of the two start years; over the members the earliest) and never ends — a shared member stays shared history.
-- When any shared member lacks a start year in either group the begin is unknown: an undated member could have made the link earlier, so
-- no year is claimed (time-filter-v1 then keeps the edge, marked "date unknown").
CREATE UNLOGGED TABLE ingest_stage.derived_relation AS
WITH m AS (
    SELECT r.id, r.from_id AS person, r.to_id AS grp, r.confidence, r.begin_year
    FROM ingest_stage.relation r
    -- Groups only: orchestras and choirs share hundreds of members without being each other's side projects.
    JOIN ingest_stage.artist_final g ON g.mbid = r.to_id AND g.kind = 'Group'
    WHERE r.type = 'member_of'
),
pairs AS (
    SELECT CASE WHEN (ga.prominence, ga.mbid) < (gb.prominence, gb.mbid) THEN ga.mbid ELSE gb.mbid END AS side,
           CASE WHEN (ga.prominence, ga.mbid) < (gb.prominence, gb.mbid) THEN gb.mbid ELSE ga.mbid END AS main,
           a.id AS ev1, b.id AS ev2, least(a.confidence, b.confidence) AS conf,
           CASE WHEN a.begin_year IS NOT NULL AND b.begin_year IS NOT NULL THEN greatest(a.begin_year, b.begin_year) END AS since
    FROM m a
    JOIN m b ON b.person = a.person AND a.grp < b.grp
    JOIN ingest_stage.artist_final ga ON ga.mbid = a.grp
    JOIN ingest_stage.artist_final gb ON gb.mbid = b.grp
),
side AS (
    SELECT side, main, min(conf) AS conf,
           (array_agg(DISTINCT ev ORDER BY ev))[1:8] AS evidence,
           CASE WHEN bool_and(since IS NOT NULL) THEN min(since) END AS since
    FROM pairs, LATERAL (VALUES (ev1), (ev2)) v(ev)
    GROUP BY side, main
)
SELECT uuid_generate_v5(current_setting('sonstellation.relation_namespace')::uuid,
                        'Derived|side_project:' || side || ':' || main || '|side_project') AS id,
       'side_project' AS type, NULL::text AS role, 'Artist' AS from_kind, side AS from_id, 'Artist' AS to_kind, main AS to_id,
       since::smallint AS begin_year, NULL::smallint AS begin_month, NULL::smallint AS begin_day,
       NULL::smallint AS end_year, NULL::smallint AS end_month, NULL::smallint AS end_day, false AS ended,
       'Derived' AS source, 'side_project:' || side || ':' || main AS source_record_id, 'CC0-1.0' AS license, conf AS confidence,
       current_setting('sonstellation.import_run_id')::uuid AS import_run_id,
       'side-project' AS evidence_rule_id, 'v2' AS evidence_rule_version, evidence AS evidence_relation_ids
FROM side;
CREATE UNIQUE INDEX ON ingest_stage.derived_relation (id);
