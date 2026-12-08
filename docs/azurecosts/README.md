# Sonstellation – monthly Azure hosting cost estimate

Status: **estimate for the hosting decision (D-20, D-59, open topic 3)**. Nothing has been deployed. Two layers:

- **[Budget (≤ €45), 2026-12-08](#budget--45-per-month-d-59-2026-12-08)** — the current answer to D-59, with today's prices and the product
  as it is now (database ≈ 20 GB, the worker as a long-running process, sign-in wall, no installation-paid AI).
- Scenarios A–C below it (sections 1–7) are the estimate of **2026-12-05** and are kept for the production sizes. Where they differ from
  the budget section, the budget section is right: the AI cost line is gone (D-57), the database is 20 GB, not 15, and the list of regions
  with a PostgreSQL 19 preview has changed.

Prices are in euro, pay-as-you-go list prices **excluding VAT**. Every unit price, with its API query and retrieval date, is in
[`unit-prices.md`](unit-prices.md). Every figure below is marked **retrieved** (price API or Learn, with date), **calculated** (the
arithmetic is shown) or **assumed**.

## Budget (≤ €45 per month, D-59), 2026-12-08

### Verdict

| | Monthly, excl. VAT | Incl. 21 % VAT | Under €45? |
|---|---|---|---|
| **Recommended: Container Apps at zero + PostgreSQL Burstable B2s** (60 awake hours a month) | **€41.88** | €50.68 | **Yes excl. VAT, margin €3.12. No incl. VAT** |
| Same with PostgreSQL **B1ms** (2 GiB; slower, unmeasured) | **€28.64** | €34.66 | Yes, margin €16.36 (incl. VAT €10.34) |
| One small VM, Compose as it is, 4 GiB (B2als v2), always on | €40.65 | €49.19 | Yes excl. VAT on paper — **4 GiB is assumed too little** for the stack as it is |
| One VM, 8 GiB (B2as v2), always on | €66.54 | €80.51 | No |
| One VM, 8 GiB, 1-year reservation | €45.30 | €54.82 | No (by €0.30), and a year's commitment |
| One VM, 8 GiB, running 12 hours a day | €40.65 | €49.19 | Yes excl. VAT, closed half the day |

All calculated; the inputs are in the tables below. **It fits, but narrowly, and only under three conditions:** the €45 is read excluding
VAT (a private subscription pays 21 % on top — assumed, not looked up; **the owner answered on 2026-12-08 that €45 includes VAT, so
only the B1ms row fits and that is the starting size**); the app is awake no more
than **78 hours a month** with B2s (155 with B1ms; calculated); and the product follow-ups in [ADR 0019](../adr/0019-azure-hosting-on-a-budget.md)
are built first — **the recommended option cannot be installed end to end with the product as it is today** (setup answers nobody behind
an ingress; the worker never exits; no images are published). The VM runs the product unchanged, today.

**What is given up:** the first visit after five idle minutes waits for a cold start (duration unmeasured; the front page allows three
minutes); no availability promise (Burstable database "not recommended for production", Static Web Apps Free has no SLA, one replica of
everything); the latency SLOs of D-21 on a 4 GiB (or 2 GiB) database server (unmeasured); PostgreSQL **18** instead of the 19 the product
runs and is tested on (D-24); a database reachable from inside Azure with a password instead of a private network.

**The three biggest risks to the number:**

1. **Awake hours.** Each hour all three apps are up costs €0.172 beyond the free grant (calculated). A browser tab left open on a page
   that polls keeps the stack awake (the admin screen's cards poll — `frontend/src/lib/admin-ops.ts`; a search found no other
   timer, which is not a full audit; crawlers and uptime monitors do the same): 730 hours is €122 for Container Apps alone. The budget alert warns; it stops nothing.
2. **VAT and the Burstable price.** B2s is 63 % of the bill. Sweden Central's Burstable price is half West Europe's (retrieved); if that
   regional price ends, the recommended option costs €68.
3. **Backup and disk during re-imports.** A full re-import rewrites 20 GB and its WAL; backup storage above 64 GiB costs €0.0939 per GB
   (retrieved) — 40 GB over for a month is €3.76 (calculated), more than the whole margin. A slow import also runs the worker job longer.

### Itemised: the recommended option (Sweden Central)

| Item | What it assumes | Unit price (retrieved 2026-12-08) | Monthly |
|---|---|---|---|
| PostgreSQL flexible server, Burstable **B2s** (2 vCore, 4 GiB), version 18, no HA | always on, 730 h | €0.036279 / h | €26.48 |
| PostgreSQL storage, Premium SSD **64 GiB** (P6) | 20 GB data + Keycloak + WAL and staging during an import; 32 GiB is too tight (assumed); cannot shrink | €0.124789 / GiB | €7.99 |
| PostgreSQL backup, 7 days | inside the free 64 GiB (100 % of provisioned storage is free — Learn) | €0.093888 / GB above | €0.00 |
| Container Apps: web 0.5 vCPU / 1 GiB, API 0.5 / 1, Keycloak 0.75 / 1.5, all **min 0** | **60 awake hours** for all three (2 h a day; **assumed**) = 378,000 vCPU-s, 756,000 GiB-s | €0.00002188 / vCPU-s, €0.000002735 / GiB-s (USD meter × 0.911535) | (below) |
| Container Apps: worker as jobs, 1 vCPU / 2 GiB | 30 daily runs ended by a 20-minute timeout + one 4-hour import (assumed) = 50,400 vCPU-s, 100,800 GiB-s | same (jobs always pay the active rate — Learn) | (below) |
| Container Apps free grant | 180,000 vCPU-s, 360,000 GiB-s, 2 M requests per subscription (Learn) | – | (below) |
| **Container Apps total** | (428,400 − 180,000) × 0.00002188 + (856,800 − 360,000) × 0.000002735 = 5.43 + 1.36 | | **€6.79** |
| Azure Files, pay-as-you-go Hot LRS | the worker keeps the newest archives: ≈ 20 GB (8.3 + 11.4 GB) + operations (€0.10 assumed) | €0.024703 / GB | €0.59 |
| Key Vault Standard | ≈ 10,000 operations | €0.027346 / 10,000 | €0.03 |
| Log Analytics | capped at 0.15 GB a day = 4.65 GB; the first 5 GB per billing account are free | €2.725491 / GB above | €0.00 |
| Static Web Apps **Free** (the front page) | 100 GB bandwidth, 2 custom domains, no SLA (Learn) | – | €0.00 |
| Container images | GitHub Container Registry, public packages (not re-checked) | – | €0.00 |
| Managed certificates, custom domains | free on Container Apps and Static Web Apps (Learn) | – | €0.00 |
| Egress | well under the free 100 GB | €0.079304 / GB above | €0.00 |
| Budget with alerts | free | – | €0.00 |
| **Total** | | | **€41.88** |

Calculated variants: 30 awake hours €36.72; 90 hours €47.05; 120 hours €52.22; always awake €157. With B1ms subtract €13.24.
Not in the total: a domain name (≈ €1–2 a month, assumed), an Azure DNS zone if the registrar's DNS is not used (€0.46, retrieved).

### What each choice rests on

**Container Apps, Consumption only, everything at minimum 0.**

- *Billing* (Learn, [billing](https://learn.microsoft.com/azure/container-apps/billing)): a revision at zero replicas costs nothing; idle
  rates exist only with a minimum above zero, so with min 0 every running second is at the active rate. Keeping all three at min 1 would
  cost €37.73 a month at idle rates alone (calculated) — that is why scale to zero is the only fit.
- *What wakes what.* A request to the web app's address starts a web replica (HTTP scaling). A cold web replica asks the API for the
  setup status and answers **503 "Sonstellation is starting"** until the API answers within 2 s (`frontend/src/lib/setup-server.ts`) — that
  call starts the API. Keycloak starts on the first request to it: the browser's redirect at sign-in. Nothing starts PostgreSQL: it is
  always on. An app goes back to zero 300 s after its last request (Learn, [scaling](https://learn.microsoft.com/azure/container-apps/scale-app)).
- *Cold start times:* **unmeasured.** Learn gives no figure for an app of this kind (its only number is "10 to 30 seconds" in an
  unrelated troubleshooting page). Keycloak is the slow one: a JVM started with `start` on 0.75 vCPU; the template gives it five minutes
  before the platform gives up, the front page waits three. Measure before relying on it.
- *Request limit:* the ingress ends a request after 240 s (Learn, [ingress](https://learn.microsoft.com/azure/container-apps/ingress-overview)).
  Whether a request to an app at zero is held until a replica is up was **not found on Learn** — the front page polls either way.
- *No virtual network.* A workload-profiles environment in your own network is billed a standard load balancer and two standard public
  addresses on top (Learn, [managed resources](https://learn.microsoft.com/azure/container-apps/custom-virtual-networks#managed-resources)):
  2 × €3.33 = €6.65 for the addresses (calculated) plus the load balancer (price not retrieved) — outside the budget. So the database
  uses public access with the "Azure services only" firewall rule, TLS and a Key Vault password.
- *Fees to avoid:* a Dedicated profile, private endpoints or a planned-maintenance window each start a management fee of €0.091154 an
  hour = €66.54 a month (retrieved). The price API lists a meter **"Environment Management Hour"** at the same price since 2026-11-01
  that Learn's billing page does not explain — **unverified** whether a Consumption-only environment can ever be charged it; check the
  first invoice lines.

**The worker as a job.** Read in the code (not changed):

| Finding | Where | Consequence for a job |
|---|---|---|
| `worker` never exits; no run-once or drain mode | `Sonstellation.Ingest/Program.cs`, `JobWorkerService.cs` | A scheduled job is ended by its replica timeout: 20 minutes paid for a check that takes seconds (30 × 1,200 s = 36,000 vCPU-s, a fifth of the free grant) |
| On SIGTERM a running job goes back to the queue and resumes at its last finished step | `JobProcessor.cs` | A timeout loses no work, only time |
| `update-check-schedule-v1`: due time in `ops.schedule`; a missed one runs once on the next start | `UpdateRules.cs`, `PostgresJobQueue.cs` | One start a day is enough |
| "Update now" on the admin screen only enqueues | `DataUpdateService.cs` | Nothing happens until someone starts the import job in Azure |
| "The worker has not reported" is `ops.disk_probe` older than 5 minutes; nothing is refused on it | `DataUpdateService.cs`, `DiskLine.tsx` | The admin cards show the warning nearly always; no free-disk check before a download |
| No database disk path on a managed server: no index rebuild (`database_disk_unknown`), VACUUM still runs | `PostgresDatabaseMaintenance.cs` | Index bloat is never repaired |
| The worker calls Keycloak at every start unless its Keycloak settings are absent | `SetupAccessRevoker.cs` | The template leaves them out, so the daily job does not wake Keycloak |
| Archives are kept after an import; resume needs the partial file | `DataFolderCleanup.cs`, `SourceDownloader.cs` | The data folder must outlive the job: an Azure Files share |
| `TrailRetentionWorker` (API): first run 1 minute after start, then daily; no stored last run | `TrailRetentionWorker.cs` | Runs on every cold start that lasts a minute — retention still happens, more often than needed |
| Setup answers nobody behind a proxy (D-52) | `SetupRules.cs`, `setup-server.ts` | The wizard cannot run in Azure; only "adoption" after a command-line import, without a first administrator |

**Import working disk.** A replica's own disk is at most 4 GiB at 1 vCPU and 8 GiB above (Learn,
[storage mounts](https://learn.microsoft.com/azure/container-apps/storage-mounts)); MusicBrainz alone is 8.3 GB compressed plus 5.7 GB
extracted. So: an Azure Files share (SMB, mounted with the account key; identity-based mounts are a preview). Extraction writes many
files over SMB — **speed unmeasured**.

**PostgreSQL.**

- *Version:* PostgreSQL 19 is a **preview, only in Canada Central, East Asia, East US, East US 2 and West Central US**; 18 is current
  (Learn, [supported versions](https://learn.microsoft.com/azure/postgresql/configure-maintain/concepts-supported-versions), retrieved
  2026-12-08). The code review found no PostgreSQL-19-only SQL, but nothing is tested on 18 (CI and local run 19).
- *Size:* B1ms has 2 GiB and 640 IOPS, B2s 4 GiB and 1,280 IOPS, B2ms 8 GiB (Learn,
  [compute](https://learn.microsoft.com/azure/postgresql/compute-storage/concepts-compute)); locally the database runs with 1 GB of
  shared buffers and a page cache many times larger. With 20 GB of data, 4 GiB keeps the hot indexes in memory at best (assumed);
  2 GiB will read from disk on most path searches. Burstable works on CPU credits: an import can exhaust them, after which the server
  "might become unreachable" until they rebuild (Learn). B2ms (€52.97) does not fit.
- *Storage:* 32 GiB minimum, grows but never shrinks; a 64 GiB Premium SSD is slow next to a laptop's disk — **import time unmeasured**
  (55 minutes locally for both sources).
- *Backup:* free up to 100 % of provisioned storage; heavy write activity adds WAL to it; deleting the server deletes its backups
  (Learn, [backup](https://learn.microsoft.com/azure/postgresql/backup-restore/concepts-backup-restore)).
- *Stop/start:* stopping ends compute billing at once, storage and backup are still paid, and the server **starts by itself after
  7 days** (Learn, [stop](https://learn.microsoft.com/azure/postgresql/configure-maintain/how-to-stop-server)). Nothing in the platform
  starts it on a request, so it cannot join scale to zero. As a lever: stopped 12 hours every night by a scheduled task saves €13.24
  (calculated) and closes the app at night.
- *Alternative, PostgreSQL 19 in a container on a VM:* that is the VM option below — the database cannot be split off more cheaply
  (a VM with 4 GiB costs as much as B2s and brings the patching).

**One small VM running the Compose variant as it is** (never priced before at this size).

| Item | Assumes | Unit price (retrieved 2026-12-08) | Monthly |
|---|---|---|---|
| VM B2als v2 (2 vCPU, 4 GiB) / B2as v2 (2 vCPU, 8 GiB), Linux | always on, 730 h | €0.035459 / €0.070917 per h | €25.89 / €51.77 |
| OS disk, Standard SSD E4 (32 GiB) | | €2.19 | €2.19 |
| Data disk, Standard SSD E10 (128 GiB) | Docker's disk peaked at 119 GB in the rehearsal install (note 57) | €8.75 | €8.75 |
| Public address, standard static | also paid while the VM is off | €0.004558 / h | €3.33 |
| Disk operations | assumed | €0.001823 / 10,000 | €0.50 |
| Backup | a weekly `pg_dump` of the personal, admin and Keycloak data to Blob (the catalogue is rebuilt from the dumps): cents. Azure Backup for a VM would be €9.12 per instance plus storage | | €0.00 |
| **Total, 4 GiB / 8 GiB** | 25.89 (51.77) + 2.19 + 8.75 + 3.33 + 0.50 | | **€40.65 / €66.54** |

- *Memory:* the stack as it is — PostgreSQL with 1 GB shared buffers and 1 GB maintenance memory, Keycloak, API, web, worker, Grafana
  LGTM and the collector — is **assumed** not to fit in 4 GiB (not measured: this work touched no running stack). It would need the
  telemetry stack left out and PostgreSQL tuned down, which is no longer "as it is". VM memory sizes are taken from the same size names in
  the PostgreSQL table on Learn, not looked up for VMs.
- *What it keeps:* PostgreSQL 19, the worker as it is, the setup wizard (through an SSH tunnel, so it stays "localhost only"), every
  admin card working. *What it costs:* patching the OS, Docker and five images yourself, a TLS proxy in front (not in Compose today),
  backups yourself, no scale to zero.
- *Auto-shutdown:* stopping (deallocating) a VM on a schedule is a built-in feature (not looked up on Learn); starting it again needs
  a scheduled task, and nothing starts it on a visit. 12 hours a day on the 8 GiB size: 365 h × €0.070917 + 14.77 = €40.65 (calculated).
- *Reservation:* one year for B2as v2 is €366.44 (retrieved) = €30.54 a month → €45.30 in total.

**The rest.**

- *Logging:* console logs of four containers, capped by the workspace's daily quota; the OpenTelemetry collector and Grafana are not
  deployed, so traces and metrics (NFR-04) are **not available** in this option.
- *Key Vault:* secrets are read when a replica starts; cents.
- *Registry:* the template takes image references; CI builds the three images but publishes none (follow-up). A private Azure
  Container Registry Basic would add €4.62 (retrieved).
- *Custom domain:* `app.<domain>` and `id.<domain>` on Container Apps with free managed certificates
  ([Learn](https://learn.microsoft.com/azure/container-apps/custom-domains-managed-certificates)), the bare domain or `www` on the
  front page.
- *Static Web Apps Free:* [plans](https://learn.microsoft.com/azure/static-web-apps/plans), [quotas](https://learn.microsoft.com/azure/static-web-apps/quotas):
  no charge, 100 GB a month, 250 MB per app, 2 custom domains, no SLA, overage "unavailable".

### Unverified (needs a subscription or a measurement)

Cold-start times of web, API and Keycloak; import duration on B2s with a 64 GiB disk and an SMB share; whether the migrations and
maintenance run on a managed server (the administrator is not a superuser: `CREATE ROLE`, `CREATE EXTENSION` from the allow-list,
`REINDEX CONCURRENTLY`); PostgreSQL 18; rate limits and the API's forwarded-address trust behind the environment's internal proxy;
whether the ingress's CORS headers are added to a 503; the "Environment Management Hour" meter; the Keycloak realm import through a
secret volume; any deployment at all — the templates are compiled and linted, never applied.

---

## Summary of the 2026-12-05 scenarios

| Scenario | What it is for | Sweden Central | West Europe |
|---|---|---|---|
| **A. Demo / low traffic** | first public demo, a few hundred visits a day, no availability promise | **€62 / month** (€42 with web and API scaled to zero) | €98 (€70) |
| **B. Production small** | meets the 99.5 % availability SLO and the latency SLOs (D-21) at modest traffic | **€333 / month** (€280 with a 1-year PostgreSQL reservation) | €412 (€355) |
| **C. Production with HA** | zone-redundant database and app replicas; more than the SLO needs | **€585 / month** (€478 with reservation) | €715 (€602) |

Not Azure, on top of every scenario at the time: Anthropic model calls, capped at €25 / month by the then default global AI cap (D-07,
FR-110). **Since D-57 (2026-12-08) every user brings their own key and the installation pays no model calls.**

One-off cost of the first full MusicBrainz import: **under €5** (estimate, see [One-off costs](#one-off-costs)).

The three biggest cost drivers are the PostgreSQL compute tier, always-on Container Apps replicas, and log ingestion. Region matters a lot:
Sweden Central is 18–36 % cheaper than West Europe for this solution, mostly because Burstable PostgreSQL costs half as much there.

---

## 1. Requirements

What the hosted solution must provide, taken from the repository (not assumed):

| Ref | Requirement | Source |
|---|---|---|
| R-1 | Web tier: Next.js 16 on Node 26, standalone output in a distroless container; SSR, BFF routes, a streaming SSE route for narration | `frontend/Dockerfile`, CLAUDE.md working notes 9 and 21 |
| R-2 | API: ASP.NET Core on .NET 11, chiseled container, modular monolith | D-15, D-24, ADR 0001 |
| R-3 | PostgreSQL with extensions `pg_trgm` and `unaccent`; database ≈ 15 GB with the full MusicBrainz dump; staging space for desired-state re-imports | `backend/` migrations, working note 8, ADR 0014 |
| R-4 | Keycloak 26.x self-hosted with its own database (`keycloak`) next to the product database | D-03, ADR 0004, `infra/postgres/init/01-keycloak-db.sh` |
| R-5 | Ingest: a CLI run on a schedule (projection daily by default, new dumps twice a week), not always-on; needs ≈ 14 GB of working disk for one dump (7.3 GB `mbdump.tar.bz2` + 0.5 GB derived + 5.4 GB extracted, measured locally on the 2026-12-02 dump) | ADR 0014, `MusicBrainzDump.cs`, local dump folder |
| R-6 | Observability: OpenTelemetry traces, metrics and logs end to end, including custom metrics such as `ai.cost_eur` | NFR-04, ADR 0015 |
| R-7 | Secrets: infrastructure secrets from Key Vault via managed identity; Data Protection key ring (protection in the cloud still open) | D-08, ADR 0009, `infra/bicep/modules/keyvault.bicep` |
| R-8 | Log Analytics workspace (`PerGB2018`, 30-day retention) as the cloud counterpart of LGTM | `infra/bicep/modules/observability.bicep` |
| R-9 | Availability 99.5 % once hosted; typeahead p95 < 100 ms, search < 150 ms, paths < 1.5 s, narration first segment < 3 s | D-21 |
| R-10 | AI cost capped globally (default €25/month) and per user | D-07, NFR-08, FR-110 |
| R-11 | Non-commercial posture | D-01 |

## 2. Assumptions

Everything here is an **assumption or estimate**, not a measured fact. Change one and the numbers in §4 move.

### 2.1 Traffic and load (estimates)

| | A. Demo | B. Production small | C. Production with HA |
|---|---|---|---|
| Visits per month | ≈ 3,000 | ≈ 50,000 | ≈ 50,000 (same as B; HA is about availability, not load) |
| External HTTP requests per month | ≈ 0.2 million | ≈ 3 million (≈ 60 per visit incl. static assets and BFF calls) | ≈ 3 million |
| Internet egress per month | ≈ 10 GB | ≈ 150 GB (≈ 3 MB per visit, mostly the three.js bundle) | ≈ 150 GB |
| Share of time a replica is *active* (not idle) | 10 % | 30 % | 30 % |
| Log and trace ingestion | ≈ 2 GB/month | ≈ 10 GB/month | ≈ 15 GB/month |

### 2.2 Sizing (estimates; to be validated by the k6 rerun on the hosting target, ADR 0002)

| Component | A. Demo | B. Production small | C. Production with HA |
|---|---|---|---|
| Web (Next.js) | 0.5 vCPU / 1 GiB, min 1 replica | 1 vCPU / 2 GiB, min 2 | 1 vCPU / 2 GiB, min 3 (one per zone) |
| API (.NET) | 0.5 vCPU / 1 GiB, min 1 | 1 vCPU / 2 GiB, min 2 | 1 vCPU / 2 GiB, min 3 |
| Keycloak | 1 vCPU / 2 GiB, **min 0** (≈ 30 h running per month; only admins sign in during Phase 2) | 1 vCPU / 2 GiB, min 1 | 1 vCPU / 2 GiB, min 2 |
| Ingest job | 2 vCPU / 4 GiB, ≈ 8 runs × 1 h per month | same | same |
| PostgreSQL | Burstable **B2s** (2 vCore, 4 GiB), Premium SSD 64 GiB | General Purpose **D2ds_v5** (2 vCore, 8 GiB), Premium SSD v2 128 GiB | D2ds_v5 + zone-redundant HA standby, Premium SSD v2 128 GiB |
| Backup retention | 7 days | 14 days | 14 days |

Other assumptions:

- **Laptop measurements carry over.** The local p95 figures (search 52–54 ms, neighbourhood 10–11 ms, artist 7.5–8 ms, paths 20 ms with k6)
  suggest 2 vCore with 8 GiB is enough for Production small. Unverified on Azure hardware; Burstable B2s for the demo is the riskiest
  choice (4 GiB RAM for a 15 GB database plus Keycloak's database).
- **Backup stays inside the free allowance.** Backup storage up to 100 % of provisioned storage is free; a full re-import writes a lot of
  WAL and may push backup storage above that for a few days (risk, §5).
- **Container images**: GitHub Container Registry for the demo (the repository is public); Azure Container Registry Basic from
  Production small, for managed-identity pulls.
- **Inbound data transfer** (downloading MusicBrainz dumps into Azure) is not charged. The Retail Prices API returns no inbound meter;
  not otherwise re-verified.
- **No Front Door / CDN / WAF.** Container Apps ingress with a free managed certificate is assumed enough at this scale (not priced).
- **ACA SLA.** Learn states the Container Apps SLA depends on the scale rules; the exact percentage was not looked up in the SLA document
  (assumed 99.95 % with ≥ 2 replicas; unverified).
- **Month = 730 hours**; one subscription, so the Container Apps free grant applies once.
- Prices exclude VAT. A private (non-business) Dutch subscription pays 21 % VAT on top (general knowledge, not looked up).

## 3. Decisions and recommendations

These are **Claude's recommendations**; the hosting target and region are the user's decision (D-20).

### 3.1 PostgreSQL 19 is not available as a managed service in Europe yet

Fact (Learn, retrieved 2026-12-05): Azure Database for PostgreSQL Flexible Server supports PostgreSQL 19 **in preview, only in the East
Asia region**; PostgreSQL 18 is GA (current minor 18.6). Both `pg_trgm` (1.6) and `unaccent` (1.1) are supported on 18 and 19, after
adding them to `azure.extensions`.

| Option | Monthly cost (Sweden Central) | Pros | Cons |
|---|---|---|---|
| **1. Managed Flexible Server on PostgreSQL 18** (recommended) | Demo B2s €34 (incl. 64 GiB); Prod D2ds_v5 €140 (incl. 128 GiB) | backups, patching, PITR, 99.9 % SLA without HA, in-place major version upgrade to 19 once it is GA in the region | deviates from D-24 (local and CI run 19); must test on 18 |
| 2. Self-hosted PostgreSQL 19 on a VM | Demo B2ms VM + P10 + P6 OS disk **€88**; Prod E2as_v6 (2 vCPU, 16 GiB) + P10 + P6 **€115**, plus backup storage | keeps 19; more RAM per euro on E-series | we patch, back up, monitor and fail over ourselves (same burden as RK-13 for Keycloak); cheaper than managed only from Production small upwards, and only before ops time is counted |
| 3. PostgreSQL 19 in a container on Container Apps | not priced | – | not suitable: the only persistent volume type Container Apps documents is an Azure Files (SMB/NFS) share, a poor fit for a database's data directory |
| 4. Managed PostgreSQL 19 preview in East Asia | not priced | – | preview, wrong continent for an NL audience and GDPR posture |

Moving 19 → 18 is cheap for this project: the catalogue is rebuilt from the MusicBrainz dump by the idempotent ingest (R-03), and the
`admin`, `personal` and `narration` schemas are small. The real cost is **testing on 18**: add an 18 Testcontainers run to CI (or pin
CI to 18) before going live.

### 3.2 Container Apps rather than App Service

| | Container Apps (Consumption) | App Service (Linux) |
|---|---|---|
| Demo (web + API + Keycloak) | ≈ €26 (Sweden Central), or ≈ €6 with scale-to-zero | B2 plan €24 for web + API; whether Keycloak also fits in the plan's memory was not checked |
| Production small | ≈ €167 (2 × web, 2 × API, 1 × Keycloak) | 2 × P1v3 €237, or 2 × P0v3 €118 if all three apps fit in the smaller instances (not checked) |
| Scheduled ingest | Container Apps **jobs** (cron), billed per second | no native job; WebJobs or a separate service |
| Scale to zero | yes | no |
| Managed OTel agent | yes, free (traces and logs to App Insights; **no metrics**) | no |

Recommendation: **Azure Container Apps**, a workload-profiles environment using only the Consumption profile. It is the cheapest option for
the demo, comparable at Production small, and the only one with built-in scheduled jobs. Do not enable a Dedicated profile, private
endpoints or a custom maintenance window unless needed: each of those turns on the Dedicated Plan Management fee (€0.0912/h, ≈ €67/month).

### 3.3 Region

Recommendation: **Sweden Central**. Same EU data residency, 18–36 % cheaper for this mix, PostgreSQL Burstable at half the West Europe price,
Container Apps compute about 30 % cheaper. The extra network latency from the Netherlands is a few tens of milliseconds (estimate, not
measured) and does not touch the server-side latency SLOs. West Europe (Amsterdam) remains the choice if the lowest latency to Dutch
users matters more than ≈ €35–130 per month.

### 3.4 Other recommendations

- **Observability**: Application Insights (workspace-based, in the existing Log Analytics workspace of the Bicep skeleton). The managed
  OTel agent does not forward metrics to Application Insights, so the custom metrics of ADR 0015 (`ai.cost_eur`, `ai.tokens`, …) need either
  the Azure Monitor OpenTelemetry exporter in-process or a small OTel Collector container (≈ €5–6/month at 0.25 vCPU / 0.5 GiB, estimate).
  Set a daily cap and sampling. Self-hosted LGTM in Container Apps is possible (≈ €30–45/month for one 1 vCPU / 2 GiB replica, plus
  Azure Files storage, estimate) but is more work and is not cheaper below ≈ 15 GB of logs per month.
- **Data Protection key ring**: keep it in `admin.data_protection_key` and wrap it with a Key Vault key
  (`ProtectKeysWithAzureKeyVault`); the cost is a few cents a month in key operations. This closes the ADR 0009 open item without a
  certificate to rotate.
- **Ingest working disk**: Container Apps gives a replica at most 8 GiB of ephemeral storage, less than the ≈ 14 GB one dump needs. Mount a
  20 GiB Azure Files share in the ingest job (≈ €1/month), or change the ingest to stream from the archive (BACKLOG candidate).
- **Production small does not need database HA for the 99.5 % SLO.** Flexible Server without HA has a 99.9 % SLA; combined with Container
  Apps that leaves headroom above 99.5 % on paper (SLA is not uptime; planned maintenance restarts a non-HA server briefly). Scenario C is
  for when the target goes up, not for the current SLO.

## 4. Calculation

Region: **Sweden Central** in the tables; West Europe totals at the bottom of each table. Container Apps rows are before the free grant;
the grant is one negative row. Amounts are rounded to cents per row.

### Scenario A – Demo / low traffic

| Resource | SKU / tier | Quantity | Unit price | Monthly |
|---|---|---|---|---|
| Container Apps environment | workload profiles, Consumption profile only | 1 | €0 | €0.00 |
| Web (Next.js) | 0.5 vCPU / 1 GiB, min 1 | 10 % active, 90 % idle | €0.0000219/vCPU-s, €0.0000027/GiB-s active; €0.0000027 idle | €13.30 |
| API (.NET) | 0.5 vCPU / 1 GiB, min 1 | same | same | €13.30 |
| Keycloak | 1 vCPU / 2 GiB, min 0 | ≈ 30 h | same, active rate | €2.95 |
| Ingest job | 2 vCPU / 4 GiB | ≈ 8 h | same, active rate | €1.58 |
| Container Apps free grant | 180k vCPU-s, 360k GiB-s | 1 | – | −€4.92 |
| Container Apps requests | | 0.2 M (2 M free) | €0.3646 / M | €0.00 |
| PostgreSQL Flexible Server 18 | Burstable B2s, no HA | 730 h | €0.0363 / h | €26.50 |
| PostgreSQL storage | Premium SSD 64 GiB | 64 GB | €0.1248 / GB | €7.99 |
| PostgreSQL backup | 7 days, inside the free 64 GiB | – | €0.0939 / GB above allowance | €0.00 |
| Log Analytics + Application Insights | Pay-as-you-go | ≈ 2 GB (5 GB free) | €2.7255 / GB | €0.00 |
| Key Vault | Standard | ≈ 100k operations | €0.0273 / 10k | €0.27 |
| Blob Storage | Hot LRS (current dump, misc.) | 20 GB | €0.0168 / GB | €0.34 |
| Azure Files | Hot LRS, ingest working directory | 20 GiB + operations | €0.0247 / GB | €0.99 |
| Container images | GitHub Container Registry (public) | – | – | €0.00 |
| Internet egress | Microsoft network routing | ≈ 10 GB (100 GB free) | €0.0793 / GB | €0.00 |
| **Total, Sweden Central** | | | | **€62.29** |
| **Total, West Europe** (B2s €53.00, ACA €35.38) | | | | **€97.99** |

Variant **A-lean**: web and API at min 0 replicas (≈ 60 h running each per month). The first request after idle waits for a cold start
of several seconds, which breaks the latency SLOs on that request; acceptable for a demo. Container Apps drops to ≈ €5.51
(West Europe ≈ €7.72): **total ≈ €41.60** (West Europe ≈ €70.33).

### Scenario B – Production small

| Resource | SKU / tier | Quantity | Unit price | Monthly |
|---|---|---|---|---|
| Web (Next.js) | 1 vCPU / 2 GiB, min 2 | 30 % active | see A | €73.31 |
| API (.NET) | 1 vCPU / 2 GiB, min 2 | 30 % active | see A | €73.31 |
| Keycloak | 1 vCPU / 2 GiB, min 1 | 5 % active | see A | €24.08 |
| Ingest job | 2 vCPU / 4 GiB | ≈ 8 h | see A | €1.58 |
| Container Apps free grant | | 1 | – | −€4.92 |
| Container Apps requests | | 3 M (1 M billable) | €0.3646 / M | €0.36 |
| PostgreSQL Flexible Server 18 | General Purpose D2ds_v5, 2 vCore, no HA | 730 h | €0.1705 / h | €124.39 |
| PostgreSQL storage | Premium SSD v2 128 GiB (3,000 IOPS and 125 MB/s included) | 128 GB | €0.1248 / GB | €15.97 |
| PostgreSQL backup | 14 days, inside the free 128 GiB (estimate) | – | €0.0939 / GB above allowance | €0.00 |
| Log Analytics + Application Insights | Pay-as-you-go | ≈ 10 GB (5 GB free) | €2.7255 / GB | €13.63 |
| Key Vault | Standard | ≈ 300k operations | €0.0273 / 10k | €0.82 |
| Container Registry | Basic | 30.42 days | €0.1519 / day | €4.62 |
| Blob Storage | Hot LRS | 40 GB | €0.0168 / GB | €0.67 |
| Azure Files | Hot LRS, ingest working directory | 20 GiB + operations | €0.0247 / GB | €0.99 |
| Internet egress | Microsoft network routing | ≈ 150 GB (100 GB free) | €0.0793 / GB | €3.96 |
| Azure DNS | public zone (optional; the registrar's DNS also works) | 1 | €0.4558 | €0.46 |
| **Total, Sweden Central** | | | | **€333.23** |
| With a 1-year reservation on PostgreSQL compute (€426.60 per vCore per year → €71.10/month) | | | | **€279.94** |
| **Total, West Europe** (PostgreSQL €141.04, ACA €228.89) | | | | **€411.61** |
| West Europe with a 1-year reservation (€84.62/month) | | | | **€355.19** |

### Scenario C – Production with HA

Same as B, with these changes: web and API at min 3 replicas, Keycloak at min 2 (needs Keycloak clustering configured), zone-redundant
HA on PostgreSQL, ≈ 15 GB of logs.

| Resource | Change from B | Monthly |
|---|---|---|
| Container Apps (web 3 × €36.65, API 3 × €36.65, Keycloak 2 × €24.08, job, grant) | more replicas | €264.73 |
| Container Apps requests | – | €0.36 |
| PostgreSQL D2ds_v5 + zone-redundant HA standby | standby billed like the primary (assumption: Learn confirms a cost increase for the standby, the exact doubling was not checked on the pricing page) | €248.78 |
| PostgreSQL storage, primary + standby | 2 × 128 GiB | €31.95 |
| Log Analytics + Application Insights | ≈ 15 GB | €27.25 |
| Key Vault, Container Registry, Blob, Files, egress, DNS | unchanged | €11.52 |
| **Total, Sweden Central** | | **€584.61** |
| With a 1-year reservation on both PostgreSQL nodes | | **€478.03** |
| **Total, West Europe** | | **€715.21** (with reservation €602.38) |

Not priced in C: zone redundancy for a Container Apps environment needs the environment in a virtual network (assumption; the VNet itself is
free); a small amount of inter-zone traffic at €0.0091/GB.

### Non-Azure costs

| Item | Monthly | Note |
|---|---|---|
| Anthropic API (narration on Sonnet 5.5, natural-language queries on Haiku 5.5) | **≤ €25** | Governed by the global AI cap in the admin screen (D-07 default €25/month). The project's price table defaults (Sonnet 5.5 €2 / €10, Haiku 5.5 €0.10 / €0.50 per million input / output tokens, working note 21) were not re-checked against Anthropic's price list. Rough scale: one uncached narration of ≈ 3k input + 0.6k output tokens costs ≈ €0.012, so the cap buys ≈ 2,000 uncached narrations a month (estimate); cached narrations are free (AI-05). |
| Azure OpenAI as alternative provider (D-09) | ≤ the same cap | Pay-per-token; the same cap applies whichever provider is chosen. Not priced separately. |
| Domain name | ≈ €1–2 | Estimate; no domain registered yet (open topic 2). |
| GitHub, GitHub Actions, GHCR | €0 | Public repository (estimate based on GitHub's public-repository terms; not re-checked). |

### One-off costs

| Item | Cost (Sweden Central) | Note |
|---|---|---|
| First full import: scale PostgreSQL temporarily to General Purpose D4ds_v5 for ≈ 4 h, then back | ≈ €1.36 | Locally the full import took ≈ 4.5 minutes (working note 8); 4 h is a generous margin. Scaling restarts the server. Do not use a v6 SKU for this: scaling from v6 back to Burstable is not supported. |
| Ingest job during the first import, 2 vCPU / 4 GiB, ≈ 4 h | ≤ €1 | Mostly inside the free grant if done early in the month. |
| Downloading the dump (≈ 8 GB) into Azure | €0 | Inbound transfer (assumption, §2). |
| Storage sizing | €0 | Premium SSD can only grow, never shrink: size for steady state, not for the import peak. |

## 5. Cost levers and risks

| Lever / risk | Effect | Note |
|---|---|---|
| **Region** | −18 % to −36 % | Sweden Central instead of West Europe (§3.3). |
| **Reserved capacity for PostgreSQL** | −43 % on DB compute (1 yr), −62 % (3 yr) in Sweden Central | Only for General Purpose / Memory Optimized; commit only once the SKU has been validated by the k6 rerun. |
| **Container Apps savings plan** | ≈ −14 % (1 yr) / −18 % (3 yr) on active vCPU | From the `savingsPlan` field of the price API; idle and memory rates also drop. |
| **Scale to zero** | demo −€21/month | Costs a cold start on the first request (A-lean). Keycloak at min 0 is fine while only admins sign in; from Phase 3 (end-user accounts) keep it at min 1. |
| **Right-sizing web/API** | 0.5 vCPU / 1 GiB per replica instead of 1 / 2 saves ≈ €73/month in B | Measure first; SSR and the path finder's BFS run in these processes. |
| **Burstable vs General Purpose** | B2ms (8 GiB) is €53/month vs D2ds_v5 €124 in Sweden Central | Burstable cannot have HA and depends on CPU credits; path searches and re-imports are CPU-heavy. Acceptable for the demo, risky for an SLO. |
| **Log ingestion volume** (risk) | €2.73 per GB above 5 GB | The largest variable cost. Use sampling, a daily cap, and avoid sending Container Apps console logs *and* OTel logs for the same events. Analytics retention is 30 days included (90 days for Application Insights tables); longer retention costs €0.1185/GB-month. |
| **Egress** (risk) | €0.0793/GB above 100 GB | The three.js sky is the biggest asset; long cache headers on hashed bundles keep repeat visits cheap. A CDN in front only pays off at much larger volumes (not priced). |
| **Backup retention and WAL churn** (risk) | €0.0939/GB above the free allowance | A full re-import rewrites much of the catalogue; with 35-day retention backup storage can exceed provisioned storage. Keep 7–14 days; long-term backup is a separate paid feature. |
| **PostgreSQL storage growth** (risk) | storage autogrow doubles size *and* price in one step on Premium SSD | Phase 2 adds ListenBrainz and Discogs data (D-26, D-27): expect the database to grow beyond 15 GB. Premium SSD v2 grows in 1 GiB steps; prefer it from Production small. |
| **Dedicated Plan Management fee** (risk) | ≈ €67/month | Triggered by a Dedicated workload profile, private endpoints or planned-maintenance windows in Container Apps. |
| **Keycloak** | ≈ €24–48/month of the Container Apps bill | The price of D-03. A managed identity provider was out of scope (D-03); RK-13 asks to revisit at the hosting decision. |

## 6. Known limitations

- **Traffic, log volume, active share, egress and replica sizes are estimates**, not measurements. The k6 suite (`perf/k6`) should be
  rerun on the chosen SKUs before any reservation is bought (ADR 0002 already requires that rerun).
- **PostgreSQL 19 availability will change.** Managed 19 was preview-only in East Asia on 2026-12-05. Recheck the supported-versions page
  before deciding between options 1 and 2 in §3.1.
- **SLA figures**: the PostgreSQL SLA values (99.9 / 99.95 / 99.99 %) come from Learn. The Container Apps and single-VM SLA percentages
  were not looked up in Microsoft's SLA document. Whether Burstable servers are covered by the 99.9 % SLA was not checked.
- **HA standby billing** is assumed to equal the primary (compute and storage); not confirmed on the pricing page, which does not render
  prices without a browser.
- **Container Apps per-second prices** are derived from USD meters times 0.9116; the EUR API rounds them (see `unit-prices.md`).
- **Not priced**: Azure Front Door / CDN / WAF, Defender for Cloud plans, Azure Backup for a self-hosted VM, App Insights availability
  tests, Azure Monitor alert rules (cents each), VNet-related costs in scenario C, Microsoft support plans, staff time for operations.
- **Retail list prices**: an Enterprise Agreement, CSP or MCA contract, Azure credits (for example Visual Studio subscriptions) or the Azure
  free account (12 months of a Burstable B1ms PostgreSQL server) change the bill. B1ms (2 GiB) is too small for the full dump anyway.
- **SKU specifications from memory**: vCPU/RAM of the VM sizes (B2ms 8 GiB, E2as_v6 16 GiB) and App Service plans were not looked up;
  the PostgreSQL SKU specifications (B2s 4 GiB, B2ms 8 GiB, D2ds_v5 8 GiB) follow the Learn compute page (4 GiB per vCore for General
  Purpose) and the pricing calculator.
- Prices change. Re-run the queries in `unit-prices.md` before relying on these numbers.

## 7. Sources

Retrieved **2026-12-05** unless stated otherwise.

**Prices**

- Azure Retail Prices API, `https://prices.azure.com/api/retail/prices` (all unit prices; queries per row in [`unit-prices.md`](unit-prices.md)).
- Azure pricing calculator data, PostgreSQL: `https://azure.microsoft.com/api/v3/pricing/postgresql/calculator/` (cross-check of the
  Burstable regional prices).

**Product facts (Microsoft Learn)**

- Supported PostgreSQL versions (19 preview in East Asia only; 18.6 current): https://learn.microsoft.com/azure/postgresql/configure-maintain/concepts-supported-versions
- Version policy (19: Azure support from 19-Nov-2026, preview, East Asia only): https://learn.microsoft.com/azure/postgresql/configure-maintain/concepts-version-policy
- Release notes, November 2026 (PostgreSQL 19 preview): https://learn.microsoft.com/azure/postgresql/release-notes/release-notes
- In-place major version upgrades: https://learn.microsoft.com/azure/postgresql/configure-maintain/concepts-major-version-upgrade
- Extensions `pg_trgm` and `unaccent` per version: https://learn.microsoft.com/azure/postgresql/extensions/concepts-extensions-versions
- Allow-listing extensions (`azure.extensions`): https://learn.microsoft.com/azure/postgresql/extensions/how-to-allow-extensions
- SLA without HA 99.9 %, same-zone 99.95 %, zone-redundant 99.99 %: https://learn.microsoft.com/azure/reliability/reliability-database-postgresql
- Burstable does not support HA; HA standby adds cost: https://learn.microsoft.com/azure/postgresql/high-availability/how-to-configure-high-availability
- Compute tiers and backup retention 7–35 days: https://learn.microsoft.com/azure/postgresql/compute-storage/concepts-compute
- Backup storage free up to 100 % of provisioned storage: https://learn.microsoft.com/azure/postgresql/backup-restore/concepts-backup-restore
- Storage, Premium SSD vs v2, IOPS per size: https://learn.microsoft.com/azure/postgresql/compute-storage/concepts-storage
- Premium SSD v2 (not with Burstable; 3,000 IOPS / 125 MB/s included): https://learn.microsoft.com/azure/postgresql/compute-storage/concepts-storage-premium-ssd-v2
- Premium SSD autogrow doubles size and cost: https://learn.microsoft.com/azure/postgresql/compute-storage/concepts-storage-premium-ssd
- Flexible Server overview (v6 cannot scale back to Burstable): https://learn.microsoft.com/azure/postgresql/overview
- PostgreSQL on VMs vs managed: https://learn.microsoft.com/azure/postgresql/configure-maintain/overview-postgres-choose-server-options
- Container Apps billing (free grant; idle rate; jobs at active rate; Dedicated Plan Management triggers): https://learn.microsoft.com/azure/container-apps/billing
- Container Apps CPU/memory combinations; Consumption max: https://learn.microsoft.com/azure/container-apps/containers
- Container Apps ephemeral storage max 8 GiB; Azure Files mounts; no Blob/NetApp mounts: https://learn.microsoft.com/azure/container-apps/storage-mounts
- Container Apps jobs (replica timeout, retries, maintenance interruptions): https://learn.microsoft.com/azure/container-apps/jobs
- Container Apps workload profiles: https://learn.microsoft.com/azure/container-apps/workload-profiles-overview
- Free managed certificates for custom domains: https://learn.microsoft.com/azure/container-apps/custom-domains-managed-certificates
- Managed OpenTelemetry agent (free; App Insights gets logs and traces, not metrics): https://learn.microsoft.com/azure/container-apps/opentelemetry-agents
- Container Apps reliability (SLA depends on scale rules): https://learn.microsoft.com/azure/reliability/reliability-container-apps
- Well-Architected guidance for Container Apps (replica counts, availability zones): https://learn.microsoft.com/azure/well-architected/service-guides/azure-container-apps
- Application Insights billed through Log Analytics, 5 GB free per billing account: https://learn.microsoft.com/azure/azure-monitor/app/application-insights-faq
- Log retention (30 days included, 90 for Application Insights tables): https://learn.microsoft.com/azure/azure-monitor/logs/data-platform-logs and https://learn.microsoft.com/azure/azure-monitor/logs/data-retention-configure

**Repository** (state of branch `phase-2` on 2026-12-05): `CLAUDE.md` (D-01..D-29, working notes 8, 9, 14, 21), `docs/PRODUCT_BRIEF.md`
(NFR-01, NFR-04, NFR-08), `docs/adr/0002`, `0004`, `0007`, `0009`, `0014`, `0015`, `docs/RISKS.md` (OQ-01, RK-07, RK-13),
`infra/docker-compose.yml`, `infra/bicep/`, `backend/src/Sonstellation.Infrastructure/Ingest/MusicBrainz/MusicBrainzDump.cs`.
