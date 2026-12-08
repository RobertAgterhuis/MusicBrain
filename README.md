# Sonstellation

A visual, explorable map of the music world: every artist is a star, every connection is a story. Non-commercial (D-01).

**Status: Phase 0 (foundations).** No product features yet — see `docs/PRODUCT_BRIEF.md`, the decisions in `CLAUDE.md` and the ADRs in `docs/adr/`.

## Layout (ADR 0013)

| Path | What |
|---|---|
| `backend/` | .NET 10 modular monolith (`Sonstellation.slnx`), hexagonal (ADR 0001) |
| `frontend/` | Next.js app, `en` + `nl` (ADR 0005, 0012) |
| `packages/design-tokens` | DTCG tokens → CSS / Tailwind / TS (ADR 0006) |
| `packages/api-client` | TS client generated from `contracts/openapi.json` (ADR 0010) |
| `contracts/` | OpenAPI (generated), query and narration JSON Schemas |
| `infra/` | Docker Compose, Keycloak realm, OTel collector, Bicep skeleton |
| `quality/` | Criticality tiers and the coverage gate |
| `evals/` | AI eval scenarios (Phase 2) |
| `docs/` | Brief, ADRs, domain model, design, risks, backlog, terminology |

## Install with Docker (self-hosted)

To run Sonstellation rather than develop it: **[docs/install.md](docs/install.md)** — prerequisites, the Docker Desktop disk cap, ports
(and how to run it **next to a development stack** on the same computer without taking that stack over), `infra/setup/new-env`, `docker compose up`, what the first-run setup does and how long it takes, stop and restart, break-glass.

## Prerequisites

.NET SDK 11.0.100 (`global.json`), Node 26 (`.nvmrc`), Docker.

## Local start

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

## Data worker (downloads and imports, ADR 0018)

```bash
docker compose -f infra/docker-compose.yml --env-file .env --profile worker up -d worker
```

The worker checks free disk space before every download and import (rule `disk-check-v2`). Under **Docker Desktop** (Windows, macOS)
every volume lives on Docker's own virtual disk. That disk reports its own free space, not the host drive's, and it only grows. So:

- macOS, Linux, Windows with Hyper-V: set Docker Desktop → Settings → Resources → Advanced → **Disk usage limit** below the free space
  of the host drive that holds the disk image; with the WSL 2 backend there is no such limit and the virtual disk grows as it fills;
- keep the disk image on a drive with room (the full MusicBrainz and Discogs data need about 100 GB, D-11);
- never run two large imports back to back without checking the host drive (CLAUDE.md working note 27: a full Docker disk took
  PostgreSQL and Docker down).

If a job seems stuck (no progress, no new log lines), restart the worker: `docker compose -f infra/docker-compose.yml restart worker`.
The job continues from its last finished step.

## Checks (same as CI)

```bash
dotnet test backend/Sonstellation.slnx
npm run format:check && npm run lint && npm run typecheck && npm test && npm run build
```
