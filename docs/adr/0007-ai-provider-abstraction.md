# 0007 — AI provider abstraction, grounding, caching, quotas

- **Status:** Accepted (Phase 0 gate, 2026-12-04)
- **Date:** 2026-12-04
- **Decision makers:** the user (product owner), Claude (proposal)
- **Related:**
  - Requirements: FR-052, FR-080, FR-110; NFR-02, NFR-04, NFR-08.
  - AI rules: AI-01…AI-08.
  - Decisions: D-07, D-09, D-13.
  - ADRs: 0001, 0009, 0011, 0015.
  - Kit rules: 14 (*the AI assistant*), 16.

## Context

Two features use a language model:

- **narration** of paths and relations (FR-052), streamed;
- **NL → structured query** translation (FR-080).

Everything else is deterministic (brief §5).

### The brief's rules

- **Provider-agnostic ports**, with model and prompt versions as configuration recorded with every output (AI-01).
- **Grounded output:** schema-validated JSON segments, each with `evidence_relation_ids`. Segments without valid evidence are dropped (AI-02, AI-07).
- **No writes to the source graph** (AI-03).
- **NL queries** produce a whitelisted JSON query object that is validated before execution (AI-04).
- **Deterministic cache key** (AI-05).
- **Evals** in CI that are reported but never a gate (AI-06).
- **SSE streaming** with per-segment validation (AI-07).
- **Full traceability** (AI-08).

### The user's decisions

- **D-07:** *everything* about AI cost and model choice is set in an **admin UI** (FR-110): provider, model, global monthly cap, per-user daily
  quotas.
- **D-09:** adapter 1 is Anthropic Claude (Sonnet 5.5 for narration, Haiku 5.5 for NL → query); adapter 2 is OpenAI-compatible (Ollama locally,
  Azure OpenAI).

### Facts checked on 2026-12-04

- **SDK:** the NuGet package **`Anthropic`** is the official Claude SDK for C# from version 10 onwards (12.x current). The docs call it beta, and
  APIs may change between versions ([nuget.org/packages/Anthropic](https://www.nuget.org/packages/Anthropic/),
  [platform.claude.com C# SDK](https://platform.claude.com/docs/en/cli-sdks-libraries/sdks/csharp)). `Anthropic.SDK` is a different,
  unofficial package.
- **Data retention:** under Anthropic's commercial terms, API data is not used for training without express permission. Zero data retention
  is available per organisation on request, with exceptions for some models
  ([API and data retention](https://platform.claude.com/docs/en/build-with-claude/api-and-data-retention)). See ADR 0011.
- **Model IDs** (from the environment's model list): `claude-sonnet-5-5`, `claude-haiku-5-5`.

## Options

### A — Own ports in the domain, thin adapters per provider (Anthropic SDK, OpenAI-compatible HTTP), deterministic shell around them
- **Ports** `INarrationService` and `IQueryInterpreter` (application layer) sit on top of a lower port `ILanguageModel`: a structured-output
  call with streaming.
- **Adapters** live in `Sonstellation.Ai.Anthropic` and `Sonstellation.Ai.OpenAiCompatible`.
- **Everything around the call is deterministic code:** bundle building, the prompt template registry, schema validation, the evidence check,
  the cache, quotas and the ledger.

### B — Microsoft.Extensions.AI (`IChatClient`) as the abstraction, provider packages underneath
- A Microsoft abstraction with Anthropic and OpenAI implementations available.
- Less own code, but structured-output and streaming semantics differ per provider behind one interface.
- It ties the port to a Microsoft package's evolution.

### C — One provider, called directly from the Narration module
- The least code.
- But it violates AI-01 and D-09, and no local free model is possible.

## Evaluation

| Criterion | A — own ports + adapters | B — Microsoft.Extensions.AI | C — direct single provider |
|---|---|---|---|
| Determinism | + cache key, validation and ordering are ours; same key → same stored text | + same, if built around it | 0 |
| Technology independence | + domain knows no SDK; ArchUnitNET enforces it | 0 domain depends on a Microsoft abstraction package | −− |
| Modularity | + one adapter project per provider | + | − |
| Coupling | + ports shaped by our needs (segments with evidence) | 0 shaped by a generic chat API | −− |
| Idempotency | + cached narration replays identically; quota ledger keyed by request id | + | 0 |
| Security | + key from the admin store (ADR 0009); prompt allow-list (ADR 0011) in one builder | + | 0 |
| Scalability | + cache shared across users (NFR-08) | + | 0 |
| Observability | + one span per call with model, prompt version, tokens, latency, validation result (AI-08) | + (built-in OTel helpers) | 0 |
| Testability | + fake `ILanguageModel` returns scripted segments; adapters tested against HTTP stubs | + | − |
| Maintainability | 0 we own ~2 small adapters | + less code, but abstraction churn | + now, − later |
| Operational complexity | 0 | 0 | + |
| TCO | + cache + quotas cap spend | + | − |

**Note:** option A may still use `Microsoft.Extensions.AI` *inside* the OpenAI-compatible adapter if that saves code. The port stays ours.

## Decision

1. **Ports.** These live in `Sonstellation.Narration` / `Sonstellation.Query`, are free of any AI SDK and are enforced by ArchUnitNET:
   - `INarrationService.StreamAsync(NarrationRequest, CancellationToken) → IAsyncEnumerable<NarrationEvent>`
   - `IQueryInterpreter.InterpretAsync(string question, CancellationToken) → InterpretedQueryResult`
   - `ILanguageModel`: a structured-output call (JSON schema in, streamed JSON out) with token usage.
2. **Adapters:**
   - **`Sonstellation.Ai.Anthropic`** uses the official **`Anthropic`** NuGet package (exact version pinned; beta, so wrapped and covered by
     adapter tests on an HTTP stub). If a pinned version proves unstable, fall back to `HttpClient` against the Messages API. That swap is
     internal to the adapter.
   - **`Sonstellation.Ai.OpenAiCompatible`** uses `HttpClient` against `/v1/chat/completions` with JSON-schema response format. It covers
     Ollama and Azure OpenAI.
3. **Configuration is data, not code (FR-110).** The provider, model per feature (default `claude-sonnet-5-5` for narration,
   `claude-haiku-5-5` for NL → query), temperature (0) and max tokens are **admin settings** stored in `admin.setting` and audited. Prompt
   templates are **versioned files** in the repository (`backend/src/Sonstellation.Narration/Prompts/narration.v1.md`, …), selected by version in
   the admin settings. Every output records `provider`, `model`, `promptVersion`.
4. **Grounding (AI-02).**
   - The **GroundingBundle** contains relation ids, types, periods, sources and short text snippets. Its builder is the only place that builds
     prompt input and applies the field allow-list of ADR 0011.
   - Output must match `contracts/narration-schema.json`.
   - **Evidence check (Critical tier):** a segment is shown only if (a) it validates against the schema, (b) `evidenceRelationIds` is non-empty,
     and (c) every id is in the bundle. Otherwise it is dropped and counted.
   - Named predicate: `SegmentIsGrounded(segment, bundle)`.
5. **Streaming (AI-07).** The API exposes SSE (`GET /api/v1/narration/path/{pathId}`). The server buffers the model stream until a **complete
   segment object** has been parsed, validates it, then emits one `segment` event. Events: `segment`, `dropped` (count only), `done` (with the
   record id), `error` (problem details).
6. **Cache (AI-05).**
   - `cacheKey = SHA-256(canonical JSON of { kind, sortedRelationIds or pathId, dataVersion, provider, model, promptVersion, language })`.
   - A hit replays the stored segments as the same SSE events, with no model call.
   - Stored in `narration.narration_record`, shared across users (NFR-08).
7. **Quotas and cap (NFR-08, FR-110).** Before a model call, deterministic code checks:
   - the global monthly cap (estimated cost from a price table in admin settings);
   - the per-user daily quota (anonymous users: per IP-hash bucket with a lower quota).

   Then a reservation is written in `admin.ai_usage` (keyed by request id, so it is idempotent). After the call the actual tokens and cost are
   recorded. When over the cap or quota: **cached narration only**, and the response says so (a problem-details type
   `…/quota-exceeded`). Named predicate: `MayCallModel(user, now, usage, settings)`.
8. **Traceability (AI-08).** Every call logs:
   - input hash, provider, model, prompt version;
   - tokens in and out, latency;
   - validation result (segments kept and dropped).

   This goes into a structured log, an OTel span and a metric (ADR 0015). The prompt text itself is never logged; the stored bundle hash is
   enough to rebuild it.
9. **NL query (AI-04).**
   - The interpreter output must validate against `contracts/query-schema.json` (whitelisted fields and operators).
   - It is shown to the user for editing, then executed by deterministic code with a maximum result size and a statement time-out.
   - Invalid output gets one repair attempt with the validation error (kit rule 14 pattern), then a clear refusal.
10. **Evals (AI-06).**
    - `evals/` holds versioned scenarios: grounding (no unsupported claims), NL → query accuracy, refusal of out-of-scope questions.
    - A runner (`dotnet run --project evals/Sonstellation.Evals`) runs in CI when prompts, models or adapters change. Results are published as
      a report artefact.
    - **The gates are deterministic checks only:** schema validity, evidence coverage ratio ≥ the configured threshold, query validity. The
      AI-judged scores are reported, never gating.
11. **AI-03.** The AI modules have no reference to the Ingest/Catalog write side. ArchUnitNET enforces it, and the database role used by
    Narration/Query has read-only grants on `catalog`.

## Consequences

- **Positive:**
  - The provider and model can be swapped in the admin UI without a deploy.
  - Costs are bounded by deterministic code.
  - Every displayed sentence is traceable to a relation and its source.
- **Negative:**
  - We own two adapters and a streaming JSON segment parser.
  - The official C# SDK is beta, so breaking changes are possible; pinning and adapter tests contain them.
  - The estimated cost depends on a price table that must be kept current in admin settings.
- **Next:**
  - Phase 0: ports and schemas (`narration-schema.json`, `query-schema.json`) in contracts.
  - Phase 2: adapters, cache, quotas, SSE, evals.
  - FR-110 admin UI in P2.
- **Revisit triggers:**
  - a provider drops JSON-schema output;
  - eval grounding scores fall consistently below the reported threshold;
  - cost per narration exceeds the budget assumptions.

## Known limitations

- Temperature 0 does not guarantee identical text from a model across calls. Determinism comes from the **cache** (same key → same stored
  text), not from the model.
- The evidence check proves a segment *cites* bundle relations. It cannot prove that the sentence's meaning is supported. That is what the
  grounding evals measure, and they are reported, not gated.
- Ollama models may follow JSON schemas less reliably. More segments will be dropped, and that is visible in the metrics.
