# 0010 — OpenAPI code-first with a committed spec and a drift check

- **Status:** Accepted (Phase 0 gate, 2026-12-04)
- **Date:** 2026-12-04
- **Decision makers:** the user (product owner), Claude (proposal)
- **Related:** D-16 (conflict C6), D-14, brief §6.1 / §6.2 / §7, ADR 0001, ADR 0005, ADR 0013, kit rule 14

## Context

- The brief asks for a **contract-first** OpenAPI 3.1 API (`contracts/openapi.yaml` as source), a generated TypeScript client ("no hand-written
  DTOs") and contract tests. Kit rule 14 generates the document **from the code**. The user chose **code-first** (D-16).
- The brief's underlying goals are still binding: one authoritative, versioned contract; no drift between server, spec and client; contract tests;
  `/api/v1` versioning; problem-details errors.
- Facts (Microsoft Learn): `Microsoft.AspNetCore.OpenApi` generates **OpenAPI 3.1** documents by default in .NET 10 (3.2 by default from .NET 11),
  with JSON Schema draft 2020-12 ([Generate OpenAPI documents](https://learn.microsoft.com/aspnet/core/fundamentals/openapi/aspnetcore-openapi));
  the `Microsoft.Extensions.ApiDescription.Server` package generates the document **at build time**, with `OpenApiGenerateDocumentsOnBuild`,
  `OpenApiDocumentsDirectory` and `OpenApiGenerateDocumentsOptions` (`--file-name`, `--document-name`, `--openapi-version OpenApi3_1`); build-time
  documents are meant to be *committed into source control* and *used for spec-based integration testing*
  ([same page, build time](https://learn.microsoft.com/aspnet/core/fundamentals/openapi/aspnetcore-openapi#generate-openapi-documents-at-build-time));
  XML doc comments on endpoint handler methods flow into the document in .NET 10
  ([What's new in ASP.NET Core 10](https://learn.microsoft.com/aspnet/core/release-notes/aspnetcore-10.0#openapi)); Spectral can lint the
  generated document in the build ([Use OpenAPI documents](https://learn.microsoft.com/aspnet/core/fundamentals/openapi/using-openapi-documents)).
- Because the SDK on this machine also has .NET 11, the version must be **pinned to 3.1 explicitly** so an SDK change cannot change the contract.

## Options

### A — Code-first, build-time generated, committed, drift-checked (user's choice)
Minimal API endpoints + typed results are the source; the build writes the document to `contracts/`; CI regenerates it and fails on any diff.

### B — Contract-first (the brief)
Hand-written `contracts/openapi.yaml`; server stubs or validation generated from it; contract tests check the server against it.

### C — Code-first at run time only
The document is served at `/openapi/v1.json`; the client is generated from a running server; nothing committed.

## Evaluation

| Criterion | A — code-first, committed | B — contract-first | C — run-time only |
|---|---|---|---|
| Determinism | + same code → same document (version pinned); drift check makes it explicit | ++ the file is the truth | − document only exists when the app runs |
| Technology independence | 0 generator is ASP.NET Core; the committed file is plain OpenAPI 3.1 | ++ language-neutral source | 0 |
| Modularity | + each module maps its own endpoint group | + | + |
| Coupling | 0 the contract follows the code; a careless change shows up as a diff in review | + server must follow the contract | − client coupled to a running server |
| Idempotency | + regeneration is idempotent | + | 0 |
| Security | + schemas derive from validated request types; no hand-copied DTOs | 0 spec and code can disagree on validation | 0 |
| Scalability | 0 n/a | 0 | 0 |
| Observability | 0 n/a | 0 | 0 |
| Testability | + contract tests run against the committed spec; type-checked server | ++ | − |
| Maintainability | ++ one place to change; no stub generator for C# | − two places (yaml + code); .NET server generators are weak | 0 |
| Operational complexity | + build step only | 0 generator + validator | 0 |
| TCO | + least effort | − most effort | + |

## Decision

1. **Option A.** The API is ASP.NET Core **Minimal APIs** with `TypedResults`, endpoint groups per module under `/api/v1`, request/response
   records in each module's `Contracts` namespace. Handler methods (not lambdas) carry XML doc comments so descriptions reach the document.
2. **Build-time generation** with `Microsoft.Extensions.ApiDescription.Server` (version pinned in `Directory.Packages.props`), in the API project:
   `OpenApiGenerateDocumentsOnBuild=true`, `OpenApiDocumentsDirectory=$(RepoRoot)contracts`,
   `OpenApiGenerateDocumentsOptions=--file-name openapi --openapi-version OpenApi3_1`. In code, `AddOpenApi(o => o.OpenApiVersion = OpenApi3_1)`.
3. **The committed contract is `contracts/openapi.json`.** The build-time generator emits JSON; converting to YAML would add a tool and a second
   serialisation step for no functional gain. The brief's file name `openapi.yaml` is therefore **not** kept (the run-time endpoint can still serve
   `/openapi/v1.yaml` for humans). `query-schema.json` and `narration-schema.json` stay hand-written JSON Schemas (they are inputs to AI validation,
   ADR 0007, not HTTP contracts) and are **referenced** from the OpenAPI document by transformers.
4. **Drift check in CI:** `dotnet build` then `git diff --exit-code contracts/` — any difference fails the build (the developer commits the
   regenerated file in the same PR, so contract changes are always visible in review).
5. **Lint:** Spectral (`spectral:oas` + a small house ruleset: every operation has `operationId`, tags, a `problem+json` error response, examples for
   required query parameters — kit rule 14) runs in CI on `contracts/openapi.json`.
6. **TypeScript client:** generated with **`openapi-typescript`** (types only) and called through **`openapi-fetch`** (a few-KB typed fetch wrapper),
   both pinned, output in `packages/api-client/src/schema.d.ts`, regenerated by `npm run generate` and drift-checked like the spec. No hand-written
   DTOs in the frontend (lint rule forbids declaring response types for `/api/v1` paths outside the package).
7. **Contract tests:** **Schemathesis** (pinned container image) runs property-based tests against the API started in CI with the fixture
   database, using the committed spec: responses must match schemas, status codes must be documented, no 5xx. Plus xUnit tests that compare
   `IOpenApiDocumentProvider` output with the committed file (fast local feedback).
8. **Breaking changes:** a CI step diffs the committed spec against `main` with `oasdiff breaking`; a breaking change in `/api/v1` fails unless the PR
   carries the label `api-breaking` and a new version path is introduced.
9. **Deviation from the brief recorded:** contract-first is replaced by *code-first with a committed, linted, drift-checked and contract-tested spec*.
   The brief's goals (single truth, generated client, contract tests) are met by points 3–8.

## Consequences

- Positive: one place to change an endpoint; the frontend gets compile errors on contract changes.
- Negative: API design happens in code, so API review happens on the spec diff in the PR, not before coding. Mitigation: for each new endpoint,
  the PR description links the spec diff; larger API changes get a short design note in `docs/` first.
- Negative: generator quirks (nullable handling, polymorphism for `Person | Group`) must be handled with schema transformers; covered by tests.
- Follow-up (Phase 0 step 3): endpoint signatures and records only, handlers returning `501` problem details, so the spec exists before logic.

## Known limitations

- The document is only as precise as the C# types and attributes; constraints that live only in validation code (e.g. `limit ≤ 200`) must also be
  declared (attributes or transformers), or the spec under-describes them.
- **Assumption:** Schemathesis and oasdiff fully support OpenAPI 3.1 for our constructs; verified when CI is built (ADR 0013).

## Amendment (2026-12-05, Claude): changes to endpoints that only answered 501

An endpoint that answers `501 Not Implemented` on `main` has no working clients, so tightening its parameters when it goes live is not a
break. Such findings go into `contracts/oasdiff-err-ignore.txt`, one exact oasdiff line each, added in the same PR that makes the endpoint
live. The PR names the endpoint and its 501 status on `main`. Every other breaking finding keeps rule 8: the `api-breaking` label and a new
version path. First entry: the `types` pattern on `GET /api/v1/paths` (slice 2.1; it was a 501 stub until then).

## Amendment (2026-12-08, slice 4.7): breaking removals approved by D-57

**Decision (owner, D-57):** the installation-wide AI key, its global monthly cap and the administrator's agreement flag are removed; every
user brings their own key. That removes fields from live responses, which rule 8 would answer with a new version path. It is done in place
instead, in `/api/v1`, with seven exact lines in `contracts/oasdiff-err-ignore.txt`:

| Finding | Why it is removed |
|---|---|
| `monthlyCapEur` gone from `GET` and `PUT /api/v1/admin/settings` (4 lines incl. `providerDpaConfirmed`) | There is no installation key to cap or to cover with an agreement; a cap is now each user's own (`/api/v1/me/ai`). |
| `providerDpaConfirmed` gone from `GET /api/v1/me/consents` and `PUT`/`DELETE /api/v1/me/consents/{scope}` (3 lines) | Replaced by `ownKeyUsable` (rule `personal-data-consent-v2`): personal content goes out only on the user's own key. |

oasdiff reports the same two fields leaving the `PUT /api/v1/admin/settings` request as warnings (not failing). Not reported by oasdiff but
breaking all the same: the narration stream's error code `global_cap_reached` is replaced by `cap_reached` (`contracts/narration-schema.json`),
and `PUT /api/v1/setup/keys/anthropic` with the progress field `anthropicKeySet` is gone (never on `main`).

**Why no `/api/v2`:** the only client is this repository's own web tier, changed in the same slice; a version path would keep an endpoint
alive whose whole point — an installation key — no longer exists. **Alternative not taken:** keep the fields as constants (`0`, `false`)
for one release: it would tell a client that a global cap of zero is in force. **Known limitation:** a third-party client written against
the old admin settings breaks without a deprecation period; none is known.

