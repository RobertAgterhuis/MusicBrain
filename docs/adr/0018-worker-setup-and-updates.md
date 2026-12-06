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

## Open points (settled in slice 4.1)

- **Checksums and sizes per source** (checked 2026-12-06):
  - MusicBrainz: `https://data.metabrainz.org/pub/musicbrainz/data/fullexport/LATEST` holds the folder name (`20261205-002220
`). Each
    folder has `SHA256SUMS` (`hash *name`, binary mode), `MD5SUMS` and a GPG `.asc` per file. The HTML listing rounds sizes ("7G"); a
    `HEAD` gives the exact `Content-Length` (`mbdump.tar.bz2` 7,813,886,183 bytes, `Accept-Ranges: bytes`, an `ETag`). The worker uses
    SHA-256 only (MD5 is refused by `checksum-file-v1`); the GPG signature is not checked (BACKLOG: needs the MetaBrainz key pinned).
  - Discogs: `https://data.discogs.com/?prefix=data%2F2026%2F` lists the files (no sizes); a file is fetched with
    `?download=data%2F2026%2F<name>`. Each month has `discogs_YYYYMMDD_CHECKSUM.txt` (`hash name`, SHA-256). Served by Cloudflare without a
    redirect; ranges work (206); `HEAD` gives the exact size (releases 11,416,941,228 bytes). The S3 bucket answers 403 directly.
  - So the estimate for rule `disk-check-v1` is the sum of the `HEAD` sizes, exact. Real samples of both checksum files are test fixtures.
- **Bloat estimate:** left to slice 4.4 (maintenance), which owns the query; 4.1 ships the `maintenance` job kind with a stub
  (`IDatabaseMaintenance`, logs "arrives in slice 4.4").

## Implementation in slice 4.1 (Claude's choices, to review at the gate)

- **Own EF context** `OpsDbContext` (schema `ops`, history `ops.__ef_migrations_history`), applied by `Ingest migrate` and at worker
  start. Extra columns beyond §2: `lease_owner`, `completed_steps text[]` (resume), `result jsonb` (resolved release, so a resume never
  re-resolves a newer `LATEST`), `cancel_requested_at`, `chain_id` + `chain_order`, `attempt`, `payload jsonb` (never secrets) and
  `encrypted_payload bytea` (wiped when the job ends, in the same transaction).
- **Rules (Domain, Critical tier, Stryker):** `job-state-v1` (queued→running|cancelled; running→running (takeover), queued (release),
  succeeded, failed, cancelled; final states final), `job-chain-v1` (download + import per source in the order MusicBrainz → Wikimedia →
  Discogs, then maintenance; a job starts only when every earlier one succeeded; a failed or cancelled one cancels the rest),
  `disk-check-v1` (required = ⌈estimate × 2.5⌉, overflow refused), `checksum-file-v1` (strict parser, a bad or duplicate line rejects
  the whole file), `installation-v1` (forward only).
- **Claim and lease:** `FOR UPDATE SKIP LOCKED`, lease 60 s from the database clock (`now()`), heartbeat every 20 s. A second fence: the
  claimer takes a session advisory lock on the job and holds it for the whole run, so a worker that is frozen but alive keeps the job
  even if its lease ran out; another worker cannot take it over until the connection dies (safety over liveness: a side effect never
  runs twice at once). Every write is fenced by `lease_owner` + `attempt` + `running`; a lost lease ends the run without writing.
- **Cancel** is a request (`cancel_requested_at`); only the worker moves a job (queued jobs at its next poll, a running one at its next
  heartbeat). The API role has `UPDATE(cancel_requested_at)` only.
- **One chain at a time:** enqueue takes a transaction advisory lock and returns nothing while a chain is queued or running (409 for 4.2).
- **Download:** allow-list `data.metabrainz.org`, `data.discogs.com` (https only; exact host; no user info); redirects followed by hand
  (≤ 5), each checked against the list; size cap per file (32 GiB) before the first byte; resume from `<file>.part` with `Range` +
  `If-Range` (ETag kept next to it), a 206 must start where asked, a 200 restarts; 3 attempts on network errors; a 2 min idle timeout
  per read and 1 min for listings. A file already there is verified instead of fetched (an update re-run downloads nothing).
- **MusicBrainz extraction:** the worker streams `mbdump.tar.bz2` and `mbdump-derived.tar.bz2` and writes only the markers and the
  tables the pipeline loads (taken from `mb_raw.sql`): regular files only, no links, no `..`, no absolute names, per-file and total caps;
  into a staging folder that is renamed when complete. New dependency **SharpZipLib 1.4.2 (MIT)** for bzip2 (.NET has none); it is
  single-threaded, so extraction of the full dump takes a while (to measure in 4.2).
- **Wikimedia** "download" is the existing API fetch (`WikimediaFetcher`) for the top 10 k artists, after the MusicBrainz import; without
  `Wikimedia__UserAgent` the job fails with `configuration_missing`.
- **Import** wraps the existing pipelines unchanged and reports the stage from `catalog.import_run` every 5 s. Before it, `disk-check-v1`
  on the database disk when `Worker__DatabaseDiskPath` is set (compose mounts the Postgres volume read-only for that), otherwise a warning.
- **Errors:** jobs end with a stable code (`JobErrorCodes`); an unknown exception logs only its type, never its message (paths, hosts).
- **Roles:** `sonstellation_ops_api` (SELECT on job/log/installation, INSERT job, UPDATE(cancel_requested_at)) and
  `sonstellation_ops_worker` (job and log read/write, installation SELECT/UPDATE), NOLOGIN, ready for the least-privilege logins of the
  hosting slice. The connection strings are unchanged in 4.1: both still connect as the owner.
- **Installation:** the row is seeded `not_started`; a trigger refuses any move backwards, a delete or a truncate. An existing,
  populated installation also starts as `not_started`: slice 4.2 must mark it completed when the catalogue is already there.
- **Not used:** Quartz (no time-based job yet; the daily update check in 4.3 decides).
