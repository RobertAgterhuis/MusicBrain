# 0013 — Repository layout, tooling and CI quality gates

- **Status:** Accepted (Phase 0 gate, 2026-12-04)
- **Date:** 2026-12-04
- **Decision makers:** the user (product owner), Claude (proposal)
- **Related:** D-10, D-11, D-15, D-16, NFR-03, NFR-05, brief §6.3 and §7, ADR 0001, ADR 0005, ADR 0010, ADR 0014, ADR 0015, kit rules 00, 01, 13

## Context

- One repository holds backend (.NET 10), frontend (Next.js), shared packages (design tokens, API client), contracts, ingest definitions, evals,
  infrastructure and docs (brief §6.3). The user chose **GitHub + GitHub Actions**, no kit submodule (D-10), and quality gates SonarQube and Sigrid
  (user's global rules).
- NFR-03 requires pinned dependencies, lockfiles, containerised builds and versioned data imports. Brief §7 lists the CI gates: build, lint,
  type-check, unit/integration/contract tests, coverage per tier, mutation score for Critical modules, SAST, dependency scan, container scan, a11y.
- Toolchain on the development machine (checked 2026-12-04): .NET SDK 10.0.401 **and** 11.0.100, Node 22.23.2, npm 12.0.2, Docker 29.9.2, git
  2.55, gh 2.100; **pnpm is not installed**.
- Facts: GitHub CodeQL analyses C# and JavaScript/TypeScript; Dependabot version updates support the `nuget`, `npm`, `docker` and `github-actions`
  ecosystems; the dependency-review action blocks PRs that add vulnerable dependencies (GitHub documentation:
  [CodeQL](https://docs.github.com/code-security/code-scanning/introduction-to-code-scanning/about-code-scanning-with-codeql),
  [Dependabot ecosystems](https://docs.github.com/code-security/dependabot/ecosystems-supported-by-dependabot/supported-ecosystems-and-repositories),
  [dependency review](https://docs.github.com/code-security/supply-chain-security/understanding-your-software-supply-chain/about-dependency-review)).

## Options

Two sub-decisions carry the trade-offs; the rest follows from earlier decisions.

### JavaScript package manager
- **A1 — npm workspaces** (installed, `package-lock.json`, `npm ci`).
- **A2 — pnpm via Corepack** (`packageManager` field pins the version; strict `node_modules`, faster, content-addressed store).

### Gate design
- **B1 — explicit, deterministic gates in GitHub Actions**, each a required status check; SonarQube/Sigrid as additional reporting gates.
- **B2 — delegate gating to SonarQube quality gate only**.

## Evaluation

| Criterion | A1 npm | A2 pnpm | B1 explicit gates | B2 Sonar-only |
|---|---|---|---|---|
| Determinism | + `npm ci` from lockfile | + `--frozen-lockfile` | ++ every gate is a reproducible command | 0 server-side rules can change |
| Technology independence | + default Node tool | 0 extra tool | + plain scripts, runnable locally | − tied to one service |
| Modularity | + workspaces | + workspaces | + one job per concern | 0 |
| Coupling | + | + | + | − |
| Idempotency | + | + | + | + |
| Security | 0 hoisting allows phantom dependencies | + strict linking prevents phantom deps | + SAST, deps, containers, secrets each gated | 0 |
| Scalability | 0 slower installs | + faster | 0 more jobs | + |
| Observability | 0 | 0 | + each failure names its gate | 0 |
| Testability | 0 | 0 | ++ developers run the same scripts locally | − |
| Maintainability | + nothing to install | 0 Corepack availability varies per Node line | + | 0 |
| Operational complexity | ++ zero setup | 0 Corepack enable step | 0 more YAML | + |
| TCO | + | + | + free on public/private runners within quota | 0 Sonar licence |

## Decision

1. **Layout** (brief §6.3, adapted):
   ```
   /docs            PRODUCT_BRIEF.md, adr/, design/, runbooks/, BACKLOG.md, Terminology.md, domain-model.md
   /contracts       openapi.json (generated, ADR 0010), query-schema.json, narration-schema.json
   /backend         Sonstellation.slnx, src/ (API host, Domain, one project per module — ADR 0001), tests/
   /ingest          declarative pipeline definitions per source, dump download/verify scripts, fixture manifests (code in backend, ADR 0014)
   /frontend        Next.js app
   /packages        design-tokens, api-client
   /evals           AI eval scenarios + runner (Phase 2)
   /infra           docker-compose.yml, keycloak/, otel/, bicep/
   /.github         workflows/, dependabot.yml, CODEOWNERS, pull_request_template.md
   ```
2. **.NET:** `global.json` pins SDK **10.0.401** with `rollForward: latestPatch` (never 11.x, which is also installed); **Central Package Management**
   (`Directory.Packages.props`, `ManagePackageVersionsCentrally`, transitive pinning on); `Directory.Build.props` with `Nullable`, `ImplicitUsings`,
   `TreatWarningsAsErrors`, `AnalysisLevel=latest-recommended`, `Deterministic`, `ContinuousIntegrationBuild` in CI; **`packages.lock.json`** with
   `RestoreLockedMode` in CI; `NuGetAuditMode=all` (we keep no FlowFabric-style exceptions; deviation from kit rule 01's `direct`, because a
   consumer-facing API should see transitive vulnerabilities too); `dotnet-tools.json` for `dotnet-ef` and `dotnet-stryker`.
3. **JavaScript: A1 — npm workspaces** (`frontend`, `packages/*`), committed `package-lock.json`, `npm ci` everywhere, `engines` + `.nvmrc` pin
   **Node 22** (the installed LTS line). **Chosen by Claude, open to change:** pnpm's strictness is attractive, but npm needs no extra tool and is
   deterministic with `npm ci`; revisit if install time or phantom dependencies become a problem (backlog).
4. **Containers:** multi-stage Dockerfiles for the API (`mcr.microsoft.com/dotnet/aspnet:10.0` runtime, chiselled/non-root) and the frontend
   (`node:22` build, slim non-root runtime, Next.js `output: "standalone"`); **every base image pinned by digest**; Docker Compose for local
   (PostgreSQL, Keycloak, API, frontend, OTel backend — ADR 0015).
5. **CI (B1)** — GitHub Actions, every third-party action pinned **by commit SHA**, `permissions: contents: read` by default. Required checks on `main`:

   | Gate | Command / tool | Fails when |
   |---|---|---|
   | build-backend | `dotnet build -c Release` (locked restore) | any error or warning |
   | build-frontend | `npm ci && npm run build` | any error |
   | lint | `dotnet format --verify-no-changes`; ESLint (strict, `--max-warnings 0`); Prettier check | any finding |
   | typecheck | `tsc --noEmit` (strict) in every workspace | any error |
   | contract-drift | build, then `git diff --exit-code contracts/ packages/api-client/` | generated files differ (ADR 0010) |
   | spec-lint / breaking | Spectral; `oasdiff breaking` vs `main` | lint error; breaking change without label |
   | unit | `dotnet test` (unit projects); Vitest | any failure |
   | integration | `dotnet test` with Testcontainers PostgreSQL (and Keycloak where needed) | any failure |
   | contract | Schemathesis against the API on fixture data | schema violation, undocumented status, 5xx |
   | determinism / idempotency | dedicated test categories (same request twice → identical bytes; ingest twice → same state) | any difference |
   | coverage per tier | Coverlet (Cobertura) + `reportgenerator`; thresholds per tier from `quality/tiers.json` | Critical < 100 % branch; Standard < 80 % branch; Low: report only |
   | mutation (Critical) | Stryker.NET on Critical projects only | mutation score < 80 % (`break` threshold) |
   | e2e + a11y | Playwright + `@axe-core/playwright` on key journeys, every page and the list view | failure or any axe violation of WCAG 2.1 A/AA |
   | SAST | CodeQL (C#, JavaScript/TypeScript) | new high/critical alert |
   | dependencies | dependency-review action (PRs); `dotnet list package --vulnerable --include-transitive`; `npm audit --audit-level=high` | new vulnerable dependency (high+) |
   | containers | Trivy image scan of both images | HIGH/CRITICAL with a fix available |
   | secrets | GitHub secret scanning with push protection; gitleaks in CI | any finding |
   | perf (nightly, not per PR) | k6 against the full-dump environment (D-11) | NFR-01 thresholds missed (reported; becomes blocking at Phase 1 gate) |

6. **SonarQube and Sigrid** run as **additional** checks (B1 keeps the deterministic gates in our own pipeline): a SonarQube scan job (coverage
   reports imported) and a Sigrid CI job (`sigridci`), enabled once their tokens exist as GitHub Actions secrets; until then the jobs are skipped
   with a visible notice, never silently passing.
7. **Dependabot** weekly for `nuget`, `npm`, `docker`, `github-actions`, grouped per ecosystem; security updates daily.
8. **Conventions:** branches `feature/<id>-<slug>`; commit messages start with requirement IDs where they apply (`FR-001: typeahead endpoint`),
   brief §2; PR template asks for requirement IDs, tier of the touched code, and the spec diff.
9. **Criticality tier** is declared per project in its `README.md` and in `quality/tiers.json` (the gate reads the JSON, the README explains it).

## Consequences

- Positive: every gate is reproducible locally with the same script (`./build.ps1 <gate>` / `npm run <gate>`); failures name their gate.
- Negative: many jobs → longer CI; mitigated by path filters (frontend-only PRs skip backend mutation tests) and caching keyed on lockfiles.
- Negative: SHA-pinned actions need Dependabot to stay current (configured).
- Follow-up (Phase 0 step 4): skeleton of the workflows with the gates present; jobs that have nothing to test yet run and pass trivially but exist.

## Known limitations

- The full-dump performance test (D-11) cannot run on hosted runners (disk ~14 GB); it runs on the developer machine or a self-hosted runner
  until hosting is chosen.
- Mutation testing of TypeScript (Stryker JS) is not gated: no frontend module is Critical tier (business logic is in the API).
- **Assumption:** the user has (or will create) SonarQube and Sigrid projects for this repository; until then those two gates are inactive.
