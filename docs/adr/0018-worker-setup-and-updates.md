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

### Who may use setup (rules `setup-access-v2`, `setup-host-v1`, `setup-origin-v1` — now v3 / v2 / v2, see "Review of 4.2")

> The review below tightened this section: the public host is no longer accepted, a declared proxy closes setup entirely, forwarded
> requests are refused, and the origin rule compares the port. Where this section and "Review of 4.2" differ, the review wins.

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

### Review of 4.2 (two independent reviews of `f1f72d7..5e8d2cd`, code and security; fixed 2026-12-07)

Every finding was fixed test-first. Each item names what was chosen and what was not. Three items deviate from the wording of the
review's proposed fix; they are marked **Deviation** and explained.

**H1 — `new-env` turned a developer's `.env` into a self-hosted one.** Run on an existing `.env` it filled
`SONSTELLATION_ENVIRONMENT=Production` and `COMPOSE_PROFILES=app,worker`; the next `up -d` would have started API, web tier and worker
containers on the developer's ports against the full-dump database.

- A `.env` that exists is never rewritten: a timestamped copy first (`.env.backup-YYYYMMDD-HHMMSS`, only when something will change),
  every line kept byte for byte (comments, unknown keys, the file's own line endings), a key with an empty value filled in place, missing
  keys appended under a dated comment. The two self-hosted keys are **never** set there; the script says so. Only a fresh `.env` gets
  them. A second run changes nothing and makes no copy.
- `-Developer` / `--dev` adds `SONSTELLATION_SETUP_CLIENT_SECRET` and nothing else (no other key, no certificate). Compose's `:?`
  message and `docs/install.md` point at it.
- Tests run both scripts on temporary trees (`frontend/test/new-env.test.ts`): existing developer `.env` stays without the two keys,
  comments kept, copy made, second run idempotent, the two scripts agree.
- *Not taken:* refusing to run on an existing `.env` (a newer version could then never add a key it needs); appending a duplicate
  `KEY=value` under an empty `KEY=` (two definitions of one key, and which wins differs between Compose and a shell loader); for the
  developer switch without any `.env`, refusing — it writes a copy of `.env.example` with that one secret instead, because Compose needs
  the file and the developer fills the rest.

**S-M1 — a proxy or tunnel on the same computer made remote visitors "local"** (rules `setup-access-v3`, `setup-host-v2`).

- While setup is open only loopback `Host` names are accepted; the public host (`Site__PublicUrl`) is gone from the rule. The API keeps
  its Compose service name (`api`) for the web tier's own hop only.
- With zero declared hops a request that carries `X-Forwarded-For`, `Forwarded`, `X-Forwarded-Host`, `X-Forwarded-Proto`, `X-Real-IP`,
  `Via`, `CF-Connecting-IP` or `True-Client-IP` is not local. With hops above zero setup answers nobody — this closes the forged
  `X-Forwarded-For` residual measured in the slice.
- Where the check sits: Next.js adds `x-forwarded-*` headers of its own before a route handler runs, so the web tier cannot look at the
  request it is handed. The peer stamp (`scripts/peer-server.cjs`), which sees the raw request, marks a forwarded one with
  `x-sonstellation-forwarded: <process token>` and strips any incoming copy. The API looks at the headers after its own
  forwarded-headers middleware consumed what the web container stamped; a consumed `X-Forwarded-Proto` leaves `X-Original-Proto`,
  which counts as forwarded too.
- **Residual, stated in `docs/install.md` and help `#setup`:** a proxy or tunnel on the same computer that adds none of those headers
  and rewrites `Host` to a loopback name, and any local process or account, are indistinguishable from the browser. D-52 (localhost
  only, no setup code) accepts the second; the first is its consequence. A one-time setup code would close both (BACKLOG).
- *Not taken:* keeping the public host for convenience (it is exactly the name a tunnel presents); a deny-list in the API alone (the
  web tier renders the wizard and must refuse too); trusting a declared hop count during setup (nothing proves a proxy really appends).

**S-M2 / C-L9 — the setup client kept `manage-users` when the first-administrator job never ran** (adopted installations, or a chain
that never reaches it). The worker's control lane runs `SetupAccessRevoker` as soon as the phase is `completed` (at start, or within
seconds of finish): with a fresh token it asks Keycloak; 403 is success (the rights are gone already); otherwise it removes the
client's own realm-management roles and proves it with a second probe that must answer 403. Idempotent; a failure is a warning in the
worker log, logged once per kind of failure, and is retried every five minutes and at every later start; once settled it is not asked
again in that process. No secret configured = nothing to revoke. An adopted realm that has no such client refuses the token
(`identity_refused`), which Keycloak does not distinguish from a wrong secret — so that case is a warning too, and the warning says
that such a realm has nothing to revoke; treating a refused token as success would hide a wrong secret on a client that still holds
the right. Setup cannot finish without the administrator
(`setup-finish-v1`), so no second revocation at finish is needed — the job revokes, and the worker re-checks after completion.
*Not taken:* revoking from the API at finish (the API holds no Keycloak rights, D-42); revoking only inside the job (the finding).

**C-M1 — permanent lock when the revocation succeeded and the job then failed.** A retry got 403 for ever and finish stayed 409.

- The account is now recorded durably **before** the revocation: `ops.installation.admin_created_at`, written by the runner right after
  the role is mapped. Rule `first-admin-run-v1` (Domain, Critical): `Decide(setupCompleted, accountRecorded)` → refuse / create /
  revoke-only. A job that finds the record never touches Keycloak's users: it only revokes (403 on a fresh token = already revoked =
  success) and completes; `setup-finish-v1` and the wizard read the same record (`adminCreated` in the progress contract), not the
  state of a job.
- Tests cover every interruption point: after create, after the role, after the record, after the revocation, before the job reports.
  Between "user created" and "recorded" a retry finds the user by its setup marker attribute and continues (as before).
- *Not taken:* inferring success from "403 with a valid token and an earlier job in state X" (a heuristic over job history that
  housekeeping deletes); keeping the right until finish (longer-lived privilege, see the slice's own reasoning).

**C-M2 — setup unusable under `next dev` / `next start`** (no peer stamp → no client address → never local). **Deviation.** The review
proposed letting the API decide locality in direct binding. That is not safe: `next dev` listens on every interface by default, the
API would then see the web tier's loopback address for every visitor, and a `Host` header is forgeable — the same hole the peer stamp
exists to close. Instead `npm run dev`, `npm start` and Playwright's web server start Next.js through
`scripts/next-with-peer.cjs`, which preloads the same stamp (`peer-preload.cjs`, idempotent) into the Next.js process. A bare
`next dev` gets a page of its own (*Setup cannot tell who is asking*, with the command to use). The misleading comment in
`client-ip.ts` is corrected. *Not taken:* the API-decides shortcut; a custom Next.js server for development.

**C-M3 / S-L5 — any 404 on the status was cached as "completed" for ever.**

- `GET /setup/status` now always answers 200 with the phase, exempt from the locality, host and origin rules (it says nothing but the
  phase), with `Cache-Control: private, max-age=5`. The other setup endpoints answer a host refusal as a 404 problem with
  `code: "setup_host"`.
- The web tier caches `completed` only on that explicit answer. Anything else — unreachable, 5xx, an unexpected body — is
  `unavailable`: every page is a 503 *Sonstellation is starting* page that retries, never the ungated app.
- A host refusal is logged once per host in both tiers (API: at most 16 distinct hosts) and shown as a configuration page (*The web
  tier reaches the API under a name setup does not accept* / *Open setup at localhost*), not a silent bypass.
- *Not taken:* a typed marker on a still-refusable status (two ways to be wrong instead of one); failing open while the API is down.

**Lows.**

- **S-L1** `setup-origin-v2`: the `Origin` must equal the request's own scheme-less origin including the port — the loopback web origin
  actually served — not merely be a loopback name. *Not taken:* a configured list of origins (drifts from `WEB_PORT`).
- **S-L2** `.env`, its copies and (on Windows) the PFX are owner-only: `chmod 600`, and `icacls` with inheritance removed. **Deviation:**
  on Linux and macOS the PFX stays 644 and `infra/secrets` 755 — the API and worker containers run as another uid and must read the
  bind-mounted file; 600 would stop them from starting. It is encrypted with the password from `.env`. Owner-only on Windows was
  verified readable through Docker Desktop's bind mount. *Not taken:* `chown` to the image's uid (needs root); a Compose secret (BACKLOG).
- **S-L3 / C-L5** every setup write (key, contact, enqueue, finish, the administrator request) takes one transaction-level advisory
  lock — shared for the writes, exclusive for `CompleteAsync` — and re-reads the phase under it, so nothing is written after
  completion and finish cannot race an enqueue. *Not taken:* a `WHERE phase <> 'completed'` per statement (does not cover the job
  queue's insert or two-statement writes).
- **S-L4** durable audit rows as actor `setup`: `first_admin_requested` (no e-mail address, no value), `setup_finished`,
  `installation_adopted` (written inside `ops.adopt_existing_installation()`, so the migration, `Ingest migrate` and the worker all
  leave it, once). The admin screen labels them (three additive keys in the admin `actions` messages).
- **S-L6** a queued first-administrator payload expires after one hour (`first-admin-run-v1`, `PayloadLifetime`): the runner refuses
  it and the progress read wipes it, the job fails with `payload_expired`. Residual: with the worker stopped **and** the wizard closed
  the encrypted payload stays until either returns (BACKLOG). *Not taken:* a shorter life (a first start can sit behind image pulls).
- **S-L7** plain http to Keycloak inside the Compose network is documented (`docs/install.md`, "Opening it to your network"): a
  private bridge on one host; do not stretch it over machines without TLS between the services.
- **C-L1** the clean-up and "running" reads select by lane and kind in SQL; no `ListRecentAsync(20)` window (25 probes no longer hide
  an orphaned import).
- **C-L2** script parity: lines without `=` skipped by both, CRLF files handled and kept, `openssl` errors shown (never a secret), a
  clear refusal when `infra/secrets` is not writable, and — `.env` lost but the PFX kept — a refusal with instructions instead of a new
  password that cannot open the old certificate.
- **C-L3** the API has a `startup` health check (`installation`: the phase can be read, so `ops` is migrated) on `/health/startup`; the
  container's health check is the API asking itself (`dotnet Sonstellation.Api.dll healthcheck` — the chiseled image has no shell or
  curl); the web container waits for `service_healthy`. A status error during boot is the *starting* page. **Deviation:** not
  `/health/ready` — readiness already requires an imported catalogue, which is what setup is there to produce; the web tier would never
  start on a new installation.
- **C-L4** the migration's `Down` removes probe and first-admin rows before narrowing the kind check; functions are
  `CREATE OR REPLACE`.
- **C-L6** the wizard polls through the ops lane's `refreshWhileVisible`: no overlapping requests, aborted on unmount, paused while the
  tab is hidden.
- **C-L7** every variable `docs/install.md` or the Compose file names is in `.env.example` with a comment; the steps to change
  Keycloak's redirect addresses after `WEB_PORT` / `Site__PublicUrl` change are in `docs/install.md`; the README's local start is
  corrected (SDK and Node versions, the developer switch, the launcher).
- **C-L8** a Keycloak timeout is `identity_unavailable` (retry offered), not `unexpected`.

**Journey additions** (`frontend/e2e/setup.spec.ts`, isolated stack): another container on the network sees *Setup is in progress*,
404 on the calls and a redirect that stays on its own host; a `Via` header gives *Setup does not open through a proxy or tunnel*; each
forwarding header gives 404; the same web image with bind address `0.0.0.0` (`web-exposed`) and with one declared hop (`web-proxied`)
shows its page and 404s; an `Origin` on another loopback port is refused; after the administrator exists a fresh token of
`sonstellation-setup` gets **403** on listing users; the change log shows the setup rows.

**Known limitations after the review:** the two residuals of S-M1; the payload residual of S-L6; the PFX mode on Linux and macOS;
`setup-access-v3` measured on Docker Desktop for Windows only (another runtime's gateway address fails closed).

## Slice 4.6 follow-up: progress in words, one size unit (Claude's choices, 2026-12-07)

Found by the clean-install rehearsal: the Discogs import read its dump for nine minutes under the step `import:stage` without a
percentage, the download job's bar started again for the extraction under "Download MusicBrainz", and sizes read "8.3 GB" on the setup
screen, "7.3 GiB" in the log and binary values labelled GB on the admin cards.

- **Import progress.** A pipeline counts the bytes it reads from its source files on an `ImportMeter` (`ImportOptions.Meter`): the
  Discogs pipeline the compressed bytes of the releases dump of the file's length, the MusicBrainz pipeline the bytes of all table files it
  copies. The import job is the one reporter (every 2 s, on its own clock): it reads the pipeline's stage from `ingest.import_run` and the
  meter, and writes `import:<stage>` with bytes done and total. The set-based stages (prepare, project, derive, apply, finalise) have no
  total. Alternative not taken: a timer inside each pipeline that calls the job (as the archive extraction does) — two reporters for one
  job row, and the pipelines would know about jobs.
- **Steps in words.** The web tier maps the step ids of download, import, maintenance and update-check jobs to messages (`lib/job-steps`,
  namespace `jobs` in the catalogues, en/nl); an id it does not know shows as it came. A step without a total shows a moving band and
  "no percentage for this step" (a still, striped bar with reduced motion), never a bar frozen at a value. The step ids, job kinds and
  the contract did not change.
- **Phase of a download job.** One job downloads, checks and — MusicBrainz — unpacks. The row shows the phase from the step id
  (*Downloading*, *Checking*, *Unpacking*), and the MusicBrainz job is named "Download and unpack". Alternative not taken: a separate
  job kind `extract` — it would change `job-chain-v1`, the resume steps and the contract for a wording problem.
- **One size unit: decimal** (1 GB = 10^9 bytes; given with the follow-up task, not Claude's choice). `formatBytes` in `lib/format` for every screen and `ByteSize.Format`
  (Application) for the worker's log and error lines, the same rounding in both (one decimal from MB up; the rounded value chooses the
  unit). Limits that rules define in binary keep their values and read as what they are: the 64 MiB reindex threshold shows as 67.1 MB,
  the 2 GiB reserve as 2.1 GB. Progress borrows the unit of the total ("0.0 GB of 8.3 GB"). Maintenance counts tables and indexes in the
  job's two progress numbers; the screens show those as counts, never as bytes.

## Finishing setup while Discogs and Wikimedia are still importing (D-56)

Owner decision D-56 (2026-12-08), after the owner's own installation: *"Wikimedia and Discogs can be imported while setup is finished,
so the user can already use the solution, but they must be aware that some information is still being downloaded and added"* and *"on
the Finish screen I must also have a visual progress; now there is only a text with what still runs in the background."* Found in the
same installation: the Wikimedia download sat 32 minutes on one step with nothing moving.

### Requirements

- Finish is allowed once the MusicBrainz catalogue is imported **and usable** and the first administrator exists. Wikimedia, Discogs
  and the closing maintenance may still wait or run, and go on after Finish.
- Every visitor is told, in words, that data is still being added; no visitor sees progress, job names, log lines or errors.
- The Finish step shows the import visually, and tells what has to be done first from what goes on in the background.
- The Wikimedia download shows where it is.

### Decisions

1. **Rule `setup-finish-v2`** (replaces v1; Domain, Critical tier). `Missing(catalogueImported, catalogueJobsActive, adminCreated)`
   answers `catalogue` and/or `admin`; the code `data_jobs_running` is gone. `Holds(kind, source, state)` says which job holds the
   finish: a **download or import of MusicBrainz that waits or runs**. So a MusicBrainz job in the queue always blocks (also the re-import
   of a catalogue that was imported before: it is being rewritten), and a chain that failed before the catalogue exists blocks through
   `catalogueImported = false`. A Wikimedia or Discogs job that failed blocks nothing. *Alternative not taken:* let the operator finish
   with any chain state and no catalogue — the app would open on an empty database.
2. **"Usable" = the import itself leaves planner statistics.** Until now only the maintenance job at the end of the chain ran
   `VACUUM (ANALYZE)`; with v2 the app would open on three million artists the planner knows nothing about, for as long as Wikimedia and
   Discogs take. Every pipeline (MusicBrainz, Wikimedia, Discogs) now ends with a stage **`analyse`**: `VACUUM (ANALYZE)` of the
   catalogue tables it wrote, after the apply transaction and before `finalise`, so "MusicBrainz import succeeded" means "usable". The
   closing maintenance stays: it repeats this cheaply, and it alone rebuilds bloated indexes. The stage has no total (moving band,
   *Updating the database statistics*). *Alternatives not taken:* (a) `setup-finish-v2` waits for the maintenance job — that is v1 again
   for a chain with Discogs; (b) plain `ANALYZE` only — the first visitors would pay for the hint bits and the visibility map of every
   page; (c) only in the MusicBrainz pipeline — the same gap opens after each later import, minutes before the maintenance.
3. **Finish cancels nothing and reorders nothing.** `FinishAsync` only reads the queue. The chain keeps `job-chain-v2`'s order, the data
   lane stays one chain at a time, so **Update now** still answers 409 while the setup chain runs, and the admin "Source data" card
   shows that chain like any other (it reads the newest data-lane chain, whoever started it).
4. **The daily update check waits.** `EnqueueIfDueAsync` already answers `Busy` and moves the schedule by its retry interval (15 min)
   while another chain is unfinished; the first check therefore runs within 15 minutes after the setup chain ends. Nothing new was
   needed; an integration test pins it for a setup that was finished early.
5. **Keycloak.** Only `FirstAdminJobRunner` and `SetupAccessRevoker` talk to Keycloak; no download, import or maintenance job does. The
   setup client is revoked by the first-admin job and re-checked by the worker at every start once the phase is `completed`, exactly
   as before; finishing earlier only moves that moment forward. The setup endpoints answer 404 from Finish on, as before.
6. **Rule `data-additions-v1` and `GET /api/v1/catalog/additions`** (anonymous, additive contract). The answer is
   `{ "sources": [...] }`: the sources that have a download or import job waiting or running **and were never imported**, in chain
   order; empty before setup is completed. Names only — no job id, step, bytes, log line or error. So the notice belongs to a first
   import: a later **Update now** of an installed source shows nothing (the old data is there and complete), while a source added for
   the first time later through **Update now** does show it — the same situation for a visitor. A source whose job failed is not
   pending: the notice goes away, and the administrator sees the failure on the card. `Cache-Control: public, max-age=15`; the reader
   keeps one answer for 5 s (single flight) and is **not** in the version-keyed `ResultCache`: the answer changes without the data
   version changing. *Alternative not taken:* a field on the setup status or on every catalogue response — the first is closed after
   Finish for a reason, the second would put a changing fact into cached, ETagged bodies.
7. **The notice.** A client component in the locale layout asks through the BFF route `/api/additions` (the API's answer is shared by
   all visitors for 10 s in the web tier; nothing is asked or kept before setup is completed, and a successful Finish clears what the
   web tier kept, so the first page after Finish is told). Static pages stay static. It is a `role="status"` region that is always in
   the page and fixed over it (phones: under the header; from `md`: bottom left), so its appearing moves nothing; it can be closed
   for the browser session (`sessionStorage`), asks again every minute while something is pending and a tab is visible, and goes away
   by itself. A failed first read shows nothing; a failed later read keeps what was known. A signed-in administrator also gets a link
   to the card. *Alternative not taken:* a bar in the page flow above the header — it would shift every full-height sky page when it
   appears and again when it goes.
8. **Where data is visibly missing.** The About tab of an artist without a text says *the texts from Wikimedia are still being added*
   while Wikimedia is pending, instead of *no biography is available*.
9. **Finish step and finished screen.** The Finish step renders the Import step's own `JobRow` in two groups: *Needed before you can
   finish* (the MusicBrainz jobs and a row for the administrator) and *Continues in the background* (everything after), with one
   sentence that the app can be used meanwhile and where the progress is afterwards. The finished screen says once what is still being
   added (read from the last progress before the endpoints closed) with the links to the app and to the admin sign-in.
10. **Wikimedia fetch progress.** `WikimediaFetcher.FetchAsync` takes an optional report callback and tells it each phase: the one
    influence query (no total), the site links (artists asked, per batch of 50) and the texts (pages asked). `WikimediaJobProgress`
    writes them to the download job as steps `wikimedia:influences | wikimedia:sitelinks | wikimedia:texts` with the counter in the
    job's existing done/total pair (as maintenance does with tables) and the number of artists in `rows` — no contract change, no
    migration — at most once per 2 s, first and last position always; when a phase ends its count goes to the job log. The web tier
    knows these steps count things and names them (*7,508 of 15,016 pages*). The requests, their order, the pauses, the retry rules and
    the User-Agent are untouched: reporting asks Wikimedia nothing. *Alternative not taken:* new columns `items_done` / `items_total` —
    a migration and a contract change for something the existing pair already carries.

### Verified

Domain: MC/DC-style tests of `Missing`, `Holds` and `DataAdditions.Pending`. Application: `SetupService` finishes with a Wikimedia
download running and leaves every job as it was; `DataAdditionsReader`. Integration (Testcontainers): Finish over the API with a
Wikimedia job running, the chain unchanged, `/catalog/additions` before and after, the update check `Busy`; each pipeline leaves
vacuumed and analysed tables; the fetcher's reports against the HTTP stubs with the request count unchanged. Journey
(`frontend/e2e/setup.spec.ts`, fixture stack): the fixture server holds the Discogs download back, setup is finished, the app opens,
the notice shows in en and nl (axe clean), the admin card shows the running job, and after the release the notice goes on the open page.

### Known limitations

- How long the `analyse` stage takes on the full MusicBrainz dump is **not measured** (fixtures only); it scans the tables once, so
  expect minutes, and the closing maintenance is correspondingly shorter.
- While Discogs is pending, routes are computed without credits and are cached under the current data version; they change when the
  import ends (new data version). Nothing tells a visitor on a route page that a shorter route may come, beyond the notice.
- Other empty states do not mention the pending import: the Credits and Sound lenses ("No connections are known for this lens yet"),
  the Facts tab, a route that does not connect, and *Surprise me* from an artist without connections.
- The notice overlays the page: on a phone it lies over the top of the sky (the breadcrumbs), on a desktop over the bottom-left corner
  (the time panel's left edge on an artist page) until it is closed.
- An open page follows the import with a delay of up to about 75 seconds (page poll 60 s, web tier 10 s, API 5 s).
- The web tier's shared answer and its "completed" memory are per process: with more than one web container, the first page after
  Finish served by another container can miss the notice until its next load.
- The journey cannot run Wikimedia (the fixture stack has no Wikimedia stand-in), so the notice with both sources and the About text
  are covered by unit tests only.
