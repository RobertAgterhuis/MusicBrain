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
Before you start, open Docker Desktop → **Settings → Resources → Advanced** (the tab is named *Resources* or *VM resources*):

- **macOS, Linux, and Windows with the Hyper-V backend:** set **Disk usage limit** large enough for the data and **below** the free
  space of the drive that holds the disk image (**Disk image location** on the same page), and keep the image on a drive with room.
- **Windows with the WSL 2 backend (the default):** Docker Desktop lists no disk limit for this backend; the virtual disk grows as it
  fills. Make sure the drive that holds it has the room.

A full Docker disk takes PostgreSQL and Docker down.

## Ports

| Port | What | Published on |
|---|---|---|
| 3000 | Sonstellation (web) | `SONSTELLATION_BIND_ADDRESS`, default `127.0.0.1` (this computer only) |
| 8081 | Keycloak (sign-in pages, admin console) | `127.0.0.1` |
| 5432 | PostgreSQL | `127.0.0.1` |
| 3001, 4317, 4318 | Grafana and the OpenTelemetry collector | `127.0.0.1` |

The API is not published: the web container reaches it inside the Compose network. `WEB_PORT`, `KEYCLOAK_PORT`, `POSTGRES_PORT`,
`GRAFANA_PORT`, `OTEL_GRPC_PORT` (4317) and `OTEL_HTTP_PORT` (4318) in `.env` change the host ports. If another program already uses one
of them, `up` stops with *port is already allocated* — on Windows: *ports are not available … Only one usage of each socket address* —
and leaves the containers it had already started running: set the key to a free port and run `up` again. Choose ports below 49152;
the numbers above that are handed out to programs for their outgoing connections (on Windows and most Linux systems), so one that is
free now can be taken at the next start. For the web port, also read
[Changing the web address or port](#changing-the-web-address-or-port) first.

### A second installation on the same computer

Two checkouts started with the commands below are **the same Compose project** (`sonstellation`): the second `up` would replace the
first one's containers and use its volumes — its database and Keycloak accounts — with other passwords. This is also the case for a
new checkout next to a development stack. Give the second installation its own name, ports and network in its `.env`, after `new-env`
and **before the first `up`**:

```bash
COMPOSE_PROJECT_NAME=sonstellation-2          # its own containers and volumes
WEB_PORT=3005
Site__PublicUrl=http://localhost:3005         # must match WEB_PORT
KEYCLOAK_PORT=8082
POSTGRES_PORT=5433
GRAFANA_PORT=3002
OTEL_GRPC_PORT=4327
OTEL_HTTP_PORT=4328
SONSTELLATION_SUBNET=172.31.0.0/24            # these three together
SONSTELLATION_GATEWAY_IP=172.31.0.1
SONSTELLATION_WEB_IP=172.31.0.10
```

`new-env` has already written lines for some of these keys (`WEB_PORT=` with nothing after it, `Site__PublicUrl=http://localhost:3000`,
`KEYCLOAK_PORT=8081`): change those lines, or add yours below them — the last line for a key is the one Compose uses.
`docker compose -f infra/docker-compose.yml --env-file .env config` shows the result without starting anything: the first line must
say `name:` with your project name.

Every command in this guide, and the break-glass script, then works on that installation as long as it is run from that checkout with
its `.env`. Check with `docker compose -f infra/docker-compose.yml --env-file .env ps` that the names start with your project name
before you stop or remove anything.

## Install

From the repository folder:

```bash
# 1. Write .env with fresh random secrets and the key-ring certificate (infra/secrets/data-protection.pfx).
pwsh -File infra/setup/new-env.ps1        # Windows
bash infra/setup/new-env.sh               # Linux, macOS, Git Bash

# 2. Start everything.
docker compose -f infra/docker-compose.yml --env-file .env up -d --wait
```

`new-env` prints no secret and never replaces an existing certificate. What it does with `.env` depends on whether there is one:

- **No `.env` yet** (a new installation): it writes the whole file from `.env.example`, with fresh random secrets,
  `SONSTELLATION_ENVIRONMENT=Production` and `COMPOSE_PROFILES=app,worker` — which is why a plain `up` also starts the web tier, the API
  and the **worker**. The worker must run: it does the imports, and afterwards the daily check for new source data.
- **A `.env` exists**: nothing in it is changed. It first keeps a copy (`.env.backup-<date>-<time>`), then fills keys whose value is
  empty and adds keys that are missing at the end, under a dated comment. Your comments and every other line stay as they are. It never
  sets `SONSTELLATION_ENVIRONMENT` or `COMPOSE_PROFILES` there: those two turn a stack into a self-hosted one, and that is your decision
  (see [Existing development installations](#existing-development-installations)). A second run changes nothing and makes no new copy.

It stops with an explanation, before writing anything, when `infra/secrets` cannot be written, and when the certificate exists but
`.env` has no password for it (a `.env` that was lost): a new password would not open the old certificate. Restore `.env` from your
backup in that case.

Compose lets variables in your shell win over `.env`. If your shell already exports names such as `POSTGRES_PASSWORD` or `KEYCLOAK_ADMIN`
(developers: from another checkout), start from a clean shell — otherwise the stack is created with those values and `.env` no longer
matches it.

Keep `.env` and `infra/secrets/` private and back them up together: the certificate decrypts the stored keys for external services.
`new-env` makes `.env` and its copies readable by your account alone (mode 600; on Windows an access list with only you on it). The
certificate is protected by its password; on Windows it is yours alone as well, on Linux and macOS it stays readable (mode 644) because
the containers run as another user and must read it — so keep the repository folder itself out of other users' reach there.

Then open **<http://localhost:3000>** on the same computer.

## What setup does

Every page leads to the setup screen until you press **Finish setup**:

1. **Disk space** — the worker measures the newest releases and the free space of its disks.
2. **Sources** — MusicBrainz (required), Wikimedia (asks for a contact address, which Wikimedia requires) and Discogs.
3. **Import** — download, checksum, import, then database maintenance; progress, speed, time left and log lines per job. You can close
   the page; the worker goes on, and continues after a restart at its last finished step.
4. **AI keys** — nothing to enter (D-57): the installation keeps no AI key. Every user enters their own after signing in, under
   **AI and your key**, and only their own stories and questions use it. Without one a user gets no new route story and no
   plain-language question; everything else works.
5. **Administrator** — your e-mail address and a password (12+ characters). The worker creates the account in Keycloak through the
   client `sonstellation-setup`, which may only manage users of the Sonstellation realm, and then removes that client's rights. It
   also puts you on the installation's **user list** as its first Administrator: that list, not Keycloak, decides who gets in.
6. **Finish** — locks setup for good. Sign in as the administrator.

**The first visit after setup.** From then on Sonstellation opens with a **sign-in screen**: every page needs an account (D-58). The
finished screen offers **Sign in as administrator**; any other address of the app leads to the sign-in screen and, after signing in, to
the page you asked for. Only the help (`/en/help`, `/nl/help`) and a map shared by its secret link open without an account. Nobody can
register: you invite people under **Administration → Users and rights** (D-60). Type an address and choose a role — **User**,
**Data manager** (source data and database maintenance, nothing else) or **Administrator** — and the screen shows a **temporary
password once**. Hand it over yourself; Sonstellation sends no e-mail. The worker creates the sign-in account in Keycloak through the
client `sonstellation-invitations`, which may manage users of the Sonstellation realm and nothing else, and Keycloak makes the person
choose their own password at the first sign-in. An account that exists in Keycloak but is not on the list can sign in and sees only
a page saying it has no access. The worker must be running for invitations to complete. Help: Administration → Users and rights.

**You do not have to wait for everything.** *Finish setup* works as soon as **MusicBrainz is imported** and the **administrator exists**.
Wikimedia, Discogs and the closing database maintenance may still be waiting or running: the Finish step shows them with their progress
under *Continues in the background*, and they go on after you finish — nothing is cancelled. Meanwhile:

- the app can be used. Everyone who is signed in sees a slim notice — *Still adding data: texts from Wikimedia and credits from Discogs. You can
  explore already; artist pages and routes get richer when it is done.* It goes away by itself when the imports end, and a visitor can
  close it for their browser session. It names sources only: no progress, no errors;
- the progress is on **Admin → Source data**, with the same steps and bars as the setup screen;
- **Update now** and the daily check for new source data wait until the import has ended (the first check follows within fifteen minutes);
- artists have no biography and no influences until Wikimedia is in, and no credits (so some routes are longer or missing) until Discogs
  is in.

If Wikimedia or Discogs fails after you finished, the notice simply disappears and **Admin → Source data** shows the failed job with its
reason; start it again there with **Update now**. A MusicBrainz job that waits, runs or failed always keeps setup open.

The step-by-step guide with screenshots is in the app: **Help → Administration → Setup** (`/en/help/administration#setup`).

### Setup works only on this computer

Until an administrator exists, whoever reaches the setup screen could make themselves one. So setup answers only when **all** of these
hold (rules `setup-access-v3`, `setup-host-v2`, `setup-origin-v2`):

- the web port is published on a loopback address: `SONSTELLATION_BIND_ADDRESS=127.0.0.1` (the default);
- no reverse proxy is declared: `SONSTELLATION_TRUSTED_PROXY_HOPS=0` (the default);
- the request came straight from a browser on this computer: it carries none of the headers a proxy, tunnel or CDN adds
  (`X-Forwarded-For`, `Forwarded`, `X-Forwarded-Host`, `X-Forwarded-Proto`, `X-Real-IP`, `Via`, `CF-Connecting-IP`, `True-Client-IP`);
- the request names this computer (`localhost`, `127.0.0.1`, `[::1]` — not your public host name) and comes from the setup page itself,
  on the same address and port (defence against DNS rebinding and against other pages and programs on this computer).

Otherwise the setup page says why to everybody, including you — *Setup opens only on this computer*, *Setup is closed behind a reverse
proxy*, *Setup does not open through a proxy or tunnel*, *Open setup at localhost* — and every setup call is a 404. **Finish setup
before you change the bind address or put a proxy or tunnel in front.** Docker cannot tell your browser from another computer's once the
port is open to the network, and a proxy or tunnel on this computer makes every remote visitor arrive from this computer; that is why
these settings themselves are part of the rule.

**What this cannot see.** Two things remain while setup is open, so keep that time short and do not run a tunnel or proxy to port 3000
until setup is finished:

- a proxy or tunnel on this computer that adds **none** of those headers **and** rewrites the host name to `localhost` is
  indistinguishable from your browser;
- any program running on this computer under any account can reach `localhost:3000` just as your browser can. Setup is meant for a
  computer you control.

While the API cannot be reached or is still starting, every page says *Sonstellation is starting* and tries again by itself; the app is
never shown before the API has said that setup is finished.

## How long it takes

Measured end to end through the setup screen on the development machine (Windows 11, Docker Desktop, NVMe, a connection that gave
about 15 MB/s; releases MusicBrainz 2026-12-05 and Discogs 2026-12-01; MusicBrainz and Discogs, without Wikimedia):

| Step | Size / duration |
|---|---|
| Images built (first `up`) | about 1 min with a warm build cache; several minutes the very first time |
| Start until the setup screen answers | about 1 min |
| MusicBrainz download | 8.3 GB (`mbdump.tar.bz2` 7.8 GB + `mbdump-derived.tar.bz2` 0.5 GB): 10 min |
| MusicBrainz extraction (one processor core) | 11 min, 5.7 GB of tables |
| MusicBrainz import | 4–7 min, 3.06 M artists |
| Discogs download | 11.4 GB: 12 min |
| Discogs import | 15 min, 12.4 M credit relations — about 9 of them reading the file |
| Database maintenance | under a minute |
| **Whole import** | **55 min** |
| Disk afterwards | database 20 GB, downloads kept 20 GB; about 64 GB in use at the peak. The setup screen estimated 78 GB |
| Whole setup on the small test fixtures | about 20 s |

Your download time depends on your connection; the rest on processor and disk. Expect one to two hours in total. Every job says
in words what it is doing. A download job shows *Downloading*, *Checking* and (MusicBrainz) *Unpacking*, with a bar that starts again
for each. An import shows a bar while it reads the downloaded files — the longest part — and then goes through *Matching artists and
connections*, *Writing the changes*, *Updating the database statistics* and *Finishing*: single database operations that cannot show a
percentage, so the screen shows a moving band and says so. Sizes are decimal everywhere (1 GB = 1,000,000,000 bytes), on the screens and
in the log lines.

Wikimedia is not in the table: it fetches texts for the best-known artists through Wikimedia's interfaces, one request at a time with a
pause in between, which is slow by design (about half an hour for ten thousand artists on the owner's installation). Its job shows
three steps: *Asking Wikidata who influenced whom* (one query, a moving band), *Looking up the Wikipedia pages of the artists* and
*Fetching the texts from Wikipedia*, the last two with a bar that counts artists and pages. Not measured yet on the full databases: how
long *Updating the database statistics* takes at the end of each import.

## Stop, start, update

```bash
docker compose -f infra/docker-compose.yml --env-file .env stop        # stop; data stays
docker compose -f infra/docker-compose.yml --env-file .env up -d       # start again
docker compose -f infra/docker-compose.yml --env-file .env logs -f worker
```

A job that was running when you stopped continues at its last finished step. Never use `down -v` unless you want to delete the database,
the downloads and Keycloak's accounts.

**One error in the API's log at the very first start is expected.** The API and the worker start together, and the worker creates the
database tables; an API that is a moment earlier logs `relation "admin.data_protection_key" does not exist` (*An error occurred while
reading the key ring*) once. It reads the key ring again when it needs it, and the web tier waits until the API can answer. The same
lines at a later start, or repeated, are not expected: look at the worker's log then.

New source data: **Admin → Source data** shows when a newer release exists and has **Update now** (help: Administration → Data updates).

## Opening it to your network

After setup is finished:

1. Put a TLS-terminating reverse proxy in front; Keycloak runs with plain http enabled for localhost use and must not be exposed without TLS.
2. Set `SONSTELLATION_TRUSTED_PROXY_HOPS` to the number of proxies, `SONSTELLATION_BIND_ADDRESS` to the address the proxy reaches, and
   `Site__PublicUrl` and the Keycloak host name settings to the public addresses, and change Keycloak's redirect addresses as described
   under [Changing the web address or port](#changing-the-web-address-or-port).
3. `docker compose … up -d` again.

Inside the Compose network the containers talk plain **http** to each other: the web tier and the API to Keycloak
(`http://keycloak:8080`), the worker to Keycloak's admin API during setup (with the setup client's secret and, once, the first
administrator's password), the web tier to the API. That network is a private bridge on this one computer, never published, so nothing
leaves the machine unencrypted; it does mean the Compose file is for a single host. Do not stretch that network over several machines
(Swarm overlay, a remote Docker context) without putting TLS between the services first.

Public hosting itself is not part of this variant (BACKLOG, D-49).

## Changing the web address or port

Keycloak learns where the web tier lives **once**, when the realm is imported at the very first start: `Site__PublicUrl` (default
`http://localhost:3000`) is written into the sign-in client's redirect addresses. Changing `WEB_PORT` or `Site__PublicUrl` in `.env`
afterwards does not change Keycloak, and signing in then fails with *Invalid parameter: redirect_uri*. To change the address of an
installation that has already started:

1. In `.env`, set `WEB_PORT` (if the port changes) and `Site__PublicUrl` to the new address, for example `http://localhost:3005`. Keep
   the two in step: `Site__PublicUrl` must be the address you type in the browser.
2. Open the Keycloak console at <http://localhost:8081> and sign in with `KEYCLOAK_ADMIN` / `KEYCLOAK_ADMIN_PASSWORD` from `.env`.
3. Choose the realm **sonstellation** (top left) → **Clients** → **sonstellation-web** → tab **Settings**.
4. Under **Access settings**, replace the old address by the new one in three fields:
   - **Valid redirect URIs**: `http://localhost:3005/api/auth/callback/keycloak`
   - **Valid post logout redirect URIs**: `http://localhost:3005/*`
   - **Web origins**: `http://localhost:3005`
5. **Save**, then start the stack again: `docker compose -f infra/docker-compose.yml --env-file .env up -d`.

Before the very first start you only need step 1. Do this after setup is finished, or — for a new port on `localhost` — before you open
the setup screen: setup itself needs no sign-in, but its last step sends you to the sign-in page.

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

The break-glass account is an Administrator through its Keycloak role `sonstellation-admin`, whatever the user list says — the list
cannot lock it out, and it cannot be changed there. That role is for this account alone: give nobody else that role in Keycloak.

## Upgrading an installation from before "Users and rights"

Until slice 4.9 everybody with an account in Keycloak got in, and the administrator was whoever held the Keycloak role
`sonstellation-admin`. Now the installation's own user list decides. When the migrations run (the worker's start), **nobody is locked
out**:

- everybody who used the app before (everybody with a Sonstellation account) is put on the list once, as **User**, already active.
  Sonstellation never stored their e-mail address, so the list first shows them as *address unknown*. Once the invitations client
  below exists and the worker runs, the worker reads each address from Keycloak (at its start, then every hour) and the list shows
  it. An entry whose Keycloak account no longer exists stays *address unknown*: remove it if nobody should have it;
- **wait for the addresses before you invite people who already had an account.** If you do invite the address of somebody who is
  still shown as *address unknown*, nothing breaks: the worker sees that it is the same person, removes the invitation again and
  shows the address on their own entry, which keeps its role; their account and password are not touched;
- the administrator that setup created is put on it as **Administrator** — found through setup's own record, for as long as the
  installation still holds that record. An installation whose record is gone, or that never ran setup, starts with Users only:
  sign in with the break-glass account (above) and give yourself the Administrator role under **Users and rights**;
- an administrator from before still holds the Keycloak role `sonstellation-admin`, which keeps counting as Administrator. Once your
  entry on the list says Administrator, remove that role from your own account in the Keycloak console (realm **sonstellation** →
  **Users** → you → **Role mapping**), so that only the list decides and the role is the break-glass account's alone.

Inviting people needs one client the existing Keycloak realm does not have yet (Keycloak imports the realm file only once). Add its
secret to `.env`, add the client, and start everything again:

```bash
pwsh -File infra/setup/new-env.ps1                   # adds the missing key SONSTELLATION_INVITATIONS_CLIENT_SECRET; keeps a copy of .env
docker compose -f infra/docker-compose.yml --env-file .env up -d --build
pwsh -File infra/setup/add-invitations-client.ps1    # or: bash infra/setup/add-invitations-client.sh
docker compose -f infra/docker-compose.yml --env-file .env up -d worker
```

(`bash infra/setup/new-env.sh` on Linux, macOS and Git Bash.) The script goes through Keycloak's own administrator from `.env`, prints
no secret and puts none on a command line; run it as often as you like. Without the client the app works, but an invitation's account
is not created: the entry stays *Invited* and **Users and rights** shows that the account could not be made.

## Existing development installations

An installation that already holds an imported catalogue is **adopted** as set up when the `ops` migrations run (`Ingest migrate` or the
worker's start): it never shows the setup screen, and the daily update check starts. The adoption is on the admin screen's change log.
Its Keycloak realm is not re-imported, so it has no `sonstellation-setup` client; the first-administrator job is never offered there.
A worker **container** on such an installation logs one warning at its start (`identity_refused`: Keycloak does not know the setup
client) — with no such client there is nothing to revoke, and the warning says so; a worker run from source without the secret
configured stays silent.

Compose now refuses to start Keycloak without `SONSTELLATION_SETUP_CLIENT_SECRET` and `SONSTELLATION_INVITATIONS_CLIENT_SECRET`. In a
**development checkout** (PostgreSQL, Keycloak and telemetry in Docker; API and web tier run from source) add just those keys:

```bash
pwsh -File infra/setup/new-env.ps1 -Developer    # Windows
bash infra/setup/new-env.sh --dev                # Linux, macOS, Git Bash
```

The developer switch keeps a copy of `.env`, adds those two keys and nothing else: no other key, no certificate, no
`SONSTELLATION_ENVIRONMENT`, no `COMPOSE_PROFILES` — the next `up` starts exactly the containers it started before. Without the switch,
`new-env` on an existing `.env` also adds the other missing keys and the key-ring certificate, but still never those two: an existing
installation becomes a self-hosted one (API, web tier and worker in containers, Production mode) only when you set
`SONSTELLATION_ENVIRONMENT=Production` and `COMPOSE_PROFILES=app,worker` in `.env` yourself.

**The user list in a development checkout.** After `Ingest migrate`, run `bash infra/keycloak/provision-dev-users.sh` (with `.env`
loaded: `set -a; . ./.env; set +a`). It creates the end-to-end accounts in Keycloak and puts them on the user list with their roles
through the developer command `Sonstellation.Ingest list-user <address> <role>` (refused outside Development) — `e2e-user` and
`e2e-leaver` as User, `e2e-data` as Data manager, `e2e-stranger` deliberately not at all, `e2e-admin` as the break-glass
administrator. Your own account: sign in as `e2e-admin` and invite yourself under **Users and rights**, or run `list-user` for it.
On a checkout whose database is older than the user list, those accounts were adopted without an address; the same script records
the address on their entries (the command says so: *address recorded on an entry that had none*), and a worker does it for every other
adopted account that Keycloak still has. The end-to-end journeys find people by address and run the same command first.
To invite from a development checkout, run `add-invitations-client` once (above) and start a worker
(`dotnet run --project backend/src/Sonstellation.Ingest -- worker` with `Keycloak__AdminUrl` and
`Keycloak__InvitationsClientSecret` set from `.env`).

From source, start the web tier with `npm run dev` or `npm start` (in `frontend/`), not with a bare `next dev`: those scripts tell the
web tier which address each request came from, which the per-visitor rate limit and the setup screen need.
