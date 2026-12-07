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

To run Sonstellation rather than develop it: **[docs/install.md](docs/install.md)** — prerequisites, the Docker Desktop disk cap, ports,
`infra/setup/new-env`, `docker compose up`, what the first-run setup does and how long it takes, stop and restart, break-glass.

## Prerequisites

.NET SDK 10.0.401 (`global.json`), Node 22 (`.nvmrc`), Docker.

## Local start

```bash
cp .env.example .env          # fill in locally; never commit (ADR 0009)
docker compose -f infra/docker-compose.yml --env-file .env up -d   # PostgreSQL 19, Keycloak, OTel collector, Grafana (localhost:3001)
dotnet build backend/Sonstellation.slnx                             # also writes contracts/openapi.json
npm ci && npm run generate:api && npm run dev -w @sonstellation/frontend
```

## Data worker (downloads and imports, ADR 0018)

```bash
docker compose -f infra/docker-compose.yml --env-file .env --profile worker up -d worker
```

The worker checks free disk space before every download and import (rule `disk-check-v2`). Under **Docker Desktop** (Windows, macOS)
every volume lives on Docker's own virtual disk. That disk reports its own free space, not the host drive's, and it only grows. So:

- set Docker Desktop → Settings → Resources → **Disk image size** below the free space of the host drive that holds it;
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
