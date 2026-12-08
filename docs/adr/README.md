# Architecture Decision Records

One file per significant decision: `docs/adr/NNNN-kebab-title.md`. An ADR is never rewritten after it is *Accepted*; a later decision
*supersedes* it with a new number. Decisions D-01…D-16 in `CLAUDE.md` are the user's answers of 2026-12-04; the ADRs work them out.

## Index

| ADR | Title | Status | Decisions / requirements |
|---|---|---|---|
| [0001](0001-architecture-style.md) | Architecture style: modular monolith, hexagonal modules | Accepted | brief §6.1 |
| [0002](0002-graph-store.md) | Graph store: PostgreSQL behind `IGraphReadModel`, with a benchmark plan | Accepted | NFR-01, NFR-02, R-02 |
| [0003](0003-search.md) | Search: PostgreSQL full-text + `pg_trgm` behind `IArtistSearch` | Accepted | FR-001, kit rule 19 |
| [0004](0004-authentication-keycloak.md) | End-user authentication: Keycloak behind an OIDC port | Accepted | D-03, FR-090 |
| [0005](0005-frontend-stack.md) | Frontend stack: Next.js App Router, Sigma.js, TanStack Query, Zustand | Accepted | D-15, brief §6.2 |
| [0006](0006-design-tokens.md) | Design tokens as a separate package | Accepted | brief §6.2 |
| [0007](0007-ai-provider-abstraction.md) | AI provider abstraction, grounding, caching, quotas | Accepted | D-07, D-09, AI-01…AI-08 |
| [0008](0008-data-licensing-per-source.md) | Data licensing per source | Accepted | D-01, §4, NFR-07, R-01…R-05 |
| [0009](0009-secrets-management.md) | Secrets: environment + encrypted admin-entered secrets | Accepted | D-08, NFR-05 |
| [0010](0010-openapi-code-first.md) | OpenAPI code-first with a committed spec and drift check | Accepted | D-16 |
| [0011](0011-personal-data-in-ai-prompts.md) | Public source data and (consented) personal data in AI prompts | Accepted | D-13, FR-111, NFR-06 |
| [0012](0012-languages-and-spelling.md) | Languages, notation and spelling per layer | Accepted | D-06, D-14 |
| [0013](0013-repository-and-ci.md) | Repository layout, tooling and CI quality gates | Accepted | D-10, NFR-03, §7 |
| [0014](0014-ingest-pipelines.md) | Ingest: declarative, idempotent pipelines as a state machine | Accepted | R-03, kit rules 17/18 |
| [0015](0015-observability.md) | Observability baseline: OpenTelemetry end-to-end | Accepted | NFR-04 |
| [0016](0016-graph-renderer.md) | Graph renderer for v3: three.js (deviates from brief §6.2; supersedes ADR 0005 renderer part) | Accepted | D-17, OQ-16, NFR-01 |
| [0017](0017-discogs-credits.md) | Discogs credits from the monthly CC0 dumps (identifier resolution, credit-role rule, artist-level aggregation) | Accepted | D-27, D-31, R-02–R-04 |
| [0018](0018-worker-setup-and-updates.md) | Worker, job queue, first-run setup and data updates | Proposed | D-49…D-54 |
| [0019](0019-azure-hosting-on-a-budget.md) | Azure hosting on a budget: Container Apps at zero, Burstable PostgreSQL, a static "waking up" front page | Proposed | D-59, D-20 |
| [0020](0020-public-repository-licence-and-site.md) | Public repository, licence (AGPL-3.0-only) and the GitHub Pages site | Proposed | D-62, NFR-03, NFR-07 |
| [0021](0021-user-list-rights-matrix-and-invitations.md) | User list, rights matrix and invitations: the application's own list is the gate, for Keycloak and Entra External ID | Proposed | D-60, D-64, FR-110, NFR-05 |

## Template

```markdown
# NNNN — Title

- **Status:** Proposed | Accepted | Superseded by NNNN
- **Date:** YYYY-MM-DD
- **Decision makers:** the user (product owner), Claude (proposal)
- **Related:** requirement IDs, decisions D-xx, other ADRs, kit rules

## Context
What forces the decision. Facts are marked as facts (with a source); assumptions are marked **Assumption:**.

## Options
### A — …
### B — …
(at least two real options; "do nothing" when that is real)

## Evaluation
| Criterion | A | B | … |
|---|---|---|---|
| Determinism | | | |
| Technology independence | | | |
| Modularity | | | |
| Coupling | | | |
| Idempotency | | | |
| Security | | | |
| Scalability | | | |
| Observability | | | |
| Testability | | | |
| Maintainability | | | |
| Operational complexity | | | |
| TCO | | | |
(++ / + / 0 / − / −− with a short reason per cell)

## Decision
What we do, stated so a test or a review can check it.

## Consequences
Positive, negative, and what must happen next (follow-up work, tests, revisit triggers).

## Known limitations
What this decision does not solve.
```
