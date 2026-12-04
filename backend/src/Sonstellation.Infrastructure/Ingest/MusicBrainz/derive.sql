-- Stage "derive" (ADR 0014 §5, docs/domain-model.md Evidence): versioned rules over the projected member_of relations.
-- Source "Derived"; evidence = the member_of relation ids it rests on (sorted, at most 8 — the narration schema's limit);
-- confidence = minimum of the evidence (Confidence.MinOf); period unknown in v1.

-- Fresh statistics for the planner: the staging tables were just created (autovacuum may not have analysed them yet).
ANALYZE ingest_stage.relation; ANALYZE ingest_stage.artist_final; ANALYZE ingest_stage.release_group; ANALYZE ingest_stage.artist_release_group;

-- side-project-v1: two groups that share a member. One edge per pair; From = the less prominent group (ties: MBID), To = the more prominent.
CREATE UNLOGGED TABLE ingest_stage.derived_relation AS
WITH m AS (
    SELECT r.id, r.from_id AS person, r.to_id AS grp, r.confidence
    FROM ingest_stage.relation r
    -- Groups only: orchestras and choirs share hundreds of members without being each other's side projects.
    JOIN ingest_stage.artist_final g ON g.mbid = r.to_id AND g.kind = 'Group'
    WHERE r.type = 'member_of'
),
pairs AS (
    SELECT CASE WHEN (ga.prominence, ga.mbid) < (gb.prominence, gb.mbid) THEN ga.mbid ELSE gb.mbid END AS side,
           CASE WHEN (ga.prominence, ga.mbid) < (gb.prominence, gb.mbid) THEN gb.mbid ELSE ga.mbid END AS main,
           a.id AS ev1, b.id AS ev2, least(a.confidence, b.confidence) AS conf
    FROM m a
    JOIN m b ON b.person = a.person AND a.grp < b.grp
    JOIN ingest_stage.artist_final ga ON ga.mbid = a.grp
    JOIN ingest_stage.artist_final gb ON gb.mbid = b.grp
),
side AS (
    SELECT side, main, min(conf) AS conf,
           (array_agg(DISTINCT ev ORDER BY ev))[1:8] AS evidence
    FROM pairs, LATERAL (VALUES (ev1), (ev2)) v(ev)
    GROUP BY side, main
),
-- solo-project-v1: a member of a group who also releases under their own name (a release group credited to them alone).
-- Set-based (people with a solo release group, then a hash join): a per-member EXISTS ran as a nested scan on the full dump.
solo_people AS (
    SELECT DISTINCT arg.artist_mbid AS person
    FROM ingest_stage.artist_release_group arg
    JOIN ingest_stage.release_group rg ON rg.mbid = arg.release_group_mbid
    JOIN mb_raw.artist_credit ac       ON ac.id::int = rg.mb_artist_credit
    WHERE ac.artist_count = '1'
),
solo AS (
    SELECT DISTINCT ON (m.person, m.grp) m.person, m.grp, m.id AS ev, m.confidence AS conf
    FROM m
    JOIN solo_people sp ON sp.person = m.person
    ORDER BY m.person, m.grp, m.id
)
SELECT uuid_generate_v5(current_setting('sonstellation.relation_namespace')::uuid,
                        'Derived|side_project:' || side || ':' || main || '|side_project') AS id,
       'side_project' AS type, NULL::text AS role, 'Artist' AS from_kind, side AS from_id, 'Artist' AS to_kind, main AS to_id,
       NULL::smallint AS begin_year, NULL::smallint AS begin_month, NULL::smallint AS begin_day,
       NULL::smallint AS end_year, NULL::smallint AS end_month, NULL::smallint AS end_day, false AS ended,
       'Derived' AS source, 'side_project:' || side || ':' || main AS source_record_id, 'CC0-1.0' AS license, conf AS confidence,
       current_setting('sonstellation.import_run_id')::uuid AS import_run_id,
       'side-project' AS evidence_rule_id, 'v1' AS evidence_rule_version, evidence AS evidence_relation_ids
FROM side
UNION ALL
SELECT uuid_generate_v5(current_setting('sonstellation.relation_namespace')::uuid,
                        'Derived|solo_project:' || person || ':' || grp || '|solo_project'),
       'solo_project', NULL, 'Artist', person, 'Artist', grp,
       NULL, NULL, NULL, NULL, NULL, NULL, false,
       'Derived', 'solo_project:' || person || ':' || grp, 'CC0-1.0', conf,
       current_setting('sonstellation.import_run_id')::uuid,
       'solo-project', 'v1', ARRAY[ev]
FROM solo;
CREATE UNIQUE INDEX ON ingest_stage.derived_relation (id);
