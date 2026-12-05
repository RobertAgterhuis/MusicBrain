-- Stage "project" of the MusicBrainz pipeline (ADR 0014): mb_raw → desired state in ingest_stage.
-- A pure function of mb_raw, ingest_stage.genre_family / link_type_map and two parameters (set with set_config by the pipeline):
--   sonstellation.import_run_id, sonstellation.relation_namespace. No clock, no randomness (NFR-02).
-- Licences per input file (ADR 0008 §1): core tables CC0-1.0; artist_tag, release_group_tag, tag and release_group_meta come from mbdump-derived (CC-BY-NC-SA-3.0).

-- Countries: only artists whose area is itself a country get a code (v1; walking the area hierarchy is on the backlog).
CREATE UNLOGGED TABLE ingest_stage.artist AS
SELECT a.gid::uuid                                     AS mbid,
       CASE lower(t.name) WHEN 'person' THEN 'Person' WHEN 'group' THEN 'Group' WHEN 'orchestra' THEN 'Orchestra'
                          WHEN 'choir' THEN 'Choir' WHEN 'character' THEN 'Character' ELSE 'Other' END AS kind,
       a.name,
       a.sort_name,
       NULLIF(a.comment, '')                           AS disambiguation,
       c.code                                          AS country_code,
       a.begin_date_year::smallint  AS begin_year, a.begin_date_month::smallint AS begin_month, a.begin_date_day::smallint AS begin_day,
       a.end_date_year::smallint    AS end_year,   a.end_date_month::smallint   AS end_month,   a.end_date_day::smallint   AS end_day,
       (a.ended = 't')                                 AS ended,
       a.id::int                                       AS mb_id
FROM mb_raw.artist a
LEFT JOIN mb_raw.artist_type t ON t.id = a.type
LEFT JOIN mb_raw.iso_3166_1 c  ON c.area = a.area;
CREATE UNIQUE INDEX ON ingest_stage.artist (mb_id);

-- Relations: artist–artist links of the mapped types. Role = mapped prefix and/or the link's attributes (instruments, vocals), sorted.
CREATE UNLOGGED TABLE ingest_stage.relation AS
WITH attrs AS (
    SELECT la.link, string_agg(lat.name, ', ' ORDER BY lat.name COLLATE "C") AS names
    FROM mb_raw.link_attribute la
    JOIN mb_raw.link_attribute_type lat ON lat.id = la.attribute_type
    GROUP BY la.link
)
SELECT uuid_generate_v5(current_setting('sonstellation.relation_namespace')::uuid,
                        'MusicBrainz|l_artist_artist:' || l.id || '|' || m.relation_type) AS id,
       m.relation_type                                   AS type,
       NULLIF(concat_ws(': ', m.role_prefix, at.names), '') AS role,
       'Artist'                                          AS from_kind,
       a0.mbid                                           AS from_id,
       'Artist'                                          AS to_kind,
       a1.mbid                                           AS to_id,
       k.begin_date_year::smallint  AS begin_year, k.begin_date_month::smallint AS begin_month, k.begin_date_day::smallint AS begin_day,
       k.end_date_year::smallint    AS end_year,   k.end_date_month::smallint   AS end_month,   k.end_date_day::smallint   AS end_day,
       (k.ended = 't')                                   AS ended,
       'MusicBrainz'                                     AS source,
       'l_artist_artist:' || l.id                        AS source_record_id,
       'CC0-1.0'                                         AS license,
       -- confidence-rules.v1 (ADR 0008 §3): 1.0; 0.9 when the link is ended without any dates (period uncertain).
       CASE WHEN k.ended = 't' AND k.begin_date_year IS NULL AND k.end_date_year IS NULL THEN 0.9 ELSE 1.0 END AS confidence,
       current_setting('sonstellation.import_run_id')::uuid AS import_run_id,
       NULL::text AS evidence_rule_id, NULL::text AS evidence_rule_version, NULL::uuid[] AS evidence_relation_ids
FROM mb_raw.l_artist_artist l
JOIN mb_raw.link k                     ON k.id = l.link
JOIN mb_raw.link_type lt               ON lt.id = k.link_type
JOIN ingest_stage.link_type_map m      ON m.link_type_name = lt.name
JOIN ingest_stage.artist a0            ON a0.mb_id = l.entity0::int
JOIN ingest_stage.artist a1            ON a1.mb_id = l.entity1::int
LEFT JOIN attrs at                     ON at.link = l.link
WHERE lt.entity_type0 = 'artist' AND lt.entity_type1 = 'artist';
CREATE UNIQUE INDEX ON ingest_stage.relation (id);

-- Release groups and who is credited on them (FR-040 discography, prominence input).
CREATE UNLOGGED TABLE ingest_stage.release_group AS
SELECT rg.gid::uuid                 AS mbid,
       rg.name                      AS title,
       CASE lower(pt.name) WHEN 'album' THEN 'Album' WHEN 'single' THEN 'SingleRelease' WHEN 'ep' THEN 'Ep'
                           WHEN 'broadcast' THEN 'Broadcast' ELSE 'Other' END AS kind,
       m.first_release_date_year::smallint  AS first_year,
       m.first_release_date_month::smallint AS first_month,
       m.first_release_date_day::smallint   AS first_day,
       ac.name                      AS artist_credit,
       rg.artist_credit::int        AS mb_artist_credit,
       rg.id::int                   AS mb_id
FROM mb_raw.release_group rg
JOIN mb_raw.artist_credit ac                    ON ac.id = rg.artist_credit
LEFT JOIN mb_raw.release_group_primary_type pt  ON pt.id = rg.type
LEFT JOIN mb_raw.release_group_meta m           ON m.id = rg.id;

-- position (discography-order-v1, FR-040, NFR-02): kind (album, EP, single, broadcast, other), first release year (unknown last), month and
-- day (unknown first within the year), title (C collation), MBID. Changing this order is a pipeline-version bump and needs a re-import.
CREATE UNLOGGED TABLE ingest_stage.artist_release_group AS
WITH credited AS (
    SELECT DISTINCT a.mbid AS artist_mbid, rg.mbid AS release_group_mbid
    FROM ingest_stage.release_group rg
    JOIN mb_raw.artist_credit_name acn ON acn.artist_credit::int = rg.mb_artist_credit
    JOIN ingest_stage.artist a         ON a.mb_id = acn.artist::int
)
SELECT c.artist_mbid, c.release_group_mbid,
       row_number() OVER (PARTITION BY c.artist_mbid
                          ORDER BY array_position(ARRAY['Album','Ep','SingleRelease','Broadcast','Other'], rg.kind), rg.first_year NULLS LAST,
                                   rg.first_month NULLS FIRST, rg.first_day NULLS FIRST, rg.title COLLATE "C", rg.mbid)::int AS position
FROM credited c
JOIN ingest_stage.release_group rg ON rg.mbid = c.release_group_mbid;

-- Genres (CC-BY-NC-SA-3.0, mbdump-derived): artist tags that are MusicBrainz genres, with their family. Most artists carry their genres on
-- their release groups, not on the artist (King's X: none on the artist), so an artist without any genre tag of its own gets the genre tags
-- of the release groups it is credited on, summed (genre-fallback-v1). Own tags always win; the two are never mixed for one artist.
CREATE UNLOGGED TABLE ingest_stage.artist_genre AS
WITH own AS (
    SELECT a.mbid AS artist_mbid, tg.name AS genre, gf.family, at.count::int AS votes
    FROM mb_raw.artist_tag at
    JOIN mb_raw.tag tg                    ON tg.id = at.tag
    JOIN ingest_stage.genre_family gf     ON gf.genre = tg.name
    JOIN ingest_stage.artist a            ON a.mb_id = at.artist::int
    WHERE at.count::int > 0
),
from_release_groups AS (
    SELECT arg.artist_mbid, tg.name AS genre, gf.family, sum(rgt.count::int)::int AS votes
    FROM ingest_stage.artist_release_group arg
    JOIN ingest_stage.release_group rg    ON rg.mbid = arg.release_group_mbid
    JOIN mb_raw.release_group_tag rgt     ON rgt.release_group::int = rg.mb_id
    JOIN mb_raw.tag tg                    ON tg.id = rgt.tag
    JOIN ingest_stage.genre_family gf     ON gf.genre = tg.name
    WHERE rgt.count::int > 0 AND NOT EXISTS (SELECT 1 FROM own o WHERE o.artist_mbid = arg.artist_mbid)
    GROUP BY arg.artist_mbid, tg.name, gf.family
)
SELECT artist_mbid, genre, family, votes, 'CC-BY-NC-SA-3.0' AS license FROM own
UNION ALL
SELECT artist_mbid, genre, family, votes, 'CC-BY-NC-SA-3.0' FROM from_release_groups;

-- External links (FR-040/041): streaming embeds and reference sites, by URL host; ended links are skipped.
CREATE UNLOGGED TABLE ingest_stage.external_link AS
SELECT DISTINCT a.mbid AS subject_id,
       CASE WHEN u.url ~* '^https?://([a-z]+\.)?spotify\.com/'            THEN 'Spotify'
            WHEN u.url ~* '^https?://((www|m|music)\.)?youtube\.com/|^https?://youtu\.be/' THEN 'YouTube'
            WHEN u.url ~* '^https?://(www\.)?deezer\.com/'                THEN 'Deezer'
            WHEN u.url ~* '^https?://music\.apple\.com/'                  THEN 'AppleMusic'
            WHEN u.url ~* '^https?://(www\.)?wikidata\.org/wiki/Q[0-9]+$' THEN 'Wikidata'
            WHEN u.url ~* '^https?://[a-z-]+\.wikipedia\.org/'            THEN 'Wikipedia'
            WHEN u.url ~* '^https?://(www\.)?discogs\.com/'               THEN 'Discogs'
            WHEN lt.name = 'official homepage'                            THEN 'Official'
       END AS kind,
       u.url,
       'MusicBrainz' AS source
FROM mb_raw.l_artist_url l
JOIN mb_raw.link k          ON k.id = l.link
JOIN mb_raw.link_type lt    ON lt.id = k.link_type
JOIN mb_raw.url u           ON u.id = l.entity1
JOIN ingest_stage.artist a  ON a.mb_id = l.entity0::int
WHERE k.ended IS DISTINCT FROM 't'
  -- NFR-05: URLs are community-edited and end up as links in the UI; only absolute http(s) URLs with a host are kept (no javascript:, data:, …).
  AND u.url ~* '^https?://[^/\s?#@]+(/|\?|#|$)';
DELETE FROM ingest_stage.external_link WHERE kind IS NULL;

-- Wikidata QID per artist (R-04 shared identifier): the lowest QID when several are linked (deterministic).
CREATE UNLOGGED TABLE ingest_stage.artist_qid AS
SELECT subject_id AS mbid, 'Q' || min(substring(url FROM 'Q([0-9]+)$')::bigint) AS qid
FROM ingest_stage.external_link WHERE kind = 'Wikidata' GROUP BY subject_id;

-- Prominence v1 (FR-012, docs/plans/phase-1.md): percentile of ln(1 + release groups) + 0.5·ln(1 + relations), ties broken by MBID.
CREATE UNLOGGED TABLE ingest_stage.artist_final AS
WITH rg AS (SELECT artist_mbid, count(*) AS n FROM ingest_stage.artist_release_group GROUP BY artist_mbid),
     rel AS (SELECT id AS mbid, count(*) AS n FROM (SELECT from_id AS id FROM ingest_stage.relation UNION ALL
                                                   SELECT to_id FROM ingest_stage.relation) x GROUP BY id),
     g AS (SELECT DISTINCT ON (artist_mbid) artist_mbid, family FROM ingest_stage.artist_genre
           ORDER BY artist_mbid, votes DESC, genre COLLATE "C")
SELECT a.mbid, a.kind, a.name, a.sort_name, a.disambiguation, a.country_code,
       a.begin_year, a.begin_month, a.begin_day, a.end_year, a.end_month, a.end_day, a.ended,
       g.family AS primary_genre_family,
       percent_rank() OVER (ORDER BY ln(1 + coalesce(rg.n, 0)) + 0.5 * ln(1 + coalesce(rel.n, 0)), a.mbid) AS prominence,
       'prominence-v1' AS prominence_version,
       q.qid AS wikidata_qid,
       current_setting('sonstellation.import_run_id')::uuid AS import_run_id
FROM ingest_stage.artist a
LEFT JOIN rg  ON rg.artist_mbid = a.mbid
LEFT JOIN rel ON rel.mbid = a.mbid
LEFT JOIN g   ON g.artist_mbid = a.mbid
LEFT JOIN ingest_stage.artist_qid q ON q.mbid = a.mbid;
CREATE UNIQUE INDEX ON ingest_stage.artist_final (mbid);

-- Search terms (FR-001, ADR 0003): name, sort name and aliases, normalised once here (unaccent is not immutable, so not in an index).
-- Normalisation: unaccent, lower case, apostrophes removed, other punctuation to spaces, spaces collapsed ("King's X" → "kings x").
CREATE UNLOGGED TABLE ingest_stage.artist_search_term AS
WITH terms AS (
    SELECT mbid, name AS term, 'name' AS origin FROM ingest_stage.artist
    UNION ALL SELECT mbid, sort_name, 'sort_name' FROM ingest_stage.artist
    UNION ALL SELECT a.mbid, al.name, 'alias' FROM mb_raw.artist_alias al JOIN ingest_stage.artist a ON a.mb_id = al.artist::int
),
normalised AS (
    SELECT mbid, term, origin,
           btrim(regexp_replace(regexp_replace(lower(unaccent(term)), '[''’`]', '', 'g'), '[^[:alnum:]]+', ' ', 'g')) AS normalised
    FROM terms
)
-- notable (search-ranking-v2, ADR 0003 amendment): the artist is in the top 5 % by prominence. Partial indexes over notable terms keep
-- typeahead for short, common input ("the") bounded; the search falls back to all terms when notable ones give too few hits.
SELECT DISTINCT ON (n.mbid, n.normalised) n.mbid AS artist_mbid, n.term, n.normalised, n.origin, (f.prominence >= 0.95) AS notable
FROM normalised n JOIN ingest_stage.artist_final f ON f.mbid = n.mbid
WHERE n.normalised <> ''
ORDER BY n.mbid, n.normalised, CASE n.origin WHEN 'name' THEN 0 WHEN 'alias' THEN 1 ELSE 2 END, n.term COLLATE "C";
