"""Regenerate src/Sonstellation.Infrastructure/Ingest/MusicBrainz/mb_raw.sql from musicbrainz-server's CreateTables.sql.

Usage: python scripts/gen-mb-raw.py <path-to-CreateTables.sql>
Source: https://github.com/metabrainz/musicbrainz-server/blob/master/admin/sql/CreateTables.sql (match the dump's SCHEMA_SEQUENCE).
"""
import re
import sys

TABLES = ("artist artist_alias artist_type area area_type iso_3166_1 gender l_artist_artist link link_type link_attribute "
          "link_attribute_type link_attribute_text_value link_attribute_credit release_group release_group_primary_type "
          "release_group_secondary_type release_group_secondary_type_join artist_credit artist_credit_name url l_artist_url "
          "genre genre_alias artist_tag tag artist_meta release_group_meta release_group_tag").split()

def columns(body):
    cols, depth = [], 0
    for line in body.split("\n"):
        st = line.strip()
        if not st or st.startswith("--"):
            continue
        if depth == 0:
            m = re.match(r"([a-z_0-9]+)\s+[A-Za-z]", st)
            if m and m.group(1).upper() not in ("CHECK", "CONSTRAINT", "PRIMARY", "UNIQUE"):
                cols.append(m.group(1))
        depth += st.count("(") - st.count(")")
    return cols

def main(path):
    sql = open(path, encoding="utf-8").read()
    out = ["-- mb_raw: staging copy of the MusicBrainz tables Sonstellation reads (ADR 0002, ADR 0014).",
           "-- Generated from musicbrainz-server admin/sql/CreateTables.sql (column order = dump file order). Every column is text: the dump is",
           "-- loaded losslessly with COPY and cast in the projection. Regenerate with scripts/gen-mb-raw.py when SCHEMA_SEQUENCE changes.",
           "CREATE SCHEMA IF NOT EXISTS mb_raw;", ""]
    for t in TABLES:
        m = re.search(r"CREATE TABLE " + t + r" \((.*?)\n\);", sql, re.S)
        if not m:
            sys.exit(f"table {t} not found")
        out.append(f"DROP TABLE IF EXISTS mb_raw.{t};")
        out.append(f"CREATE UNLOGGED TABLE mb_raw.{t} ({', '.join(c + ' text' for c in columns(m.group(1)))});")
    with open("src/Sonstellation.Infrastructure/Ingest/MusicBrainz/mb_raw.sql", "w", encoding="utf-8", newline="\n") as f:
        f.write("\n".join(out) + "\n")

if __name__ == "__main__":
    main(sys.argv[1])
