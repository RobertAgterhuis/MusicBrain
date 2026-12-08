---
title: Architecture
summary: How Sonstellation is built — what it does, where its data comes from and goes, the parts it runs on, its databases, and how it keeps data safe and stories true.
---

## Overview {#overview}

Sonstellation is a web application in two tiers on one database: a web server in Next.js that renders the pages and holds the sign-in
session, and an API in .NET that applies every rule and talks to PostgreSQL. A separate ingest process imports the open music data. Signing
in goes through Keycloak; AI calls go to a provider the administrator chooses. Everything runs locally in Docker Compose.

## Functional overview {#functional}

{{diagram:functional}}

Everything is behind sign-in: signed-in users explore, find routes, hear stories, ask questions and add their own layer; administrators
manage the AI settings, keys and deleted accounts. Only this help and a map shared by link open without an account.

## Data path {#data-path}

{{diagram:data-path}}

- **Sources**: MusicBrainz and Discogs publish full dumps (CC0); Wikidata and Wikipedia add influences, links and introductions.
- **Ingest**: each import of one source version is an **import run**. It applies the licence policy (what may be shown where), resolves
  Discogs artists only through MusicBrainz's own links, and derives connections such as shared side projects. Running it twice on the same
  data changes nothing.
- **Catalogue**: the result is the catalogue in PostgreSQL, with a **data version** that names the import runs it was built from.
- **API and web**: every answer names its data version; the web server renders the pages and your browser draws the sky.

## Technical overview {#technical}

{{diagram:technical}}

| Part | Technology | Role |
|---|---|---|
| web | Next.js 16 on Node 26, TypeScript | Pages (rendered on the server), the backend-for-frontend routes, the sign-in session, the three.js sky in the browser. |
| api | ASP.NET Core on .NET 11 | Every endpoint, the rules, budgets and policies; OpenAPI contract generated from the code. |
| ingest | .NET | Imports and derives the catalogue; becomes a worker with a job queue for setup and updates. |
| PostgreSQL 19 | Database | The catalogue, stories, personal data and administration, each in its own schema. |
| Keycloak | Sign-in (OpenID Connect) | Accounts and passwords. Who may do what is decided by Sonstellation's own user list, not here. |
| OpenTelemetry, Grafana | Observability | Traces, metrics and logs of web and API. |

## Modules {#modules}

The API is a modular monolith in layers: **Domain** holds the rules as pure code (each with its rule id and tests), **Application** combines
them into use cases behind ports, **Infrastructure** implements the ports (PostgreSQL, AI providers, encryption), and **Api** exposes the
endpoints. Architecture tests stop a layer from reaching around another, and keep the personal and catalogue adapters apart.

## Databases {#databases}

| Schema | Holds |
|---|---|
| `catalog` | Artists, connections, releases, sources and licences, import runs and data versions. |
| `narration` | Stories told before, keyed by route and data version, so they come back instantly. |
| `personal` | Accounts, trails, maps, notes and their history, personal links, tags, favourites and AI consent. |
| `admin` | Settings, encrypted keys, the change log, AI usage and the queue of deleted accounts. |

## Security {#security}

- **Your data stays yours**: the `personal` schema uses forced row-level security. The API reaches it only inside a unit of work that names
  the signed-in owner and switches to a role that cannot bypass those rules (`owner-access-v1`). A share link opens one map read-only.
- **Sign-in**: the web server keeps the session in an encrypted cookie; the API accepts only tokens from the sign-in service and, for
  every request, looks the caller up on the installation's own user list: no active entry, no access, and each function needs a right
  of the caller's role ([Users and rights](/help/administration#rights-matrix)). The API has no rights in the sign-in service; the
  worker creates the accounts of invited people.
- **Write-only secrets**: keys entered on the settings page are encrypted and never returned; infrastructure secrets live in the server's
  environment, never in the code or the database.
- **Safe pages**: a strict content security policy, links to other websites in their own tab without access to this page, rate limits per
  visitor, and checked addresses for every external link and AI endpoint.

## How AI stays grounded {#ai-grounding}

- The model receives only an allow-listed bundle of sourced facts; for questions, only the question.
- A story's every part must name its evidence; a part that names no real step, or holds links, markup or unsupported years, is dropped.
- A question becomes a query checked against a fixed schema and rules before it runs; the answer comes from the catalogue.
- Every model call runs on the asker's own key: the key is read inside that user's own database session, where no other user's row is
  visible, and it is decrypted with a purpose bound to that user. There is no key of the installation to fall back on.
- A ledger reserves the cost before every call and settles it after, so each user's monthly cap and the daily limits hold even under load.
- Personal notes reach a prompt only with consent and the user's own key; see [AI and your key](/help/ai#consent).

## Same question, same answer {#determinism}

Sonstellation's outcomes follow named, versioned **rules** — such as `path-rule-v2`, `time-filter-v1`, `surprise-v1` — that decide the same
way every time. Together with the **data version** this means: the same question on the same data gives the same answer, the same sky layout
and the same route, so a shared link shows what you saw. When a rule changes, its version number changes too.
