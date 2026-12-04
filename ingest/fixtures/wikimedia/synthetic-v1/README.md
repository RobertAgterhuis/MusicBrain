# Wikimedia snapshot fixture: synthetic-v1

**Synthetic, for tests only.** The QIDs are the real Wikidata items of fixture artists (from their MusicBrainz URL relations), but the
influence rows and the texts are made up to exercise the pipeline: a referenced and an unreferenced statement, a self-loop (dropped), a QID
no catalog artist carries (dropped), and a text in English and Dutch. Real snapshots are written by `Sonstellation.Ingest wikimedia-fetch`
and live outside the repo (ADR 0014, D-11).
