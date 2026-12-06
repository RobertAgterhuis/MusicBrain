-- Stage "prepare" of the Discogs pipeline (ADR 0017): a fresh dc_stage schema with the identifier map; the credits are then streamed in.
DROP SCHEMA IF EXISTS dc_stage CASCADE;
CREATE SCHEMA dc_stage;

-- R-04: identifiers only. A Discogs artist id resolves to an artist when exactly one catalog artist links to it (its MusicBrainz URL
-- relation "discogs.com/artist/<id>"); an id linked from two artists resolves to nobody rather than to a guess. MusicBrainz's
-- special-purpose artists ([unknown], [traditional], [anonymous], … and Various Artists) are placeholders, never artists (found on the full
-- dump: 109 k credits pointed at them).
CREATE UNLOGGED TABLE dc_stage.discogs_artist AS
SELECT d.discogs_id, (array_agg(d.mbid))[1] AS mbid
FROM (SELECT DISTINCT substring(e.url FROM '^https?://(?:www\.)?discogs\.com/artist/([0-9]+)')::bigint AS discogs_id, e.subject_id AS mbid
      FROM catalog.external_link e
      JOIN catalog.artist a ON a.mbid = e.subject_id
      WHERE e.kind = 'Discogs' AND e.url ~ '^https?://(www\.)?discogs\.com/artist/[0-9]+'
        AND a.name !~ '^\[.*\]$' AND a.mbid <> '89ad4ac3-39f7-470e-963a-56509c546377') d
GROUP BY d.discogs_id HAVING count(*) = 1;
CREATE UNIQUE INDEX ON dc_stage.discogs_artist (discogs_id);

CREATE UNLOGGED TABLE dc_stage.credit (release_id bigint NOT NULL, master_id bigint, year smallint, credited bigint NOT NULL,
                                       main bigint NOT NULL, category text NOT NULL);
