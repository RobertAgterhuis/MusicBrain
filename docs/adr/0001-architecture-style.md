# 0001 — Architecture style: modular monolith, hexagonal modules

- **Status:** Accepted (Phase 0 gate, 2026-12-04)
- **Date:** 2026-12-04
- **Decision makers:** the user (product owner), Claude (proposal)
- **Related:** brief §6.1, §7; D-02, D-15, D-16; ADR 0002, 0003, 0007, 0010, 0013, 0014; kit rules 01, 02, 13

## Context

The brief (§6.1) asks for a modular monolith by default with the modules Catalog, Ingest, Search, Paths, Narration, Personal and Export, in a
hexagonal (ports-and-adapters) style: domain logic has no dependency on storage, AI provider or transport. FR-110 (D-07) adds an **Admin** module.
The product is built and run by one person and Claude, hosted locally first (D-02), with one PostgreSQL database (D-15).

Forces:
- The source graph is read-heavy and written only by Ingest (`docs/domain-model.md`).
- The Personal module holds personal data with owner scoping (Critical tier, §7) and must not leak into Catalog.
- Narration and NL queries use pluggable AI adapters (AI-01, ADR 0007).
- The API is generated code-first (D-16, ADR 0010), so endpoint signatures live in code.
- The kit's tests use ArchUnitNET for architecture rules (kit rule 13).

**Assumption:** no module needs independent scaling or a separate deployment in Phases 0–3. The ingest job is the one candidate (CPU and
memory heavy, hours long); it runs as a separate *process* of the same codebase (a second entry point), not as a separate service.

## Options

### A — Modular monolith, one project per module, hexagonal inside each module
`Sonstellation.<Module>` projects, each with a `Domain`/`Application` part and adapters, plus a shared kernel. Many projects (≈ 8 modules ×
2–3 projects).

### B — Modular monolith, few projects, modules as folders, rules enforced by architecture tests
A small number of projects split by **dependency direction** (domain, application, infrastructure adapters, hosts); modules are namespaces/folders
inside them; ArchUnitNET enforces both the hexagonal direction and module boundaries.

### C — Microservices (one service per module)
Independent deployables communicating over HTTP/messaging.

## Evaluation

| Criterion | A — project per module | B — layers as projects, modules as namespaces | C — microservices |
|---|---|---|---|
| Determinism | ++ in-process calls | ++ in-process calls | − network retries, partial failures |
| Technology independence | ++ adapters per module | ++ adapters isolated in the infrastructure project | + per service, but each brings its own stack |
| Modularity | ++ compiler-enforced module boundaries | + boundaries enforced by tests, not the compiler | ++ physical boundaries |
| Coupling | ++ explicit project references | + explicit via tests; accidental references fail CI | + loose at runtime, tight via contracts |
| Idempotency | 0 not affected | 0 not affected | − needs idempotent messaging |
| Security | + | + | − more surface (service auth, network policy) |
| Scalability | + scale the whole app; ingest as separate process | + same | ++ per service |
| Observability | + one trace per request | + same | 0 distributed tracing required |
| Testability | + but many test projects | ++ one test project per layer, Testcontainers once | − contract tests between services, more environments |
| Maintainability | − ~20 csproj files to keep in step for one developer | ++ few projects, clear rules | −− many repos/pipelines |
| Operational complexity | + one deployable (+ ingest process) | + same | −− many deployables, service discovery |
| TCO | + | ++ | −− |

## Decision

**Option B**, with a later move to A per module allowed when a boundary proves hard to keep by tests alone.

Projects under `backend/src`:

| Project | Holds | May reference |
|---|---|---|
| `Sonstellation.Domain` | Entities, value objects and domain rules of all modules (`Sonstellation.Domain.Catalog`, `.Personal`, `.Paths`, `.Narration`, `.Admin`, `.Ingest`, `.Export`, `.Shared`) — `docs/domain-model.md` | nothing (BCL only) |
| `Sonstellation.Application` | Use cases and **ports** per module (`IGraphReadModel`, `IArtistSearch`, `INarrationService`, `IQueryInterpreter`, `IIdentityProvider`, `IPersonalStore`, `ISecretStore`, `IClock`, `IRandomSource`, …) | Domain |
| `Sonstellation.Infrastructure` | Adapters: PostgreSQL (EF Core + raw SQL), AI providers, Keycloak/OIDC, Data Protection, OpenTelemetry wiring | Application, Domain, third-party packages |
| `Sonstellation.Api` | ASP.NET Core minimal-API host: endpoints, problem details, rate limiting, auth policies, OpenAPI generation (ADR 0010) | Application, Infrastructure (composition root only) |
| `Sonstellation.Ingest` | Ingest host (console/worker with Quartz.NET, ADR 0014) | Application, Infrastructure |

Tests under `backend/tests`: `Sonstellation.Domain.Tests`, `Sonstellation.Application.Tests`, `Sonstellation.Integration.Tests`
(Testcontainers), `Sonstellation.Architecture.Tests`.

Architecture rules (ArchUnitNET, one `[Fact]` per rule, each with `Because`):
1. `Domain` depends on no other Sonstellation project and on no third-party package.
2. `Application` does not depend on `Infrastructure`, `Api` or `Ingest`, nor on EF Core, Npgsql, ASP.NET Core, or any AI SDK.
3. AI SDK types (`Anthropic.*`, OpenAI-compatible client) are used only in `Sonstellation.Infrastructure.Ai.*`.
4. Npgsql / EF Core types are used only in `Sonstellation.Infrastructure.Persistence.*`.
5. Module isolation: types in `*.Personal` are not used by `*.Catalog`, `*.Search`, `*.Paths` (the source graph never knows personal data);
   `*.Catalog` write operations are only used by `*.Ingest` (AI-03: nothing else writes the source graph).
6. Cross-module calls go through the other module's application **port** or a public use case, never through its internal types (namespaces
   `*.Internal` are not referenced from another module).
7. No `DateTime.Now/UtcNow`, `Guid.NewGuid` or `Random` outside the adapters of `IClock`, `IIdGenerator`, `IRandomSource` (brief §7: time,
   randomness and IDs injected).

## Consequences

- Positive: five production projects, one deployable API plus one ingest process; fast builds; boundaries visible and tested.
- Negative: module boundaries are not compiler-enforced; a wrong reference compiles and fails only in the architecture tests (CI gate).
- Next: create the projects in the Phase 0 skeleton with the architecture tests in place from the first commit (with
  `.WithoutRequiringPositiveResults()` for rules whose types do not exist yet, kit rule 13).
- Revisit trigger: if a module needs independent deployment or scaling (measured, not expected), write a new ADR to split it.

## Known limitations

- One database (ADR 0002) couples modules at the storage level; the separate schemas (`catalog`, `ingest`, `personal`, `admin`, `narration`)
  and per-schema database roles limit, but do not remove, that coupling.
- Architecture tests check type dependencies, not SQL: a query in one module's adapter that reads another module's schema is caught only by
  the per-schema database roles and review.
