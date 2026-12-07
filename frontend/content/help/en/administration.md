---
title: Administration
summary: The settings page for administrators — AI provider, models, budget and limits, prices, write-only keys, the change log and deleted accounts — and the break-glass account.
---

## Who it is for {#who}

The settings page is for people with the **administrator** role in the sign-in service (Keycloak). Others see *No access*. Exploring never
needs it. Open it with **Admin** in the account menu.

Every change is recorded in the [change log](#change-log) with who made it and when; key values are never shown.

## Signing in {#signing-in}

Signed out, the settings page shows **Sign in to manage Sonstellation**. After signing in, the page shows **Signed in as …** and a
**Sign out** button. When your session ends while you work, a save says *Your session has ended. Sign in again.*

## AI settings {#ai-settings}

| Field | What it does |
|---|---|
| **Provider** | **Anthropic**, or **OpenAI-compatible** for Ollama, Azure OpenAI or another compatible service. |
| **Model for narration** | The model that tells the story of a route. |
| **Model for questions** | The model that turns a question into a query. |
| **Endpoint of the OpenAI-compatible service** | Only for that provider: an https address (http only on this machine). Changing it removes the stored key for that service. |
| **Monthly AI budget (€)** | The cap for all AI calls in a month; when it is reached, stories and questions pause. |
| **Narrations per user per day** | The daily number of stories per person. |
| **Questions per user per day** | The daily number of questions per person. |
| **A data processing agreement with this provider is confirmed** | Required before any listener's notes or link labels may be sent; see [AI and your notes](/help/ai#provider). Changing the provider or its address clears it. |

The defaults are a budget of €25 a month, 50 stories and 20 questions per person per day. **Save settings** saves; *Nothing changed* means
the values were the same. When someone else saved in the meantime, the form shows their values: apply your change again.

## Prices {#prices}

**Prices (euro per million tokens)** lists each model with its **Input** and **Output** price. The monthly budget is counted with these
prices, and **a model without a price is never called**. Two empty rows are there for new models; empty a row to remove it. At most 20
models, each once; prices from 0 to 1,000 with at most four decimals.

## Keys for external services {#keys}

Keys are stored encrypted and can **never be read back**. Each row shows **Set** or **Not set**, the last characters (*ends in …*) and who
set it when.

- Paste a key in **New key for …** and press **Save key**. Leaving the field empty keeps the stored key.
- **Remove key** deletes it.
- Services: Anthropic, the OpenAI-compatible service, Spotify, YouTube, Discogs and Last.fm (the last ones for later features).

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

## The break-glass account {#break-glass}

The account `e2e-admin` is the break-glass administrator: it exists for tests and for the moment no other administrator can sign in. Its
password is only in the server's `.env` file, never in the app or the documentation. Use it to sign in when needed, then fix the regular
administrator accounts in Keycloak.

## Setup {#setup}

> **Coming in this version.** The first-run setup screen — downloading and importing the full databases with visible progress, the keys
> for external services and the first administrator account — is being built. Its guide follows here.

## Data updates {#data-updates}

Sonstellation is built from the public dumps of MusicBrainz (twice a week), Discogs (monthly) and texts fetched from Wikimedia. The
**Source data** card shows, per source, what is **Installed** and what is **Published**, with the download size.

- **New data available** — a newer release is published (for Wikimedia: the texts were fetched more than 30 days ago).
- **Up to date**, **Not installed**, **Not checked yet** — as it says.
- *The last check failed (…)* — the source could not be reached (`source_unavailable`) or its answer could not be read (`check_failed`);
  the newest release seen before stays on the card. The other sources are still checked.

**The daily check.** Once a day the worker asks every source for its newest release (the first time right after setup). It downloads
nothing. **Check now** asks at once; the card shows the **Last check** and roughly when the **next check** is.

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
the worker (`docker compose --profile worker up -d worker`).

## Maintenance {#maintenance}

After every import the worker maintains the database, and the **Database** card shows the result:

- **Vacuum and analyse** every catalogue table, so the database knows the new data and reuses the space of removed rows.
- **Rebuild** an index that has grown at least 30 % larger than it needs and by at least 64 MB, without blocking visitors. Before each
  rebuild the worker checks the free space on the database's disk: twice the index, the write-ahead log's maximum size and a reserve
  (5 % of the disk, at least 2 GB) must be free; without room it skips the index and says so. A full database disk stops the database,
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

A job that stops making progress for a long time — the step and the progress bar on the card do not change — usually means the worker
hangs. Restart it: `docker compose restart worker`. Its jobs are released and the worker continues each one from its last finished step;
nothing is lost or done twice.
