#!/bin/sh
# Packs ingest/fixtures in the shapes the real sources publish (ADR 0018 §4), for the setup journey's fixture server (setup.spec.ts):
#   musicbrainz/LATEST, musicbrainz/<folder>/{mbdump.tar.bz2, mbdump-derived.tar.bz2, SHA256SUMS (binary mode: "hash *name")}
#   discogs/discogs_<date>_releases.xml.gz, discogs/discogs_<date>_CHECKSUM.txt ("hash name")
# Runs in busybox (bzip2, gzip, tar, sha256sum); /fixtures is the repository's ingest/fixtures (read-only), /out the served folder.
set -eu
mb_folder=20261202-002233
discogs_date=20261201
derived="artist_meta artist_tag release_group_meta release_group_tag tag"
src=/fixtures/musicbrainz/$mb_folder
out=/out
rm -rf "$out/musicbrainz" "$out/discogs"
mkdir -p "$out/musicbrainz/$mb_folder" "$out/discogs"

core_list=""
derived_list=""
for path in "$src"/mbdump/*; do
  table=$(basename "$path")
  case " $derived " in
    *" $table "*) derived_list="$derived_list mbdump/$table" ;;
    *) core_list="$core_list mbdump/$table" ;;
  esac
done
markers=""
for m in TIMESTAMP SCHEMA_SEQUENCE REPLICATION_SEQUENCE COPYING; do [ -f "$src/$m" ] && markers="$markers $m"; done

cd "$src"
# shellcheck disable=SC2086 # word splitting of the file lists is intended
tar -cf - $markers $core_list | bzip2 -9 > "$out/musicbrainz/$mb_folder/mbdump.tar.bz2"
# shellcheck disable=SC2086
tar -cf - $markers $derived_list | bzip2 -9 > "$out/musicbrainz/$mb_folder/mbdump-derived.tar.bz2"
cd "$out/musicbrainz/$mb_folder"
{ for f in mbdump.tar.bz2 mbdump-derived.tar.bz2; do echo "$(sha256sum "$f" | cut -d' ' -f1) *$f"; done; } > SHA256SUMS
echo "$mb_folder" > "$out/musicbrainz/LATEST"

name=discogs_${discogs_date}_releases.xml.gz
gzip -9 -c "/fixtures/discogs/discogs_${discogs_date}_releases.xml" > "$out/discogs/$name"
cd "$out/discogs"
echo "$(sha256sum "$name" | cut -d' ' -f1) $name" > "discogs_${discogs_date}_CHECKSUM.txt"
echo "packed:"; find "$out" -type f | sort
