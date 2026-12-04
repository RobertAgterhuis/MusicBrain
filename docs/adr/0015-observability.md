# 0015 — Observability baseline: OpenTelemetry end-to-end

- **Status:** Accepted (Phase 0 gate, 2026-12-04)
- **Date:** 2026-12-04
- **Decision makers:** the user (product owner), Claude (proposal)
- **Related:** NFR-01, NFR-04, NFR-06, AI-08, D-02, ADR 0001, ADR 0004, ADR 0007, ADR 0013, kit rules 13 and 16

## Context

- NFR-04: structured logging, OpenTelemetry traces and metrics **end-to-end** (frontend → API → graph store → AI provider), correlation IDs,
  health / readiness / liveness endpoints, SLOs for search, neighbourhood and narration. AI-08: every AI output logged with input hash, model,
  prompt version, tokens, latency, validation result. NFR-06: no tracking beyond privacy-friendly analytics; no personal data in telemetry.
- Hosting is local (Docker Compose) until the Phase 1 gate (D-02); the cloud backend (e.g. Azure Monitor / Application Insights via the OTLP
  exporter) is chosen then. The instrumentation must therefore be **vendor-neutral (OTLP)**.
- Facts: .NET instruments with `OpenTelemetry.Extensions.Hosting`, `OpenTelemetry.Instrumentation.AspNetCore`, `.Http` and the OTLP exporter; the
  **Aspire Dashboard** runs as a standalone container with an OTLP endpoint but is *"a developer visualization tool, not a production monitoring
  tool"* ([Use OpenTelemetry with OTLP and the Aspire Dashboard](https://learn.microsoft.com/dotnet/core/diagnostics/observability-otlp-example));
  **Grafana LGTM** (`grafana/otel-lgtm`) bundles Tempo, Mimir (Prometheus-compatible), Loki and Grafana in one container with OTLP on 4317/4318
  ([Microsoft Learn example](https://learn.microsoft.com/microsoftteams/platform/concepts/sdk-opentelemetry#exporting-to-a-local-otlp-collector));
  Next.js supports OpenTelemetry through `instrumentation.ts` and `@vercel/otel` (`registerOTel`), self-hosted as well
  ([Next.js docs](https://nextjs.org/docs/app/guides/open-telemetry)); Npgsql has built-in tracing/metrics (`AddNpgsql()` on the tracer provider).

## Options

### A — OpenTelemetry everywhere, OTLP to an OpenTelemetry Collector; local backend **Grafana LGTM**
### B — OpenTelemetry everywhere, OTLP straight to the **Aspire Dashboard** container
### C — Vendor SDK (Application Insights SDK) from the start

## Evaluation

| Criterion | A — OTel + Collector + LGTM | B — OTel + Aspire Dashboard | C — App Insights SDK |
|---|---|---|---|
| Determinism | + config as code (collector + dashboards provisioned from files) | + | 0 |
| Technology independence | ++ OTLP; backend swappable at the collector | + OTLP, but dashboard only for dev | −− vendor lock-in before hosting is chosen |
| Modularity | + collector separates export from apps | + | 0 |
| Coupling | + apps know only `OTEL_EXPORTER_OTLP_ENDPOINT` | + | − |
| Idempotency | 0 n/a | 0 | 0 |
| Security | + collector can drop/redact attributes centrally (PII filter) | 0 no central redaction | 0 |
| Scalability | + collector batches; same shape in the cloud | − in-memory, single process | + |
| Observability | ++ PromQL/TraceQL, SLO dashboards, burn-rate alerts, exemplars from k6 runs | + good trace/log views; no SLO queries, no retention | + |
| Testability | + SLO queries can be checked after a k6 run | 0 | 0 |
| Maintainability | 0 one more container + provisioning files | + simplest | 0 |
| Operational complexity | 0 two containers (collector, LGTM) | + one container | 0 cloud resource needed |
| TCO | + free locally | + free | − cost from day one |

## Decision

1. **Option A.** All components emit **OpenTelemetry** over **OTLP** to an **OpenTelemetry Collector** (`otel/opentelemetry-collector-contrib`,
   pinned by digest); locally the collector exports to **`grafana/otel-lgtm`** (pinned). Configuration in `infra/otel/` (collector config,
   provisioned Grafana dashboards and SLO rules) — under version control. **Chosen by Claude:** LGTM over the Aspire Dashboard because SLOs (NFR-04)
   and NFR-01 verification need metric queries and dashboards; the Aspire Dashboard stays an optional convenience (`docker compose --profile aspire`).
2. **Trace path and correlation:** W3C Trace Context (`traceparent`, `tracestate`) is propagated **browser → Next.js → API → PostgreSQL (Npgsql
   spans) → AI provider (HttpClient spans)**.
   - Browser: OpenTelemetry Web (`@opentelemetry/sdk-trace-web` with fetch instrumentation) for API calls and route changes only, **sampled**
     (default 10 %, configurable), exported to the collector through a Next.js route (`/otel/v1/traces`) so no third-party endpoint is contacted.
     No user identifiers, no URLs with query strings beyond the route template.
   - Next.js: `instrumentation.ts` with `@vercel/otel` (`registerOTel({ serviceName: "sonstellation-web" })`).
   - API: `OpenTelemetry.Extensions.Hosting` with ASP.NET Core, HttpClient, Npgsql and runtime instrumentation; service name
     `sonstellation-api`; resource attributes `service.version`, `deployment.environment`, `data.version`.
   - The **correlation id is the trace id**: every problem-details response carries `traceId`; every log record carries `TraceId`/`SpanId`.
3. **Structured logging:** `ILogger` with message templates only (no string interpolation), exported through the OTel logs exporter and written as
   JSON to stdout in containers. **Never** in logs, spans or metrics: secrets, tokens, personal data (notes, link labels, user names, e-mail),
   prompt text or model output (kit rule 16, NFR-06). User-related telemetry uses a salted hash of `UserId` only where needed for quotas
   diagnostics. The collector runs an attribute-redaction processor as a second line of defence.
4. **AI calls (AI-08):** a span per call with `gen_ai.*` semantic-convention attributes (system, request model, input/output tokens) plus
   `sonstellation.prompt_version`, `sonstellation.input_hash`, `sonstellation.cache_hit`, `sonstellation.validation_result`,
   `sonstellation.segments_dropped`; metrics `ai.tokens`, `ai.cost_eur`, `ai.validation.dropped_segments`. The full record goes to the
   `narration` store (ADR 0007), not to logs.
5. **Health endpoints** (ASP.NET Core health checks, anonymous, excluded from tracing and rate limiting):
   - `GET /health/live` — process is up (no dependencies);
   - `GET /health/ready` — PostgreSQL reachable, migrations applied, a completed data version present; Keycloak is **not** part of readiness
     (anonymous exploration must keep working);
   - `GET /health/startup` — migration and warm-up finished. Next.js exposes `/api/health` (live) for its container.
6. **Metrics:** ASP.NET Core / Kestrel / runtime / Npgsql built-ins, plus domain metrics `search.requests`, `neighborhood.nodes_returned`,
   `neighborhood.cache_hit`, `paths.hops`, `ingest.rows{source,action}`, `ingest.run.duration`, `quota.rejections`.
7. **SLOs** (initial; reviewed at each gate with measurements). Measured on the API server span duration, excluding 4xx caused by the client:

   | SLI | Objective (28-day window) | Source |
   |---|---|---|
   | Search `GET /api/v1/search` latency | p95 < 150 ms, p99 < 400 ms | **Assumption (Claude):** typeahead needs to feel instant; not in the brief |
   | Neighbourhood latency, warm cache | p95 < 200 ms | NFR-01 |
   | Neighbourhood latency, cold | p95 < 800 ms | NFR-01 |
   | Narration time to first validated segment | p95 < 3 s uncached; p95 < 300 ms cached | **Assumption (Claude)** |
   | Availability (non-5xx) of search, neighbourhood, artist | 99.5 % | **Assumption (Claude):** hobby/non-commercial launch (D-01) |
   | Narration evidence coverage | 100 % of displayed segments have valid evidence | AI-02 (a correctness SLO; any breach is a bug) |

   Burn-rate alerts (fast 2 % / 1 h, slow 5 % / 6 h) are provisioned as Grafana rules; locally they only show in Grafana.
8. **Privacy-friendly product analytics** (NFR-06) is **out of scope of this ADR**; if wanted it is a separate, cookie-free tool decided later
   (backlog).

## Consequences

- Positive: the same instrumentation works in any cloud; switching to Azure Monitor is a collector exporter change.
- Positive: k6 runs (ADR 0013) can be correlated with traces through exemplars; SLO measurements for the gate reports come from Grafana queries.
- Negative: two extra containers locally (collector, LGTM ≈ 1–2 GB RAM). Mitigation: Compose profile `observability`, on by default, can be off.
- Follow-up (Phase 0 step 4): `infra/otel/collector.yaml`, LGTM in Compose, API wiring with `/health/*`, a smoke test that a request produces a
  trace with API and Npgsql spans.

## Known limitations

- Browser tracing is sampled and limited to fetches and route changes; Web Vitals (LCP for NFR-01) are measured by Playwright/Lighthouse runs,
  not by field data.
- SLOs on a single local machine are indicative only; real SLO tracking starts with cloud hosting.
- **Assumption:** `@vercel/otel` keeps supporting self-hosted Next.js with a custom OTLP endpoint; fallback is the manual `NodeSDK` setup in
  `instrumentation.node.ts`.
