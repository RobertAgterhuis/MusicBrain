"""Cut a small, real MusicBrainz fixture out of an extracted dump (ADR 0014 §10, D-11: CI runs on fixtures).

Usage (from backend/):
  python -I scripts/make-mb-fixture.py <extracted-dump-dir> <out-dir> [--hops 2]

Seeds: the artists of the Phase 1 demo and the duplicate-name case. The subset is their N-hop neighbourhood over artist–artist links;
every other table is filtered to rows that reference kept rows, so the fixture is a consistent mini-dump in the same COPY format.
A MANIFEST.json lists row counts and SHA-256 per file; the same dump + script version always gives the same files.
"""
import hashlib
import json
import os
import shutil
import sys

SCRIPT_VERSION = "mb-fixture-v2"  # v2: release_group_tag (genre fallback)
SEED_GIDS = {  # MBID → name, checked against the 2026-12-02 dump
    "c8f5272e-8a94-4807-9099-70181e92fc46": "King’s X",
    "5b11f4ce-a62d-471e-81fc-a69a8278c7da": "Nirvana (US, 1987)",          # duplicate-name case for search (FR-001) …
    "9282c8b4-ca0b-4c6b-b7e3-4f7762dfc4d6": "Nirvana (UK, 1967)",          # … the 60s band from the UK
    "28503ab7-8bf2-4666-a7bd-2644bfc7cb1d": "Dream Theater",
    "bf659d74-0b61-488c-8a7d-594f43bed9e0": "Bo Diddley",
    "7dc8f5bd-9d0b-4087-9f73-dc164950bbd8": "Queens of the Stone Age",
    "ea0f2a37-7007-4217-a812-396227f5013a": "Kyuss",
}
FULL_TABLES = ["artist_type", "area_type", "gender", "link_type", "link_attribute_type", "release_group_primary_type",
               "release_group_secondary_type", "genre", "genre_alias"]


def rows(path):
    with open(path, encoding="utf-8", newline="\n") as f:
        for line in f:
            yield line, line.rstrip("\n").split("\t")


def write(out_dir, table, lines):
    path = os.path.join(out_dir, "mbdump", table)
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        f.writelines(lines)
    return len(lines)


def main(src, out_dir, hops):
    mb = os.path.join(src, "mbdump")
    os.makedirs(os.path.join(out_dir, "mbdump"), exist_ok=True)

    seeds = {cols[0] for _, cols in rows(os.path.join(mb, "artist")) if cols[1] in SEED_GIDS}
    if len(seeds) != len(SEED_GIDS):
        sys.exit(f"expected {len(SEED_GIDS)} seed artists, found {len(seeds)}")
    links = [(cols[0], cols[1], cols[2], cols[3]) for _, cols in rows(os.path.join(mb, "l_artist_artist"))]
    keep = set(seeds)
    for _ in range(hops):
        nxt = set(keep)
        for _id, _link, e0, e1 in links:
            if e0 in keep or e1 in keep:
                nxt.update((e0, e1))
        keep = nxt

    counts = {}
    artist_lines, areas = [], set()
    for line, cols in rows(os.path.join(mb, "artist")):
        if cols[0] in keep:
            artist_lines.append(line)
            areas.update(c for c in (cols[11], cols[17], cols[18]) if c != "\\N")
    counts["artist"] = write(out_dir, "artist", artist_lines)
    counts["artist_alias"] = write(out_dir, "artist_alias", [l for l, c in rows(os.path.join(mb, "artist_alias")) if c[1] in keep])
    counts["area"] = write(out_dir, "area", [l for l, c in rows(os.path.join(mb, "area")) if c[0] in areas])
    counts["iso_3166_1"] = write(out_dir, "iso_3166_1", [l for l, c in rows(os.path.join(mb, "iso_3166_1")) if c[0] in areas])

    laa = [l for l, c in rows(os.path.join(mb, "l_artist_artist")) if c[2] in keep and c[3] in keep]
    lau, urls = [], set()
    for l, c in rows(os.path.join(mb, "l_artist_url")):
        if c[2] in keep:
            lau.append(l)
            urls.add(c[3])
    link_ids = {l.split("\t")[1] for l in laa + lau}
    counts["l_artist_artist"] = write(out_dir, "l_artist_artist", laa)
    counts["l_artist_url"] = write(out_dir, "l_artist_url", lau)
    counts["url"] = write(out_dir, "url", [l for l, c in rows(os.path.join(mb, "url")) if c[0] in urls])
    counts["link"] = write(out_dir, "link", [l for l, c in rows(os.path.join(mb, "link")) if c[0] in link_ids])
    for t in ("link_attribute", "link_attribute_text_value", "link_attribute_credit"):
        counts[t] = write(out_dir, t, [l for l, c in rows(os.path.join(mb, t)) if c[0] in link_ids])

    acn = [l for l, c in rows(os.path.join(mb, "artist_credit_name")) if c[2] in keep]
    credits = {l.split("\t")[0] for l in acn}
    counts["artist_credit_name"] = write(out_dir, "artist_credit_name", acn)
    counts["artist_credit"] = write(out_dir, "artist_credit", [l for l, c in rows(os.path.join(mb, "artist_credit")) if c[0] in credits])
    rg = [l for l, c in rows(os.path.join(mb, "release_group")) if c[3] in credits]
    rg_ids = {l.split("\t")[0] for l in rg}
    counts["release_group"] = write(out_dir, "release_group", rg)
    counts["release_group_meta"] = write(out_dir, "release_group_meta", [l for l, c in rows(os.path.join(mb, "release_group_meta")) if c[0] in rg_ids])
    counts["release_group_secondary_type_join"] = write(
        out_dir, "release_group_secondary_type_join", [l for l, c in rows(os.path.join(mb, "release_group_secondary_type_join")) if c[0] in rg_ids])

    tags_lines = [l for l, c in rows(os.path.join(mb, "artist_tag")) if c[0] in keep]
    rg_tag_lines = [l for l, c in rows(os.path.join(mb, "release_group_tag")) if c[0] in rg_ids]
    tag_ids = {l.split("\t")[1] for l in tags_lines + rg_tag_lines}
    counts["release_group_tag"] = write(out_dir, "release_group_tag", rg_tag_lines)
    counts["artist_tag"] = write(out_dir, "artist_tag", tags_lines)
    counts["tag"] = write(out_dir, "tag", [l for l, c in rows(os.path.join(mb, "tag")) if c[0] in tag_ids])
    counts["artist_meta"] = write(out_dir, "artist_meta", [l for l, c in rows(os.path.join(mb, "artist_meta")) if c[0] in keep])

    for t in FULL_TABLES:
        shutil.copyfile(os.path.join(mb, t), os.path.join(out_dir, "mbdump", t))
        counts[t] = sum(1 for _ in open(os.path.join(mb, t), encoding="utf-8"))
    for marker in ("TIMESTAMP", "SCHEMA_SEQUENCE", "REPLICATION_SEQUENCE", "COPYING"):
        if os.path.exists(os.path.join(src, marker)):
            shutil.copyfile(os.path.join(src, marker), os.path.join(out_dir, marker))

    manifest = {"script": SCRIPT_VERSION, "seeds": SEED_GIDS, "hops": hops, "files": {}}
    for t in sorted(counts):
        with open(os.path.join(out_dir, "mbdump", t), "rb") as f:
            manifest["files"][t] = {"rows": counts[t], "sha256": hashlib.sha256(f.read()).hexdigest()}
    with open(os.path.join(out_dir, "MANIFEST.json"), "w", encoding="utf-8", newline="\n") as f:
        json.dump(manifest, f, indent=2, sort_keys=True)
        f.write("\n")
    print(json.dumps({k: v["rows"] for k, v in manifest["files"].items()}))


if __name__ == "__main__":
    hops = int(sys.argv[sys.argv.index("--hops") + 1]) if "--hops" in sys.argv else 2
    main(sys.argv[1], sys.argv[2], hops)
