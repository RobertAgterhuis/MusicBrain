# 0018 — Worker, job queue, first-run setup and data updates

- **Status:** Proposed (slice 4.1)
- **Date:** 2026-12-06
- **Decision makers:** the user (product owner: D-49..D-54), Claude (proposal)
- **Related:** D-11, D-42, D-49, D-50, D-51, D-52, D-53, D-54; ADR 0002, 0004, 0009, 0014; kit rules 16, 17, 18

## Context

- D-49: the product ships first as a self-hosted Docker variant. A new installation shows a setup screen before the app. The visitor
  downloads and imports the full source data (D-11), sees the progress, gets the external-service keys explained (skippable) and sets
  their own admin account with a password (D-51). Later the admin is told when new source data exists and updates with one click
  (D-53). The database gets maintenance after every import (D-54).
- Today the import is a command-line tool (`Sonstellation.Ingest musicbrainz|wikimedia|discogs|wikimedia-fetch|migrate`). Its runs take
  minutes to an hour, and the input files were downloaded by hand.
- The user chose a worker container (D-50). The API keeps no Keycloak admin rights (D-42); only the worker uses the Keycloak bootstrap
  admin, and only during setup (D-51). Setup is served to loopback clients only (D-52).
- Kit rule 17: Quartz.NET for time-based jobs with a database lock released explicitly; a state machine with persisted instances and
  logged transitions; restart recovery. Kit rule 18: stream large input, give memory back after every large job.
- The disk incident of slice 2.8 (CLAUDE.md note 27): an import filled the Docker disk. Every download and import must check free space
  first.

## Decision (proposed)

1. **One worker process.** `Sonstellation.Ingest` gets a `worker` mode: a generic host with a `BackgroundService` that claims jobs. The
   command-line commands stay for development and CI. Compose gets a `worker` service with a `data` volume for downloads.
2. **Job queue in Postgres**, schema `ops`:
   - `ops.job`: id, kind, state (`queued → running → succeeded | failed | cancelled`), requested_by, timestamps, step, progress (bytes /
     total, rows), lease_until and an error code. Claimed with `FOR UPDATE SKIP LOCKED` plus a lease that a heartbeat renews. A
     restarted worker takes over an expired lease, and the job resumes at its last finished step: every step is idempotent (ADR 0014).
   - `ops.job_log`: at most 500 lines per job, never secrets.
   - `ops.installation`: one row with the setup phase and `completed_at`. Once completed, it never goes back.
3. **Job kinds and steps:**
   - `download` (per source): free-disk check (estimate × 2.5 for extraction and database growth, refused below that), HTTP range resume,
     checksum against the published one;
   - `import` (per source): the existing pipelines;
   - `maintenance`: `ANALYZE`, then `REINDEX CONCURRENTLY` of indexes whose estimated bloat exceeds a threshold;
   - `update-check`: a daily Quartz trigger with a database lock;
   - `first-admin`.
   A setup or update run is a chain of these jobs in a fixed order: MusicBrainz → Wikimedia → Discogs → maintenance.
4. **Sources** from their official locations only (MusicBrainz full export `LATEST`, the Discogs data dumps, the Wikimedia API with a
   User-Agent naming the installation's contact). An allow-list of hosts, no redirects off it, and a size cap per file.
5. **First admin (D-51).**
   - The setup screen sends e-mail and password over loopback to the API. The API stores the job payload encrypted with Data Protection,
     purpose `setup.first-admin`, in the existing key ring.
   - The worker decrypts it, creates the Keycloak user with the `admin` role through the admin REST API (bootstrap credentials from the
     environment), then wipes the payload in the same transaction that marks the job done.
   - After `ops.installation.completed_at` is set, the API refuses every setup call.
6. **Access.**
   - Setup endpoints (`/api/v1/setup/*`) answer only while setup is not completed, and only to a loopback client: the vouched client IP,
     the same rule as rate limiting (D-52).
   - Admin job endpoints (`/api/v1/admin/jobs`, update now, maintenance now) need the `AdminOnly` policy.
   - The API's database role may insert jobs and read progress; only the worker's role may update them.
7. **Web.** Until setup is completed, middleware sends every page to `/[locale]/setup`. Progress is polled every 2 s; no WebSocket.

## Consequences

- One more container and schema. In return, imports survive a closed browser or an API restart, and setup, updates and maintenance share
  one mechanism.
- A password passes through the database, encrypted and briefly. This is recorded in the processing register; the alternative (the API
  calling Keycloak) would break D-42.
- The data volume needs room for the dumps: about 10 GB compressed for MusicBrainz plus 11 GB for Discogs, more while extracting. The
  setup screen states the estimate before anything starts.

## Open points (to settle in slice 4.1)

- Exact checksum files per source, and whether MusicBrainz `LATEST` and the Discogs listing give stable sizes for the estimate.
- The bloat estimate query (pgstattuple is not in the default image; an estimate from `pg_stats` may be enough).
