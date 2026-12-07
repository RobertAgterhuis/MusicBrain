# Install Sonstellation with Docker

The self-hosted variant (D-49): everything runs in Docker Compose on one computer. The first time you open it, a setup screen downloads
and imports the music data and creates your administrator account (ADR 0018, "Slice 4.2").

## What you need

| | |
|---|---|
| Docker | Docker Desktop (Windows, macOS) or Docker Engine with the Compose plugin (Linux) |
| A shell | PowerShell 7 (`pwsh`) on Windows, or bash 4+ with `openssl` (Linux, macOS, Git Bash) |
| Disk | About **100 GB** free for all three sources (D-11); MusicBrainz alone needs far less. The setup screen measures the newest releases and tells you whether your selection fits before anything is downloaded |
| Network | Outbound https to `data.metabrainz.org`, `data.discogs.com` and the Wikimedia sites |
| Time | Hours for the full data, mostly unattended (see [How long it takes](#how-long-it-takes)) |

**Docker Desktop keeps every volume on its own virtual disk.** That disk reports its own free space, not the drive's, and it only grows.
Before you start: Docker Desktop → **Settings → Resources → Disk image size**: set it large enough for the data and **below** the free
space of the drive that holds the image, and keep the image on a drive with room. A full Docker disk takes PostgreSQL and Docker down.

## Ports

| Port | What | Published on |
|---|---|---|
| 3000 | Sonstellation (web) | `SONSTELLATION_BIND_ADDRESS`, default `127.0.0.1` (this computer only) |
| 8081 | Keycloak (sign-in pages, admin console) | `127.0.0.1` |
| 5432 | PostgreSQL | `127.0.0.1` |
| 3001, 4317, 4318 | Grafana and the OpenTelemetry collector | `127.0.0.1` |

The API is not published: the web container reaches it inside the Compose network. `WEB_PORT`, `KEYCLOAK_PORT`, `POSTGRES_PORT` and
`GRAFANA_PORT` in `.env` change the host ports.

## Install

From the repository folder:

```bash
# 1. Write .env with fresh random secrets and the key-ring certificate (infra/secrets/data-protection.pfx).
pwsh -File infra/setup/new-env.ps1        # Windows
bash infra/setup/new-env.sh               # Linux, macOS, Git Bash

# 2. Start everything.
docker compose -f infra/docker-compose.yml --env-file .env up -d --wait
```

`new-env` prints no secret, never changes a value that is already in `.env` and never replaces an existing certificate, so it is safe to
run again (it adds keys a newer version needs). It writes `COMPOSE_PROFILES=app,worker`, which is why a plain `up` also starts the web
tier, the API and the **worker**. The worker must run: it does the imports, and afterwards the daily check for new source data.

Compose lets variables in your shell win over `.env`. If your shell already exports names such as `POSTGRES_PASSWORD` or `KEYCLOAK_ADMIN`
(developers: from another checkout), start from a clean shell — otherwise the stack is created with those values and `.env` no longer
matches it.

Keep `.env` and `infra/secrets/` private and back them up together: the certificate decrypts the stored keys for external services. On
Linux and macOS both are created readable by you alone; on Windows they inherit the folder's permissions, so keep the repository in your
own profile or restrict the folder.

Then open **<http://localhost:3000>** on the same computer.

## What setup does

Every page leads to the setup screen until you press **Finish setup**:

1. **Disk space** — the worker measures the newest releases and the free space of its disks.
2. **Sources** — MusicBrainz (required), Wikimedia (asks for a contact address, which Wikimedia requires) and Discogs.
3. **Import** — download, checksum, import, then database maintenance; progress, speed, time left and log lines per job. You can close
   the page; the worker goes on, and continues after a restart at its last finished step.
4. **Keys** — the Anthropic key for route stories and plain-language questions; skippable, can be entered later on the admin screen.
5. **Administrator** — your e-mail address and a password (12+ characters). The worker creates the account in Keycloak through the
   client `sonstellation-setup`, which may only manage users of the Sonstellation realm, and then removes that client's rights.
6. **Finish** — locks setup for good. Sign in as the administrator.

The step-by-step guide with screenshots is in the app: **Help → Administration → Setup** (`/en/help/administration#setup`).

### Setup works only on this computer

Until an administrator exists, whoever reaches the setup screen could make themselves one. So setup answers only when **all** of these
hold (rule `setup-access-v2`):

- the web port is published on a loopback address: `SONSTELLATION_BIND_ADDRESS=127.0.0.1` (the default);
- no reverse proxy is declared: `SONSTELLATION_TRUSTED_PROXY_HOPS=0` (the default) — or, behind a proxy, the visitor's own address is
  loopback;
- the request names this computer (`localhost`, `127.0.0.1`, `[::1]`) and comes from the page itself (defence against DNS rebinding and
  cross-site requests).

With any other bind address the setup page says *Setup opens only on this computer* to everybody, including you. **Finish setup before
you change the bind address or put a proxy in front.** Docker cannot tell your browser from another computer's once the port is open to
the network, which is why the bind address itself is part of the rule.

## How long it takes

Measured on the development machine (Windows 11, Docker Desktop, NVMe; 2026-12 releases):

| Step | Size / duration |
|---|---|
| MusicBrainz download | `mbdump.tar.bz2` 7.8 GB + `mbdump-derived.tar.bz2` 0.5 GB |
| MusicBrainz import (after extraction) | 8 min, 3.06 M artists |
| Discogs download | releases dump 10.6 GB |
| Discogs import | 11–14 min, 12.4 M credit relations |
| Whole setup on the small test fixtures | about 20 s |

Not yet measured end to end on the full data through the setup screen: the download time (your connection) and the single-threaded bzip2
extraction of the MusicBrainz archives. Expect one to a few hours in total.

## Stop, start, update

```bash
docker compose -f infra/docker-compose.yml --env-file .env stop        # stop; data stays
docker compose -f infra/docker-compose.yml --env-file .env up -d       # start again
docker compose -f infra/docker-compose.yml --env-file .env logs -f worker
```

A job that was running when you stopped continues at its last finished step. Never use `down -v` unless you want to delete the database,
the downloads and Keycloak's accounts.

New source data: **Admin → Source data** shows when a newer release exists and has **Update now** (help: Administration → Data updates).

## Opening it to your network

After setup is finished:

1. Put a TLS-terminating reverse proxy in front; Keycloak runs with plain http enabled for localhost use and must not be exposed without TLS.
2. Set `SONSTELLATION_TRUSTED_PROXY_HOPS` to the number of proxies, `SONSTELLATION_BIND_ADDRESS` to the address the proxy reaches, and
   `AUTH_URL`, `Site__PublicUrl` and the Keycloak host name settings to the public addresses.
3. `docker compose … up -d` again.

Public hosting itself is not part of this variant (BACKLOG, D-49).

## If no administrator can sign in (break-glass)

```bash
pwsh -File infra/setup/break-glass.ps1    # Windows
bash infra/setup/break-glass.sh           # Linux, macOS, Git Bash
```

The script creates (or resets) the account `e2e-admin@example.invalid` with the administrator role, with the password
`E2E_ADMIN_PASSWORD` from `.env` (`new-env` generates it), through Keycloak's own administrator. It prints no secret and puts
none on a command line. Sign in with it, repair your own account in the Keycloak console (<http://localhost:8081>, `KEYCLOAK_ADMIN` /
`KEYCLOAK_ADMIN_PASSWORD` from `.env`), then disable the break-glass account again. A new installation does not have this account until
you run the script. Help: Administration → The break-glass account.

## Existing development installations

An installation that already holds an imported catalogue is **adopted** as set up when the `ops` migrations run (`Ingest migrate` or the
worker's start): it never shows the setup screen, and the daily update check starts. Its Keycloak realm is not re-imported, so it has no
`sonstellation-setup` client; the first-administrator job is never offered there. Run `new-env` once to add the new keys
(`SONSTELLATION_SETUP_CLIENT_SECRET`, the certificate, `COMPOSE_PROFILES`) before the next `up`: Compose refuses to start without them, and
the API and worker now run in Production mode and refuse to start without the key-ring certificate.
