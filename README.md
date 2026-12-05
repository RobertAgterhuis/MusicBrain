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

## Prerequisites

.NET SDK 10.0.401 (`global.json`), Node 22 (`.nvmrc`), Docker.

## Local start

```bash
cp .env.example .env          # fill in locally; never commit (ADR 0009)
docker compose -f infra/docker-compose.yml --env-file .env up -d   # PostgreSQL 19, Keycloak, OTel collector, Grafana (localhost:3001)
dotnet build backend/Sonstellation.slnx                             # also writes contracts/openapi.json
npm ci && npm run generate:api && npm run dev -w @sonstellation/frontend
```

## Checks (same as CI)

```bash
dotnet test backend/Sonstellation.slnx
npm run format:check && npm run lint && npm run typecheck && npm test && npm run build
```
