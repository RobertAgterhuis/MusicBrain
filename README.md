# Sonstellation

[![CI](https://github.com/RobertAgterhuis/sonstellation/actions/workflows/ci.yml/badge.svg)](https://github.com/RobertAgterhuis/sonstellation/actions/workflows/ci.yml)
[![Licence: AGPL-3.0-only](https://img.shields.io/badge/licence-AGPL--3.0--only-blue)](LICENSE)

**Every artist is a star. Every connection is a story.**

Sonstellation is a visual, explorable map of the music world. Type an artist and its members, side projects, collaborations and
credits light up around it as stars on a night sky. Click one to travel on, find the route between any two artists, scrub through
time, and keep your journeys as maps with your own notes — which go to Obsidian if you like. Every fact carries its source; the AI
only explains, it never adds facts.

![An artist page: the sky on the left, the panel with About, Facts and more on the right](frontend/public/help/en/artist.png)

![The route between two artists, every step with its source](frontend/public/help/en/path.png)

**Website:** <https://robertagterhuis.github.io/sonstellation/> — the guides, the installation manual, the architecture and the API,
in English and (for the user guides) Dutch. *Nederlands:* <https://robertagterhuis.github.io/sonstellation/nl/>.

## Who it is for

- **People who love music and its family trees.** You use an installation that someone runs: yourself, or somebody who invites you.
  Sonstellation is used signed in, and accounts are by invitation; there is no public service to sign up for. The AI features (the
  story of a route, questions in plain language) work with your own key for an AI provider. Start at
  [Use it](https://robertagterhuis.github.io/sonstellation/use/).
- **People who want to run it.** One computer with Docker is enough: [docs/install.md](docs/install.md).
- **Developers.** Read on, then [CONTRIBUTING.md](CONTRIBUTING.md).

Sonstellation is **non-commercial**: part of the music data may only be used non-commercially (see [Licences](#licences)).

## Status

Not released yet. Everything that is built is in the [release notes](release.md) ([Nederlands](release.nl.md)); there are no numbered
releases or version tags so far.

- **Built:** the sky with lenses, filters and time; routes with sourced steps and AI-told stories; questions in plain language;
  accounts, trails, maps, notes, personal links, tags; Obsidian export and re-import; data download and account deletion; in-app help
  in English and Dutch; the self-hosted installation with a first-run setup screen, data updates and database maintenance.
- **Being built:** three roles (Administrator, Data manager, User) with invitations sent from the app.
- **Prepared, not deployed:** hosting in Azure on a small budget. There is no hosted Sonstellation.

## Run it (self-hosted)

```bash
pwsh -File infra/setup/new-env.ps1        # Windows — or: bash infra/setup/new-env.sh
docker compose -f infra/docker-compose.yml --env-file .env up -d --wait
```

Then open <http://localhost:3000> on the same computer: a setup screen downloads and imports the music data (about 100 GB of disk for
all three sources, one to two hours, mostly unattended) and creates your administrator account. **Read [docs/install.md](docs/install.md)
first** — prerequisites, the Docker Desktop disk setting, ports, running it next to a development stack, stop and restart, opening it
to your network, break-glass.

## Architecture in a paragraph

A Next.js web tier renders the pages and holds the sign-in session; the browser draws the sky with three.js and talks only to that
web tier. Behind it an ASP.NET Core API on .NET 11 applies every rule and is the only thing that touches
PostgreSQL 19; it is a modular monolith with hexagonal modules, where the rules are pure code with a name and a version
(`path-rule-v2`, `time-filter-v1` …), so the same question on the same data gives the same answer. A worker imports the open data
(MusicBrainz, Wikidata and Wikipedia, Discogs) through a job queue in the database. Keycloak signs people in; personal data sits behind
forced row-level security. AI calls go through an adapter (Anthropic, or anything OpenAI-compatible) and every sentence of a story must
name the sourced steps it rests on. More: the [Architecture guide](frontend/content/help/en/architecture.md), the
[decision records](docs/adr/README.md) and the [domain model](docs/domain-model.md).

| Path | What |
|---|---|
| `backend/` | The API, the worker and their tests (`Sonstellation.slnx`), .NET 11 |
| `frontend/` | The Next.js app, English and Dutch; the help guides in `frontend/content/help` |
| `packages/design-tokens` | Design tokens (W3C DTCG) → CSS, Tailwind theme, TypeScript |
| `packages/api-client` | TypeScript client generated from `contracts/openapi.json` |
| `contracts/` | The OpenAPI contract (generated from the endpoints, committed) and the query and narration schemas |
| `infra/` | Docker Compose, Keycloak realm, setup scripts, OpenTelemetry collector, Bicep skeleton |
| `quality/` | Criticality tiers and the coverage gate |
| `evals/` | AI evaluation scenarios with recorded model outputs |
| `site/` | The generator of the website (GitHub Pages), built from the files above |
| `tools/` | Repository tools (third-party notices) |
| `docs/` | Product brief, decision records, domain model, design, risks, backlog, terminology, install guide |

## Quality gates

Every pull request runs the CI workflow (`.github/workflows/ci.yml`): build with warnings as errors, formatting, unit, architecture and
integration tests (PostgreSQL in Testcontainers), **coverage per criticality tier** (`quality/tiers.json`: Critical code 100 % line and
branch plus mutation testing), AI evaluations on recorded outputs, contract drift and breaking-change checks on the OpenAPI document,
lint, type check, CodeQL, dependency review, container scans (Trivy) and secret scanning (gitleaks). End-to-end journeys with
accessibility checks (Playwright and axe) run locally on the full music data, not in CI. SonarQube and Sigrid are wired in and skip
until their tokens exist. Details: [quality gates](https://robertagterhuis.github.io/sonstellation/build/quality/) and
[CONTRIBUTING.md](CONTRIBUTING.md).

## Developing

<!-- Developer notes of the lanes land under this heading; keep each topic under its own ### heading. -->

### Prerequisites

.NET SDK 11.0.100 (`global.json`), Node 26 (`.nvmrc`), Docker.

### Local start

```bash
cp .env.example .env          # fill in locally; never commit (ADR 0009)
bash infra/setup/new-env.sh --dev   # or: pwsh -File infra/setup/new-env.ps1 -Developer — adds the one secret Compose needs, nothing else
docker compose -f infra/docker-compose.yml --env-file .env up -d   # PostgreSQL 19, Keycloak, OTel collector, Grafana (localhost:3001)
dotnet build backend/Sonstellation.slnx                             # also writes contracts/openapi.json
npm ci && npm run generate:api && npm run dev -w @sonstellation/frontend
```

Without `COMPOSE_PROFILES` in `.env` Compose starts only those four services; the API, the web tier and the worker run from source.
`npm run dev` (and `npm start`) start Next.js through `frontend/scripts/next-with-peer.cjs`, which tells the web tier the address each
request came from — a bare `next dev` cannot, and then the first-run setup screen stays closed and the rate limit is shared.

### Signed-in end-to-end journeys

For the end-to-end journeys run `bash infra/keycloak/provision-dev-users.sh` once (with `.env` loaded: `set -a; . ./.env; set +a`).
It is for a developer's realm only: it lets the web client redirect to the Playwright server (`http://localhost:3100`) and creates the
`e2e-*` users. The realm file itself, which every installation imports, allows only the installation's own address. The script adds
what is missing and changes nothing on a second run.

### End-to-end tests (Playwright + axe)

The whole app is behind sign-in (D-58), so the suite runs **signed in** and needs the local Keycloak with those users:

```bash
set -a; . ./.env; set +a                              # AUTH_* and E2E_* (never printed by the suite)
export SONSTELLATION_API_URL=http://127.0.0.1:8080    # .env sets it empty, which would beat the default
cd frontend && npm run build && npx playwright test   # 6 workers; starts `next start` on http://localhost:3100
```

- A spec imports `test` from `e2e/fixtures.ts` and starts as `e2e-user`. `test.use({ role: "admin" | "leaver" | "anonymous" })` chooses
  another account, or none — for the journeys about the wall, the sign-in screen, the help and shared maps (`e2e/wall.spec.ts`).
- Each Playwright worker signs in once per role through the real Keycloak login page and keeps the session in `frontend/e2e/.auth/`
  (git-ignored session cookies; emptied at the start of every run). One sign-in for the whole run would not last: the realm rotates
  refresh tokens, so parallel workers cannot share a session.
- `browser.newContext()` inside a journey takes over that session. A visitor who must not be signed in is opened with
  `browser.newContext({ storageState: ANONYMOUS })`.
- The suite talks to `http://localhost:<port>`, never `127.0.0.1`: the session cookie and Keycloak's redirect addresses are bound to
  that name. `E2E_PORT` moves the port; the realm must then allow that address (the script above adds only port 3100).
- Without Keycloak or the `AUTH_*` / `E2E_*` values every journey that needs a session is skipped, with the missing names (D-34: the
  CI job stays a notice). The anonymous journeys still run.
- By hand, on a throwaway realm with a 70-second access token: `WALL_SHORT_TOKENS=1 npx playwright test wall -g "refresh is refused"`
  proves that an expired session whose refresh fails is no session.

### Data worker (downloads and imports, ADR 0018)

```bash
docker compose -f infra/docker-compose.yml --env-file .env --profile worker up -d worker
```

The worker checks free disk space before every download and import (rule `disk-check-v2`). Under **Docker Desktop** (Windows, macOS)
every volume lives on Docker's own virtual disk. That disk reports its own free space, not the host drive's, and it only grows. So:

- macOS, Linux, Windows with Hyper-V: set Docker Desktop → Settings → Resources → Advanced → **Disk usage limit** below the free space
  of the host drive that holds the disk image; with the WSL 2 backend there is no such limit and the virtual disk grows as it fills;
- keep the disk image on a drive with room (the full MusicBrainz and Discogs data need about 100 GB);
- never run two large imports back to back without checking the host drive: a full Docker disk takes PostgreSQL and Docker down.

If a job seems stuck (no progress, no new log lines), restart the worker: `docker compose -f infra/docker-compose.yml restart worker`.
The job continues from its last finished step.

### Checks (same as CI)

```bash
dotnet test backend/Sonstellation.slnx
npm run format:check && npm run lint && npm run typecheck && npm test && npm run build
```

### The website

```bash
cd site && npm ci && npm run build && npm run serve    # http://127.0.0.1:43117/sonstellation/
```

The site is generated from the help guides, the release notes, `docs/` and the API contract; see [site/README.md](site/README.md).
After changing a dependency, run `node tools/third-party-notices.mjs` to refresh [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

## Licences

- **The code** is free software under the GNU Affero General Public License, **version 3 only** (`AGPL-3.0-only`): [LICENSE](LICENSE).
  Copyright (C) 2026 the Sonstellation contributors. If you change Sonstellation and let others use your version over a network, the
  licence asks you to offer them your source.
- **The music data is not ours.** It comes from MusicBrainz (core data CC0; genres and tags CC BY-NC-SA 3.0), Wikidata (CC0),
  Wikipedia (text CC BY-SA 4.0) and the Discogs data dumps (CC0), and keeps those licences. The non-commercial posture follows from
  the data, not from the code licence.
- **Third-party software:** [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

The whole picture, with sources: [NOTICE.md](NOTICE.md).

## Community

[Contributing](CONTRIBUTING.md) · [Code of Conduct](CODE_OF_CONDUCT.md) · [Security](SECURITY.md) · [Support](SUPPORT.md)
