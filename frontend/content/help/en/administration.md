---
title: Administration
summary: For administrators — the first-run setup, the settings page (AI provider, models, daily limits, prices, write-only keys, change log, deleted accounts), the break-glass account, data updates, maintenance and jobs.
---

## Who it is for {#who}

The settings page is for people with the **administrator** role in the sign-in service (Keycloak). Others see *No access*. Exploring never
needs it. Open it with **Admin** in the account menu.

Every change is recorded in the [change log](#change-log) with who made it and when; key values are never shown.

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

The first time Sonstellation starts, every page leads to the setup screen. It downloads and imports the music data, lets you enter keys
for external services and creates your administrator account. When you press **Finish setup** the screen disappears for good.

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
| **Administrator** | Your e-mail address and a password of at least 12 characters. The worker creates the account in the sign-in service (Keycloak) and then gives up its own right to create accounts. The password waits for the worker encrypted, for at most an hour. |
| **Finish** | **Finish setup** works once MusicBrainz is imported and the administrator exists. The step shows what is needed first and, under *Continues in the background*, what still runs, each with its progress. Afterwards: **Sign in as administrator**. |

![The import step: one line per job with its progress, and the latest log lines](shot:setup-import)

**You can finish while Wikimedia and Discogs are still importing.** They, and the database maintenance that closes the import, go on
after **Finish setup**; nothing is cancelled. Until they are done:

- Sonstellation can be used, and every visitor sees a slim notice: *Still adding data: texts from Wikimedia and credits from Discogs.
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

The break-glass administrator is for the moment no administrator can sign in: the only administrator forgot the password, or the account
was removed. It is the account `e2e-admin@example.invalid` with the role *sonstellation-admin*; its password is `E2E_ADMIN_PASSWORD` in the
server's `.env` file, never in the app or the documentation.

A new installation does **not** have this account until you ask for it. On the computer that runs Sonstellation, in the repository folder:

- Windows: `pwsh -File infra/setup/break-glass.ps1`
- Linux and macOS: `bash infra/setup/break-glass.sh`

The script creates the account, or resets its password and role when it exists, through Keycloak's own administrator from `.env`. It needs
the stack to be running and prints no secret. Then:

1. Sign in to Sonstellation with `e2e-admin@example.invalid` and the password from `.env`.
2. Repair your own account in the Keycloak console (`http://localhost:8081`, sign in with `KEYCLOAK_ADMIN` and
   `KEYCLOAK_ADMIN_PASSWORD` from `.env`): **Users** → your account → **Credentials** for a new password, **Role mapping** for the role
   *sonstellation-admin*.
3. Switch the break-glass account off again: **Users** → `e2e-admin@example.invalid` → **Enabled** off.

The setup screen cannot be used for this: once setup is finished it is gone for good.

## Data updates {#data-updates}

![The Source data card: per source what is installed and what is published, the daily check and Update now](shot:admin-source-data)

Sonstellation is built from the public dumps of MusicBrainz (twice a week), Discogs (monthly) and texts fetched from Wikimedia. The
**Source data** card shows, per source, what is **Installed** and what is **Published**, with the download size.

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

After every import the worker maintains the database, and the **Database** card shows the result:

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
