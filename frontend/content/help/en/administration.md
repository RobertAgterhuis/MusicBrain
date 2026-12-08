---
title: Administration
summary: For administrators and data managers — users and rights (inviting people, roles, the rights matrix), the first-run setup, the settings page (AI provider, models, daily limits, prices, write-only keys, change log, deleted accounts), the break-glass account, data updates, maintenance and jobs.
---

## Who it is for {#who}

The administration pages are for people with the role **Administrator** or **Data manager** on this installation's own user list — see
[Users and rights](#users). The role comes from that list, not from the sign-in service. A data manager sees the **Source data** and
**Database** cards and nothing else; an administrator sees everything. A **User** has no administration pages. Exploring never needs
them. Open them with **Admin** in the account menu.

Every change is recorded in the [change log](#change-log) with who made it and when; key values are never shown.

## Users and rights {#users}

**Users and rights** lists everybody who may use this installation, with their **status** and **role**. Being able to sign in is not
enough: only somebody with an *active* entry on this list gets in. Everybody else sees the page
[No access](/help/account#no-access). Only an administrator can open this screen.

![Users and rights: the form to invite somebody, and the list with each person's status, role and sign-in account](shot:users-and-rights)

### Roles and what they may do {#rights-matrix}

The screen shows this table; it cannot be changed.

| | User | Data manager | Administrator |
|---|:-:|:-:|:-:|
| Use Sonstellation: explore, own maps, notes, links, AI key, own data | yes | yes | yes |
| Source data: check for new data, update now, see and cancel data jobs | – | yes | yes |
| Database: see the card, run maintenance now | – | yes | yes |
| Users and rights | – | – | yes |
| Settings and keys for external services | – | – | yes |
| Change log | – | – | yes |
| Deleted accounts | – | – | yes |

### Inviting somebody {#inviting}

1. Enter the person's **e-mail address** and choose a **role**, then invite.
2. The screen shows a **temporary password — once**. Copy it now: it is stored nowhere and cannot be shown again.
3. Give the person the address of your Sonstellation and the temporary password **yourself** — in person, by phone or through a
   channel you both trust. Sonstellation sends no e-mail.
4. The person signs in with their e-mail address and the temporary password. The sign-in service asks at once for a password of their
   own; only then are they in. Their entry changes from **Invited** to **Active**.

The worker creates the sign-in account, usually within seconds. Until then the entry says the account is being created. If the worker
was not running for more than an hour, the temporary password is thrown away and the entry says the account failed: ask for a **new
temporary password** and hand that one over. The same button helps when the password was lost before the person used it.

- *Already on the list*: that address has an entry; change its role instead.
- *An account with this address exists that this installation did not create* (`account_not_verified`): the sign-in service already has
  an account with that address whose address was never verified. Sonstellation leaves it alone. Remove the invitation and sort the
  account out in the sign-in service first.
- When the sign-in service already has a **verified** account with that address — somebody who was on the list before, for example —
  the invitation is linked to that account. Its password is not changed and no temporary password applies: the person signs in with
  the password they already have.
- An entry **without an address** is somebody who used Sonstellation before this screen existed. When the user list arrived, everybody
  who had an account was put on it once, as an active **User**, so nobody was locked out. Nothing was ever stored about them but the
  sign-in service's identifier. Where Sonstellation runs its own sign-in service (Keycloak), the worker looks the address up there
  shortly after it starts and every hour after, and the entry then shows it. An entry stays *address unknown* when the sign-in service
  no longer has that account or holds no address for it, when the worker is not running, or when the installation signs in through
  Microsoft Entra External ID. You can change the role, disable or remove such an entry like any other; somebody who signs in for the
  first time after that needs an invitation.
- If you invite the address of somebody who is on the list without an address, the invitation disappears again as soon as the worker
  sees that it is the same person: their own entry then shows the address, keeps the role and status it had, and their account and
  password are not touched. The temporary password shown for that invitation never works. Change the role on their own entry.

There is **no password reset** here for somebody who is already active. A person who forgot their password is helped in the sign-in
service's own console (Keycloak: **Users** → the account → **Credentials**).

### Changing a role, disabling, removing {#managing}

- **Role**: choose another role for an entry. It counts from the person's next action.
- **Disable**: the person keeps their entry, maps and notes but has no access and sees *No access*. **Enable** gives the access back.
  An invitation cannot be disabled — remove it.
- **Remove**: the entry is gone and the person has no access. Their sign-in account and their own maps and notes are **not** deleted;
  when you invite the same address again later, they find them again.

Two rules protect the installation, and the screen refuses what breaks them:

- **Nobody changes their own role or status.** Ask another administrator.
- **The last active administrator stays**: they cannot be removed, disabled or given another role, and cannot delete their own
  account. Make somebody else an administrator first. An administrator who was invited but never signed in does not count.

Every invitation, role change, disabling, enabling, removal, first sign-in and new temporary password is in the
[change log](#change-log) — also the accounts that were put on the list when it arrived, and the administrator that setup listed. The log names the entry by an id, never by the e-mail address, and never shows a password.

When no administrator can get in any more, the [break-glass account](#break-glass) is the way back.

## Signing in {#signing-in}

Without a session the settings page leads to the sign-in screen, like every page. After signing in, the page shows **Signed in as …** and a
**Sign out** button. When your session ends while you work, a save says *Your session has ended. Sign in again.*

## AI settings {#ai-settings}

![The settings screen: provider, models, the daily limits per user and the prices](shot:admin-settings)

**The installation has no AI key and no AI budget of its own.** Every user enters their own key under
[AI and your key](/help/ai#key) and sets their own monthly cap; a key is only ever used for the stories and questions of the person who
entered it — never for another user, for you, or for a background task. You choose which AI service those keys are for.

| Field | What it does |
|---|---|
| **Provider** | **Anthropic**, or **OpenAI-compatible** for Ollama, Azure OpenAI or another compatible service. |
| **Model for narration** | The model that tells the story of a route. |
| **Model for questions** | The model that turns a question into a query. |
| **Endpoint of the OpenAI-compatible service** | Only for that provider: an https address (http only on this machine). Every user's own key is sent to this address. |
| **Narrations per user per day** | The daily number of new stories per person. |
| **Questions per user per day** | The daily number of questions per person. |

**Changing the provider or the address makes every user's key unusable**: a key belongs to the service it was entered for (rule
`own-ai-key-v1`) and is never sent to another one. The save says so; each user then sees *Your key was entered for another AI service*
and must enter a key again. Tell your users before you change it.

There is no agreement to confirm here any more: each user's key falls under the terms of that user's own account at the AI service, and
their notes are sent only with their consent and their own key ([AI and your key](/help/ai#provider)).

The defaults are 50 stories and 20 questions per person per day. **Save settings** saves; *Nothing changed* means
the values were the same. When someone else saved in the meantime, the form shows their values: apply your change again.

## Prices {#prices}

**Prices (euro per million tokens)** lists each model with its **Input** and **Output** price. Each user's estimated cost and monthly cap are counted with
these prices, and **a model without a price is never called**. Two empty rows are there for new models; empty a row to remove it. At most 20
models, each once; prices from 0 to 1,000 with at most four decimals.

## Keys for external services {#keys}

Keys are stored encrypted and can **never be read back**. Each row shows **Set** or **Not set**, the last characters (*ends in …*) and who
set it when.

- Paste a key in **New key for …** and press **Save key**. Leaving the field empty keeps the stored key.
- **Remove key** deletes it.
- Services: Spotify, YouTube, Discogs and Last.fm, kept for later features: nothing uses these keys yet.
- There is **no AI key** here. A user who wants stories or questions enters their own key; you cannot enter one for them or for everyone.

Infrastructure secrets (database, sign-in service) are not entered here: they live in the server's environment.

## Change log {#change-log}

**Change log** lists every change with **When** (in UTC), **Who**, **What** and the **Change** from old to new value. Key changes show
*value not shown*; a handled deleted account shows *Sign-in account removed* without naming the person.

## Deleted accounts {#deleted-accounts}

When someone deletes their account, their data in Sonstellation is gone at once, but their sign-in in Keycloak stays: Sonstellation has no
rights in Keycloak. **Deleted accounts to remove in Keycloak** lists them by id and date.

1. In Keycloak open **Users** and search by the id shown.
2. Delete that user.
3. Back here, press **Removed in Keycloak**.

That also deletes an empty account the person may have started again in the meantime. *Nothing to do* means the list is empty.

## Setup {#setup}

The first time Sonstellation starts, every page leads to the setup screen. It downloads and imports the music data, explains
how AI keys work (there is none to enter) and creates your administrator account. When you press **Finish setup** the screen disappears for good.

![The setup screen: seven steps, from the welcome to Finish](shot:setup-welcome)

**Commands in this guide.** `docker compose …` stands everywhere for `docker compose -f infra/docker-compose.yml --env-file .env …`,
run in the repository folder; without those two options Docker does not find the installation.

**Only on the computer that runs Sonstellation.** Open `http://localhost:3000` there, directly in a browser. The setup screen shows
itself only while the web address is published on this computer alone (`SONSTELLATION_BIND_ADDRESS=127.0.0.1` in `.env`, the default),
no reverse proxy is declared (`SONSTELLATION_TRUSTED_PROXY_HOPS=0`), and the request comes straight from your browser under the name
`localhost`. Why: until an administrator exists, whoever reaches the screen could make themselves one, and behind Docker, a proxy or a
tunnel every visitor looks the same as you. So:

- from another computer you see *Setup is in progress* and nothing else;
- with any other bind address you see *Setup opens only on this computer* — on every computer, yours included. Set the address back to
  `127.0.0.1`, run `docker compose up -d` again and finish setup first;
- with a reverse proxy declared you see *Setup is closed behind a reverse proxy*; set `SONSTELLATION_TRUSTED_PROXY_HOPS=0` until setup
  is finished;
- through a proxy, a tunnel or a CDN you see *Setup does not open through a proxy or tunnel*, also when it runs on this very computer;
- under another name than `localhost` (your public host name, the computer's name) you see *Open setup at localhost*;
- finish setup **before** you put a proxy or tunnel in front or change the bind address.

Two things setup cannot see, so keep the time it is open short: a proxy or tunnel on this computer that adds no forwarding header at
all and presents itself as `localhost`, and other programs or accounts on this computer — they reach `localhost:3000` just as your
browser does. Set Sonstellation up on a computer you control, and start a tunnel only afterwards.

While the server is starting, updating its database or not running, every page says *Sonstellation is starting* and tries again by
itself.

The steps:

| Step | What happens |
|---|---|
| **Welcome** | What setup will do. |
| **Disk space** | The worker measures how large the newest releases of the sources are and how much room is free. **Measure again** repeats it. |
| **Sources** | Choose what to import. MusicBrainz is required. Wikimedia (influences, short descriptions) asks for your contact: an e-mail address or an https address, which Wikimedia requires in every request. Discogs adds credits. Under the list you read how much room the selection needs and whether it fits. |
| **Import** | The worker downloads and imports the sources one after the other, then tidies the database. You see each job with its progress, speed and the time left, and the latest log lines. On the full databases this takes hours; you can close the page, and go on with the next steps meanwhile. |
| **AI keys** | Nothing to fill in: the installation keeps no AI key. The step explains that every user enters their own key after signing in, and that without one a user gets no new route story and no plain-language question; everything else works. |
| **Administrator** | Your e-mail address and a password of at least 12 characters. The worker creates the account in the sign-in service (Keycloak), puts you on the [user list](#users) as Administrator, and then gives up setup's own right to create accounts. The password waits for the worker encrypted, for at most an hour. |
| **Finish** | **Finish setup** works once MusicBrainz is imported and the administrator exists. The step shows what is needed first and, under *Continues in the background*, what still runs, each with its progress. Afterwards: **Sign in as administrator**. |

![The import step: one line per job with its progress, and the latest log lines](shot:setup-import)

**You can finish while Wikimedia and Discogs are still importing.** They, and the database maintenance that closes the import, go on
after **Finish setup**; nothing is cancelled. Until they are done:

- Sonstellation can be used, and everyone who is signed in sees a slim notice: *Still adding data: texts from Wikimedia and credits from Discogs.
  You can explore already; artist pages and routes get richer when it is done.* It names what is being added and nothing else, goes away
  by itself when the imports end, and can be closed for the browser session. As an administrator you also get the link **See the progress**.
- The progress is on the [Source data](#data-updates) card, with the same steps and bars as the setup screen. The setup screen itself is gone.
- **Update now** and the daily check for new data wait until the import has ended.
- Artists have no biography or influences yet (Wikimedia) and no credits (Discogs), so some routes are longer or missing. The **About**
  tab says *the texts from Wikimedia are still being added* instead of *no biography is available*.

If one of them fails afterwards, the notice disappears and the **Source data** card shows the failed job and why; **Update now** starts
it again. A MusicBrainz download or import that waits, runs or failed always keeps setup open: without the catalogue there is nothing to
explore.

When a step fails the screen says why and what to do. The usual ones:

- *Not enough room*: free disk space, then **Measure again**. On Docker Desktop the numbers are those of Docker's own virtual disk:
  under **Settings → Resources → Advanced** (the tab is named *Resources* or *VM resources*) raise **Disk usage limit** and keep it
  below the free space of the drive that holds the disk image (macOS, Linux, and Windows with Hyper-V). With the WSL 2 backend, the
  default on Windows, there is no limit to raise: the virtual disk grows as it fills, so the drive that holds it needs the room.
- *The import stopped: the source could not be reached*: check the internet connection, then **Choose sources and try again**; files that
  were already downloaded and checked are not fetched again.
- *An account with this e-mail address exists already*: choose another e-mail address; setup never takes over an account it did not make.
- *The request waited more than an hour for the worker*: the worker was not running, so the password was thrown away. Check the worker
  (`docker compose ps`), then enter the account again.
- *The sign-in service could not be reached*: Keycloak was down or slow. Once the account exists it is never asked for again: pressing
  **Create the account** again after such a failure finishes the step without making a second account.

Setup, the request for the first administrator and its end are in the [change log](#change-log), under the name *setup*; the
administrator's address is not. After **Finish setup** the worker checks, at every start, that the setup's own access to Keycloak is
gone; should that fail, the worker's log says so and names what to remove by hand (the *realm-management* roles of the client
`sonstellation-setup`).

An installation that already held imported data before this screen existed counts as set up: it never shows the screen, and the change
log says *Existing installation adopted*. Sources you left out can be added later under [Data updates](#data-updates).

## The break-glass account {#break-glass}

The break-glass administrator is for the moment no administrator can get in: the only administrator forgot the password, the account
was removed, or an installation from before the [user list](#users) has nobody with the role Administrator yet. It is the account
`e2e-admin@example.invalid` with the role *sonstellation-admin* in the sign-in service — the one account whose rights do not come from
the user list: it counts as Administrator whatever the list says. Its password is `E2E_ADMIN_PASSWORD` in the server's `.env` file,
never in the app or the documentation.

A new installation does **not** have this account until you ask for it. On the computer that runs Sonstellation, in the repository folder:

- Windows: `pwsh -File infra/setup/break-glass.ps1`
- Linux and macOS: `bash infra/setup/break-glass.sh`

The script creates the account, or resets its password and role when it exists, through Keycloak's own administrator from `.env`. It needs
the stack to be running and prints no secret. Then:

1. Sign in to Sonstellation with `e2e-admin@example.invalid` and the password from `.env`.
2. Open [Users and rights](#users) and give the right person the role **Administrator**, or invite a new administrator. Do not give
   anybody the role *sonstellation-admin* in Keycloak: that one is for this account alone.
3. A forgotten password is repaired in the Keycloak console (`http://localhost:8081`, sign in with `KEYCLOAK_ADMIN` and
   `KEYCLOAK_ADMIN_PASSWORD` from `.env`): **Users** → the account → **Credentials**.
4. Check that the new administrator can sign in and open **Users and rights**. Then switch the break-glass account off again:
   **Users** → `e2e-admin@example.invalid` → **Enabled** off.

The setup screen cannot be used for this: once setup is finished it is gone for good.

## Data updates {#data-updates}

![The Source data card: per source what is installed and what is published, the daily check and Update now](shot:admin-source-data)

For administrators and data managers. Sonstellation is built from the public dumps of MusicBrainz (twice a week), Discogs (monthly)
and texts fetched from Wikimedia. The **Source data** card shows, per source, what is **Installed** and what is **Published**, with the download size.

- **New data available** — a newer release is published (for Wikimedia: the texts were fetched more than 30 days ago).
- **Up to date**, **Not installed**, **Not checked yet** — as it says.
- *The last check failed (…)* — the source could not be reached (`source_unavailable`) or its answer could not be read (`check_failed`);
  the newest release seen before stays on the card. The other sources are still checked.

**The daily check.** Once a day the worker asks every source for its newest release (the first time right after setup). It downloads
nothing. **Check now** asks at once; the card shows the **Last check** and roughly when the **next check** is.
*Next check as soon as the worker runs* means a check is due and the worker has not got to it: see that the worker is running.

**Updating.** Tick the sources to update; by default those with new data. The card says how much is downloaded and how much free disk the
update needs, against what the worker measured. **Update now…** asks for confirmation with the download size and how long the same update
took last time. Then the worker downloads, imports and runs [maintenance](#maintenance); the steps and their progress show on the card.

- Sonstellation **stays usable** during an update: the import replaces the data in place, and visitors see the old data until it is done.
- Only one job chain runs at a time: the buttons wait while one runs.
- *Not enough room* — free disk on the drive shown, then try again.

**When an import is refused.** An import that would remove more than 5 % of the artists or connections at once stops (*delete guard*), and
nothing changes. Check the release (a broken or truncated dump is the usual cause). Only after such a refusal the card offers **Allow this
import to remove more than the delete guard permits**, naming the release that was refused; ticking it is recorded in the change log.
The permission counts **for that release only**: when a newer release has been published since, the update downloads that one, the guard
judges it afresh, and a refusal of the new release can be approved in turn.

**Free disk under Docker Desktop.** On Windows and macOS, Docker Desktop keeps its data in a virtual disk. The free space the card shows is
that disk's, not the drive it lives on: check that drive too. When the worker has not reported for a few minutes, the card says so: start
the worker (`docker compose up -d worker`).

## Maintenance {#maintenance}

![The Database card: the size, the free disk space and the last maintenance run](shot:admin-database)

For administrators and data managers. After every import the worker maintains the database, and the **Database** card shows the
result:

- **Vacuum and analyse** every catalogue table, so the database knows the new data and reuses the space of removed rows.
- **Rebuild** an index that has grown at least 30 % larger than it needs and by at least 67 MB (64 MiB), without blocking visitors. Before each
  rebuild the worker checks the free space on the database's disk: twice the index, the write-ahead log's maximum size and a reserve
  (5 % of the disk, at least 2.1 GB, which is 2 GiB) must be free; without room it skips the index and says so. A full database disk stops the database,
  so the worker never guesses: when it does not know the database's disk (`Worker__DatabaseDiskPath` is not set) it rebuilds nothing
  and the card says *No index was rebuilt*.
- **Clean up** what an interrupted rebuild left behind, at the start of every run and right after a rebuild that failed.

**Warnings on the card.** *… is a valid index named like the copy of an interrupted rebuild* — maintenance left it alone and never
rebuilds it; look at it by hand (a database administrator's job). *… could not be rebuilt* — the old index is still in use and nothing is
lost; the worker's log has the reason.

Personal data (maps, notes, accounts) and the settings are never touched by maintenance.

**Run maintenance now** starts it at once (it waits while another job chain runs). It takes minutes on the full data; Sonstellation stays
usable. The card shows the database size, the free disk and the last run with what it did.

## When a job is stuck {#jobs}

Each job says in words what it is doing. A download job shows *downloading*, *checking* or *unpacking* with a bar that starts again
for each; an import shows a bar while it reads the downloaded files. The later import steps (*Matching artists and connections*,
*Writing the changes*, *Updating the database statistics*, *Finishing*) and some maintenance steps are single database operations: they
cannot show a percentage, so you see a moving band and *no percentage for this step*. That is normal; on the full data such a step takes
minutes.

The Wikimedia download is slow by design — one request at a time, with a pause, as Wikimedia asks. It shows three steps: *Asking
Wikidata who influenced whom* (one query, a moving band), *Looking up the Wikipedia pages of the artists* and *Fetching the texts from
Wikipedia*; the last two have a bar that counts artists and pages (*7,508 of 15,016 pages*). The texts take about half an hour.

A job that stops making progress for a long time — the bar or the amount read does not move, or a step without a percentage stays far
longer than the durations in the installation guide — usually means the worker hangs. Restart it: `docker compose restart worker`. Its jobs are released and the worker continues each one from its last finished step;
nothing is lost or done twice.
