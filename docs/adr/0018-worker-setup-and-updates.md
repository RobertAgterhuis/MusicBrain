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

## Review fixes (4.1 review, 2026-12-07)

The independent review of the lane found four Medium and eight Low points. Each fix below is the option chosen as right for a self-hosted
product (Claude's choices, to review at the gate). Where a fix replaces a choice above, this section wins.

- **M1 — heartbeat survives a transient error.** A failed heartbeat (database restart, network blip) no longer ends the run. The heartbeat
  logs it and keeps trying. The run stops only on *lost*, on *cancel requested*, or when heartbeats have failed for longer than the lease
  (60 s). After that, another worker may already hold the job, so the run counts as lost and is cancelled without writing an outcome. The
  heartbeat loop never rethrows from its clean-up.
- **M2 — no mass delete from short input.** Several layers of defence:
  - A tar member shorter than its header fails the extraction (`archive_invalid`).
  - An empty core table (`artist`, `artist_credit`, `artist_credit_name`, `l_artist_artist`, `l_artist_url`, `link`, `link_type`,
    `release_group`, `url`) fails the extraction. `MusicBrainzPipeline` also refuses it at staging, for the command line.
  - Rule **`delete-guard-v1`** (Domain, Critical): inside the apply transaction, the rows of `catalog.artist` and those of each source in
    `catalog.relation` are counted first. If the apply would delete more than 5 % of the artists, or of one source's relations, it rolls
    back whole (`delete_guard`) and nothing changes. Counting per source (automated security review after the merge): with 12 M Discogs
    credits, 5 % of the whole relation table is more than all of MusicBrainz's own relations, so a whole-table count guarded nothing. The guard
    can be lifted for one run only, when the source really shrank: `allowLargeDelete` in the import job's payload, set only by an
    administrator's enqueue (`JobService`, `AdminOnly`), or `--allow-large-delete` on the command line. The worker logs a warning when it
    is set.
  - A resumed download verifies its finished file again (SHA-256) before it is used. A file changed while no worker held the job is
    deleted and fails `checksum_mismatch`.
  - Concurrent enqueues create exactly one chain (tested with twelve at once).
- **M3 — rule `disk-check-v2`** replaces v1:
  - The demand is split into files (the download, × 2 when it is extracted) and database growth (2.5 × the input).
  - When the data folder and the database are on one file system, both are counted against that disk. The same holds when the database
    disk is unknown (`Worker__DatabaseDiskPath` not set) or the file-system identity cannot be read: the check stays conservative.
  - On Linux the identity is the device of the mount holding the path (`/proc/self/mountinfo`). Two Docker volumes on one disk therefore
    count as one disk.
  - **Known limitation:** under Docker Desktop (Windows, macOS) every volume lives on the VM's virtual disk. That disk reports its own
    free space, not the host's, and it only grows. The check cannot see the host drive filling up: that caused the note-27 incident. The
    how-to tells the operator to cap the Docker disk below the host's free space (Docker Desktop → Settings → Resources → Disk image size)
    and to keep the disk image on a drive with room.
- **M4 — the data folder is cleaned up.** Every delete goes through `DataPaths.Resolve` (never outside the data folder) and is written to the
  job's log before it happens. A lost lease stops the clean-up before anything else is deleted.
  - After an import of the chain's own download succeeds: older releases of that source go, the current `extracted/` folder goes, and the
    Wikimedia snapshot of that chain goes. The current archive stays, so the import can run again without a download.
  - After a download fails or an administrator cancels it: its `.part` files, ETags and half-done extraction go.
  - When the worker stops (shutdown) or loses its lease, nothing is deleted, because the next holder resumes those files.
  - At worker start, `.part` files that no unfinished chain will resume are removed.
  - A folder that is not named like a release (`YYYYMMDD` or `YYYYMMDD-HHMMSS`) is never touched.
- **L1:** a claim that fails after it took the job lock releases it explicitly (`pg_advisory_unlock_all`) before the connection returns
  to the pool.
- **L2:** the ingest/worker data source sets TCP keepalive to 30 s, so a dead lock connection is noticed. **Stuck-job recovery:** if a
  worker hangs while its connection stays alive, the job lock holds and no other worker takes the job over (safety over liveness, see
  above). The operator restarts the worker container (`docker compose restart worker`). The connection closes, the lock is released, and
  the next worker resumes the job at its last finished step.
- **L3:** the Wikimedia fetch uses the same discipline as the dump downloads:
  - https on the default port, no user info, and exact hosts only: `query.wikidata.org`, `www.wikidata.org`, `wikidata.org`, and
    `{lang}.wikipedia.org` with lang `[a-z-]{2,12}`;
  - redirects followed by hand (at most 5, GET only), each hop checked against those hosts;
  - a 64 MiB cap per response (`file_too_large`).
- **L4:** the dump allow-list also requires the default port: another port on a listed host is another service.
- **L6:** migration `ApiInsertsOnlyQueuedJobs`. The API role gets column-level INSERT on the columns of a new job only. A trigger refuses,
  for every role, an insert that is not a fresh queued job (state `queued`, attempt 0, no progress, lease, timing, cancel or result).
- **L7:** the worker id is `MachineName:ProcessId:<8 hex>`. Two worker processes in one container, or a restart that reuses a PID, never
  share an id.
- **L8:** a cancel request is audited (`JobCancelRequested`: who, when, `job:<id>`; never the payload). The audit row is written in the same
  statement as the request. The future least-privilege API login therefore needs INSERT on `admin.audit` as well as its ops grants. The
  worker prunes finished chains older than 90 days once a day, whole chains only, with their logs. `ops.job.requested_by` is in the
  processing register.
- **L9:** compose runs the API and the worker in one environment (`SONSTELLATION_ENVIRONMENT`, default `Development` for local work), with
  the same Data Protection settings (`DataProtection__CertificatePath` / `__CertificatePassword`) and the same key ring
  (`admin.data_protection_key`, application name `Sonstellation`).
  - Outside Development the worker refuses to start without a protected key ring.
  - The payload protector also refuses to encrypt or decrypt with an unprotected ring that is not allowed.
  - **Before slice 4.2** stores the first admin's password, both services must move to a protected key ring: a certificate in the
    environment, never in git.

## Slices 4.3 and 4.4: data updates and database maintenance (Claude's choices, 2026-12-07, to review at the gate)

Requirements: D-53 (the worker checks daily, the admin screen shows "new data available" and "Update now", free-disk check first) and
D-54 (maintenance after every import plus an admin card). Every choice below names the alternative that was not taken.

### The daily check (rule `update-check-schedule-v1`)

- **No Quartz.NET (deviation from kit rule 17).** A row in `ops.schedule` (`name`, `next_run_at`, `last_run_at`) is due-checked by the
  worker loop between jobs with `SELECT … FOR UPDATE SKIP LOCKED`, and the `update-check` job is inserted in the same transaction as the
  schedule moves on. *Alternative:* a Quartz trigger with its own job store. Not taken: a second scheduler, eleven more tables and a
  second lock mechanism for one daily job; the queue already gives locking, restart recovery, logs, retention and fencing.
- The interval is 24 h plus a jitter of 0–60 min (drawn per run), so several installations do not hit the sources at the same minute.
  The row is seeded with `epoch`, and the check waits while `ops.installation` is not `completed`: the **first check runs right after
  setup** (`SetupIncomplete` is reported, nothing is enqueued before). While another chain is unfinished the schedule moves 15 minutes on
  and enqueues nothing, so **two checks never run at once** and an update never waits behind a check. Eight concurrent callers on a due
  row: exactly one enqueues (integration test).
- The worker may now insert jobs: column-level `INSERT` on `ops.job` (the same columns as the API), and the insert trigger still demands a
  fresh queued job. *Alternative:* a hosted service in the API enqueues. Not taken: the API would need the scheduling, and with several API
  instances the lock would be the same anyway.

### What is checked (rule `source-release-v2`; v1 before the review below) and stored

- MusicBrainz: the release named in `LATEST` and the sizes of both archives (HEAD). Discogs: the newest month that lists **both** the
  releases file and its `CHECKSUM` file (the download needs both; an uploading month without a checksum is skipped — this also changes the
  download job's choice). Wikimedia has no releases: "refresh offered" when its last import finished more than 30 days ago.
- `ops.source_status` per source: available release, size, when it was seen, `checked_at` and an error code. **A failed check keeps the
  last good answer** and records `source_unavailable` (or the downloader's own code), logs a warning and the job still **succeeds**: a
  network failure is not a failed queue. *Alternative:* fail the job. Not taken: a red chain every night the source is down, and the
  admin would lose the last known release.
- The installed release is **computed live** from the newest completed `ingest.import_run` per source, never stored at check time
  (*alternative*), so the card is right immediately after an update. MusicBrainz names a release `20261202-002233` (folder) but the import
  records the dump's `TIMESTAMP` `2026-12-02 00:22:34.348957+00`: the comparison allows one hour (verified on the local dump, read only).
- Outbound requests go only through the 4.1 downloader (host allow-list, manual redirects, no redirect off the list).

### Admin API and screen

- `GET /api/v1/admin/data-status[?sources=…]`, `POST /api/v1/admin/data-updates`, `POST /api/v1/admin/data-status/check`,
  `GET /api/v1/admin/database`, `POST /api/v1/admin/database/maintenance`: `AdminOnly`, re-checked in the application layer; each POST is
  audited **in the transaction that enqueues** (`data_update_requested`, `update_check_requested`, `maintenance_requested`); 409 while a
  chain is unfinished; an update is 422 with `requiredBytes`, `freeBytes` and `disk` when rule `disk-check-v2` (summed over the chosen
  sources) refuses on the worker's last measurement.
- **The worker measures its disks** every minute and after each job into `ops.disk_probe` (one row), because the API cannot see the
  worker's volumes; it also flags a Docker Desktop / WSL 2 kernel (`virtualDisk`), whose free space is the virtual disk's (review 4.1, M3).
  A measurement older than 5 minutes is shown with a warning ("is the worker running?") and **refuses nothing**: the download job checks
  again before it writes. *Alternative:* refuse without a fresh probe. Not taken: an admin could not start an update while the worker is
  briefly restarting, and the job's own check is the real guard.
- The time estimate is the sum of the durations of the newest succeeded download and import per chosen source plus maintenance; without
  that history the confirmation says the first update can take hours. *Alternative:* a bytes-per-second model. Not taken: no data yet to
  fit it.
- **Large-delete override (rule `large-delete-override-v2`)**: the box appears, and the API accepts `allowLargeDelete`, only for a chosen
  source whose newest finished import failed with `delete_guard`; only that source's import job gets the flag, and the audit row names it.
  v2 (review M1, below): the override is bound to the **release that was refused**.
- "The app stays usable" (confirmation text) is verified: the pipelines apply upserts and deletes in one transaction with row locks only,
  readers see the old rows until the commit (MVCC), the result cache is keyed by the data version, and maintenance never takes a lock that
  blocks reads (`VACUUM` without `FULL`, `REINDEX … CONCURRENTLY`).
- **No account-menu indicator** for new data. MusicBrainz publishes twice a week, so it would be lit most of the time, and `/api/account`
  is cookie-only by design. → BACKLOG proposal.
- The page refreshes its server render every 5 s while a chain runs (`router.refresh()`), no client-side fetching: one loop for the
  page, paused while the tab is hidden and caught up at once when it is shown again (review L5). Choosing sources
  reloads the page with `?sources=`, so the disk rule is never copied into the browser.

### Maintenance (rule `maintenance-v2`; v1 before the review below), replacing the 4.1 stub

Steps, each resumable (`completed_steps`) and reported in the job's result JSON:

1. **Leftovers**: invalid indexes named `…_ccnew[N]` / `…_ccold[N]` in `catalog` (what an interrupted `REINDEX CONCURRENTLY` leaves) are
   dropped with `DROP INDEX CONCURRENTLY IF EXISTS`, identifiers through `format('%I.%I')`. Valid indexes with such names are kept.
2. **`VACUUM (ANALYZE)` of every catalogue table** (relkind `r`/`m`). *Alternative:* only tables the statistics counters call changed, or
   `ANALYZE` alone. Not taken: the counters are flushed asynchronously, so right after an import they can miss it; plain `VACUUM` also
   makes the space of deleted rows reusable and sets the visibility map that index-only scans need. Never `VACUUM FULL` (it locks).
3. **Bloat estimate from the statistics** (`pg_class`, `pg_stats`; an ioguix-style btree estimate: 8-byte alignment, 24-byte page header,
   16-byte btree special space, 4-byte line pointer, fillfactor 90 unless set). An index whose columns lack statistics is skipped, never
   guessed. *Alternative:* `pgstatindex` (`pgstattuple`). Not taken: it reads the whole index and needs an extension. Measured on the
   fixtures: the estimate of two indexes 3.4 ms against `pgstatindex` 8.1 ms on a 1,346-page index; all 18 catalogue indexes 3.4 ms
   (plan + run). The estimate's cost grows with the number of indexes, not with their size, which is why it was chosen for the full dump.
4. **`REINDEX INDEX CONCURRENTLY`** when the estimated bloat is at least **30 % of the index and at least 64 MiB**, after a disk check on
   the **database's** disk (rule `reindex-space-v1`, see the review below). Without room the index is
   **skipped with a warning and the run continues** (*alternative:* fail the job — not taken: the rest of the maintenance is still useful).
   Sizes before and after are logged and reported.

- Only the `catalog` schema: `personal.*`, `admin.*` and `ops.*` are never touched (tested with a scratch schema).
- Measured on the fixtures (throwaway stack, 10 tables, 18 indexes): a full run 107–205 ms. Integration tests: deleting 90 % of a table
  raises the estimate to ≥ 70 % of the index; maintenance rebuilds it and the rebuilt size is within ±25 % of the prediction.

### A least-privilege worker (not granted now)

The worker still connects as the database owner (BACKLOG with D-20). A dedicated worker role would need: `CONNECT` on the database;
`USAGE` on `catalog`, `ingest`, `ops`; the pipelines' DML on `catalog` and `ingest` plus `CREATE` for their staging tables; on `ops` what
the migration grants the worker role; **`MAINTAIN` on every catalogue table** (PostgreSQL 17+, or membership of `pg_maintain`) for
`VACUUM`, `ANALYZE` and `REINDEX … CONCURRENTLY`; `SELECT` on the catalogue tables for `pg_stats`; and — the one gap — **ownership** of
the catalogue indexes for `DROP INDEX` of a leftover, which `MAINTAIN` does not cover. Option for then: run the leftover clean-up through
a `SECURITY DEFINER` function owned by the schema owner that accepts only invalid `_cc(new|old)N` indexes in `catalog`.

### Review of 4.3 and 4.4 (independent review of `96d76f0`, fixed 2026-12-07)

- **M1 — the override is bound to a release (rule `large-delete-override-v2`).** v1 lifted the guard for "the next import of that
  source", which is whatever release the new chain downloads: between the refusal and the click a newer dump can appear, and the
  administrator would approve a delete they never saw refused. Now the refused import stores its release in the job result
  (`{"refusedVersion": …}`, the chain's download version), the override payload carries `allowLargeDelete` + `forVersion`, and
  `ImportJobRunner` honours it only when the release it is about to apply **equals** `forVersion` (`LargeDeleteOverride.Honours`, Critical
  tier). Otherwise the guard applies as usual and the job fails with `delete_guard` again — recording the new release, which can then be
  approved in turn. The box and the confirmation name the release; the audit row reads `allow-large-delete:discogs@20261201`. A refusal
  that recorded no release (an import from a path, without a download) offers no override. `JobService.EnqueueImportChainAsync` lost its
  `allowLargeDelete` parameter: an unbound lift is never honoured, so offering it would be a switch that does nothing.
  *Alternative:* pin the new chain's download to the refused release. Not taken: the sources only keep recent dumps, so a pinned download
  can fail days later, and "apply an old release" is a different feature than "approve this delete".
- **M2 — rule `reindex-space-v1`.** v1 asked for one copy of the index, and measured the **data folder's** disk when
  `Worker__DatabaseDiskPath` was not set. A rebuild writes a full copy and may spill its sort to temporary files of about the same size,
  the write-ahead log can grow to `max_wal_size` meanwhile, and a full database disk stops PostgreSQL — under Docker Desktop it took
  Docker down with it (working note 27: the C: disk incident, the Docker disk lost). So: free ≥ **2 × the index + `max_wal_size`** (read
  from `pg_settings`) **+ a reserve of max(2 GiB, 5 % of the disk)**, measured on `Worker__DatabaseDiskPath` only. Without that path
  **no index is rebuilt**: every due index is reported as skipped (`database_disk_unknown`) with a warning on the card and in the log;
  vacuum and analyse still run. *Alternative:* fall back to the data folder's disk. Not taken: it is a different disk in the documented
  compose setup, so the number says nothing. The download/import check (`disk-check-v2`) is unchanged.
- **L1 — leftovers on every attempt.** The leftovers step was skipped on a resumed attempt (`completed_steps`), exactly when the attempt
  before may have died inside a rebuild. It now runs at the start of every attempt, and a rebuild that fails (`PostgresException`) has its
  own invalid `…_ccnew` dropped at once; the index is reported as skipped (`rebuild_failed`), the old index stays in use and the run goes
  on with the next index. *Alternative:* fail the job on the first failed rebuild. Not taken: the other indexes and the report are still
  worth having, and the warning is on the card.
- **L2 — a valid `_cc*` index** is reported as a warning (`suspect_index_name`) and never rebuilt: rebuilding it would create
  `…_ccnew_ccnew` names and hide that something is off. It is not dropped either (it may be in use).
- **L3 — contract.** The three POSTs document `409` (`ProblemDetails`) and the update its typed `422` (`DiskSpaceProblem`:
  `requiredBytes`, `freeBytes`, `disk`); the web tier reads the typed error.
- **L4 — one source's error never stops the check of the next.** Any exception from a source's check except the job's own cancellation
  (and a lost lease) stores `check_failed` for that source, logs the exception in the worker's log (never in the job log) and moves on.
- **Smaller points.** Rule `source-release-v2`: an installed release whose name cannot be dated is `unknown`, not `not_installed` (which
  offered a first install of something that is there). The maintenance duration adds up over attempts in every stored result. The
  migration's `Down` takes back only its own column-level grant: the worker keeps the table-level `INSERT` on `ops.job` from `InitialOps`.

### Known limitations

- A failed rebuild is caught as `PostgresException`; a rebuild cut off by cancellation or a lost connection leaves its copy to the next
  attempt's leftovers step.
- The estimate is a statistical approximation; an index on expressions or with unusual column types can be over- or under-estimated.
  An index that never gets statistics is never rebuilt by this rule.
- Sizes of the Wikimedia fetch are a fixed 1 GiB estimate (`DiskCheck.WikimediaSnapshotEstimate`), not measured.
- The check's error codes are the downloader's (plus `check_failed`); the card shows the code, not a sentence per code.

## Slice 4.2: first-run setup (Claude's choices, 2026-12-07, to review at the gate)

Requirements: D-49 (a setup screen before the app: download and import with visible progress, keys explained and skippable, the first
administrator), D-51 (the worker creates the first administrator in Keycloak, only during setup; the API keeps no Keycloak rights), D-52
(setup is served to a loopback client only; the user chose localhost-only over a one-time setup code). Every choice names the alternative
that was not taken. **One choice refines a user decision (D-51) and needs the user's confirmation at the gate; it is marked.**

### Installation state and adoption (rule `installation-v2`)

- `ops.installation` gets `adopted`. An installation that is `not_started` but holds a completed MusicBrainz import is marked
  `completed, adopted` by `ops.adopt_existing_installation()`, called by the migration, by `Ingest migrate` and at worker start. The
  forward-only trigger also keeps `adopted` once completed. *Not taken:* asking an existing installation to walk through setup (it would
  offer to create a second "first" administrator on a system that has accounts), or deciding adoption in the API at request time (two
  processes racing on a state the database can decide alone).
- The API role may set `phase`, `completed_at`, `updated_at` (column grant); the trigger keeps it forward only for every role.
- Migration `SetupKindsAndAdoption` sits on top of the ops lane's `UpdatesAndMaintenance` (re-created at the merge; one linear snapshot).

### Two worker lanes (rule `job-lane-v1`)

- Kinds `probe` and `first-admin` form a **control lane**; `download`, `import`, `maintenance` and `update-check` the **data lane**. The
  worker runs one loop per lane; "one chain at a time" (4.1) now counts data-lane kinds only; a control kind is refused while another job
  of the same kind is queued or running. The schedule (disk probe, daily check) and housekeeping run in the data loop only.
  *Not taken:* one loop — the administrator step would wait hours behind the MusicBrainz download, although the screen invites the user
  to go on meanwhile; or creating the administrator in the API — forbidden by D-42/D-51.
- The control loop polls every second (the screen waits on it), the data loop every 5 s as before.

### The estimate (rules `setup-disk-estimate-v1`, probe job)

- A `probe` job reads the newest releases' sizes (HEAD on the published files) and the free space of the worker's data and database
  disks; the screen shows per source what is needed (download + extraction for MusicBrainz + database growth) and whether the selection
  fits. A probe is reused for 30 s (`ProbeFreshFor`); *Measure again* forces a new one. *Not taken:* fixed numbers in the UI (wrong within
  months), or measuring in the API (it does not see the worker's volumes — the 4.1 review's M3).

### Setup API (`/api/v1/setup/*`)

- `status` (anonymous, the phase and nothing else), `probe`, `start`, `progress`, `wikimedia-contact`, `keys/anthropic`, `admin`,
  `finish`. Everything but `status` answers **404** when the installation is completed or the caller is not local — the same answer as an
  unknown path, so nothing is learned from it. Rules: `wikimedia-contact-v1` (an e-mail address or an https URL), `first-admin-v1`
  (e-mail, 12–128 characters, confirmation equal), `setup-finish-v1` (MusicBrainz imported **and** the administrator created).
- The key step offers the Anthropic key only (the default provider, D-09); the OpenAI-compatible provider needs a base URL and an
  allow-list and stays on the admin screen. *Not taken:* every credential kind in setup (a second copy of the admin form).
- The first administrator's password travels as an **encrypted job payload** (Data Protection, purpose of its own, the 4.1 payload
  column), is read once by the runner and deleted with the job's success; it is never logged, never in `progress`, never in the audit.
  Both services therefore run on the protected key ring (certificate) — the 4.1 review's L9 condition.

### Who may use setup (rules `setup-access-v2`, `setup-host-v1`, `setup-origin-v1`)

- **Measured:** behind Docker's port mapping the web container sees every browser — the host's own and any other computer's when the port
  is published on `0.0.0.0` — as the network gateway (`::ffff:172.31.250.1` on the test stack). A check on "the peer is the gateway" alone
  therefore proves nothing once the port is exposed (security review, finding A).
- `setup-access-v2`: the client must be loopback, **or** the gateway while `SONSTELLATION_BIND_ADDRESS` is a loopback address **and**
  `SONSTELLATION_TRUSTED_PROXY_HOPS` is 0. With any other bind address setup answers nobody (web: the page *Setup opens only on this
  computer*; API: 404); with a proxy declared, only a vouched client address that is itself loopback passes. One `.env` value drives both
  the published port and the rule, so they cannot drift. Malformed values stop the API at start. *Not taken:* **a one-time setup token
  printed in the worker log** — the stronger design, recommended by Claude in the D-52 round and declined by the user (localhost only), so
  not added here; trusting the port binding alone (the original D-52 wording says "not only the port binding"); or trusting
  `X-Forwarded-For` without a declared hop count.
- The web tier learns its TCP peer from a small wrapper around the standalone server (`scripts/peer-server.cjs`) that stamps a header
  with a per-process random token and strips any incoming copy. *Not taken:* a custom Next.js server (loses the standalone output and
  its image size), or reading `X-Forwarded-For` with zero hops (forgeable).
- The web check **fails closed**: no stamp, an unparsable address or an unknown network is "not local". The API trusts forwarded headers
  from the web container's address only (`KnownNetworks` /32) and is **not published** on the host any more.
- `setup-host-v1`: the `Host` must be a loopback name or the configured public host; `setup-origin-v1`: state-changing calls need a
  same-origin `Origin` / `Sec-Fetch-Site`. They close DNS rebinding and cross-site posts from a page open in the local browser (review
  finding, coordinator 1). Whole-API `AllowedHosts` is **not** set — it would need the deployment's host names and is a hosting-time
  setting (BACKLOG).
- Documented consequence: finish setup before changing the bind address or adding a proxy (`docs/install.md`, help `#setup`).

### The first administrator — **refines D-51, to confirm** (rule `first-admin-v1`)

- D-51 says: the bootstrap Keycloak admin from `.env`, only during setup. The security review (finding B) objected to a standing
  master-realm administrator password inside the worker container. **Now:** the realm import carries a confidential client
  `sonstellation-setup` (service account only, `fullScopeAllowed: false`, secret generated by `new-env` into `.env`, substituted by
  Keycloak from the environment at import). The worker uses client credentials for it; `KEYCLOAK_ADMIN*` are no longer passed to the
  worker (Keycloak itself keeps them). After the account exists the worker **revokes its own access** and proves it.
- **Measured minimum on Keycloak 26.8.2** (isolated stack): realm-management **`manage-users` only**, plus the built-in client scope
  `kc-admin-api` (without it the admin API answers 401 "Expected audience not available"). With that the client can find a user by name,
  create it, set the password, and map a realm role — reading the role through the user's *available* realm role mappings, because
  `GET roles/{name}` is 403 without `view-realm`. It can delete its own realm-management role mapping (204); afterwards old and new
  tokens are refused at once (403). No role was widened to make this work.
- Order in the job: find or create the user (marked with an attribute; an existing unmarked account with that name is **refused**,
  `user_exists`, never taken over) → password → role → step `account` recorded → step `revoke-access` → probe (a user listing must
  answer 403, else the job fails with `setup_access_not_revoked` and finish stays closed). A resumed job that already recorded `account`
  only revokes. The runner refuses with `setup_closed` once the installation is completed.
- *Not taken:* keeping the master admin (D-51 as written; simpler, but a container compromise then owns every realm, for ever);
  revoking at **finish** instead of at the job's success (leaves the right alive while the user reads the last screen — the job is the
  last thing that needs it, and a second administrator is refused by the service anyway); deleting the client (needs `manage-clients`,
  a wider right than the one being given up); `view-realm` for a direct role lookup (wider than needed).
- **Adopted installations** have no such client (their realm is not re-imported) and never see setup; the runner would fail with
  `configuration_missing` / `identity_refused`, and setup is 404 there anyway.
- Break-glass (D-51 keeps `e2e-admin`): **not created by default** on a new installation — a known account name with a password in
  `.env` is a standing door. `infra/setup/break-glass.ps1|.sh` creates or resets it on demand through Keycloak's own administrator inside
  the Keycloak container; the new password goes over stdin, nothing on a command line. *Not taken:* creating it at install as in
  development (`provision-dev-users.sh` still does that for developers).

### Compose for a real install

- `SONSTELLATION_ENVIRONMENT` defaults to **Production**; API and worker refuse to start without the key-ring certificate, which
  `new-env` writes to `infra/secrets/` (git-ignored, mounted read-only). Keycloak runs `start` (not `start-dev`) with `KC_CACHE: local`
  (measured: the default clustered cache made the health endpoint flap on a single node), plain http for localhost use, a health check
  on the management port through bash `/dev/tcp` (the image has no curl), and the realm file's URLs from the environment. The web tier
  reaches the issuer on its internal address (`customFetch`) while tokens carry the public issuer.
- Profiles `app` and `worker` stay, and `new-env` writes `COMPOSE_PROFILES=app,worker`, so the documented `docker compose up` starts the
  worker (needed for the daily update check) while a developer's `.env` without that line still starts only the infrastructure.
  *Not taken:* removing the profiles — every developer's `up` would start three more containers against the host-run API's database.
- A fixture origin for the sources (`Worker__FixtureOrigin`) is accepted only with `SONSTELLATION_ENVIRONMENT=Testing`; the e2e stack
  (`frontend/e2e/setup-stack/`, compose project `sonst-setup-e2e`, own ports, subnet and volumes) uses it.

### The setup screen (design is Claude's, no design screen existed)

- `/[locale]/setup`, seven steps (welcome, disk, sources, import, keys, administrator, finish) over the landing sky without names; the
  step is derived from the server's state on every load, so a reload or a second tab lands where the installation is. Native controls,
  a `<progress>` per job, a polite live region for job changes, focus to the step title on every step, errors tied to their inputs;
  axe clean at every step, no sideways scroll at 390 px. Until completed the proxy sends every page there except `/help`, health and
  the setup calls. *Not taken:* a design round on the Superdesign canvas first (the user was away; the screen reuses the existing tokens
  and components — to check at the gate against D-47).

### Fixes to 4.1 found here

- The import runner's progress poll read the stage with a query that could miss the running stage; it now uses one `StageQuery`.
- Npgsql's command logging is kept at Warning in the worker so parameters (the encrypted payload among them) never reach the log.

### Known limitations

- Setup on the **full** data was not run end to end in this slice (lane isolation: fixtures only); the extraction time of the full
  MusicBrainz archives is unmeasured. Slice 4.6 is that run.
- `setup-access-v2` cannot tell two users of the same computer apart; D-52 accepts that.
- Wikimedia is not part of the fixture journey (no fixture for the live APIs); its contact rule and job chain are covered by unit and
  integration tests.
- The setup client stays in the realm, without rights, after setup; removing it is a manual Keycloak action.
- With `SONSTELLATION_TRUSTED_PROXY_HOPS` > 0 the web tier believes the forwarded chain, as everywhere else (NFR-05). Declaring a hop
  without a proxy that really appends the client address lets a caller name itself `127.0.0.1` — measured on the test stack. Such a
  caller must already reach the loopback-bound port, so it is on this computer; with any other bind address setup is closed regardless.
- Verified on the isolated stack (2026-12-07): the journey creates the administrator through `sonstellation-setup`; afterwards a fresh
  token of that client gets 403 on listing and creating users; the worker container has no `KEYCLOAK_ADMIN*`. With the rule's bind
  address `0.0.0.0` the page is *Setup opens only on this computer* and every setup call 404; with one hop declared the page is *Setup is
  in progress* and the calls 404; no job was created in either case.
