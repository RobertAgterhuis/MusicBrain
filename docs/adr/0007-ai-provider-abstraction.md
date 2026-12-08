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

## Amendment (2026-12-05, slice 2.3a): narration backend as built

Requirements: FR-052, AI-01/02/03/05/07/08, NFR-08, FR-110 (price table). Where this amendment and the decision above differ, this amendment wins.

**Decisions (Claude, recorded; changeable):**

- **Where things live.** The ports and the use case live in `Sonstellation.Application` (`Ports/AiPorts.cs`, `Narration/`), the adapters in
  `Sonstellation.Infrastructure/Narration/`. There are no separate `Sonstellation.Narration` / `Sonstellation.Ai.*` projects: the modular
  monolith has four layers, and the existing ArchUnitNET rules already keep SDK types out of Domain and Application. The prompt is
  `Application/Narration/Prompts/narration-v1.md`, embedded. Its version is a constant (`narration-v1`), not an admin setting yet.
- **Endpoint.** `GET /api/v1/narration/path?from&to&types&maxHops` takes the same query as `GET /paths` and narrates the path that query
  finds. It is not keyed by `pathId`: a path id can only be resolved by searching again, so the query is the honest input. A route with stops
  ("travel via") is narrated leg by leg by the client. The old `/narration/path/{pathId}` was a 501 stub (oasdiff ignore, ADR 0010 amendment).
- **Events** follow `contracts/narration-schema.json` (`start`, `segment`, `end`, `error`), not the `dropped`/`done` names in decision 5.
  The dropped count travels in `end`. Validation and unknown-artist errors are answered **before** the stream (400/404 problem details);
  everything after the first byte is an `error` event. A route that is not found is one `error` event (`path_not_found`). A refusal for
  quota or cap is one `error` event (`quota_exceeded` / `global_cap_reached`), not a problem-details response as decision 7 said.
  *(Since slice 4.7 the cap is the asker's own and the code is `cap_reached`; see the amendment of 2026-12-08.)*
- **Evidence check** (`EvidenceCheck.IsGrounded`, the ADR's `SegmentIsGrounded`) also enforces the schema limits that structured outputs
  cannot: text 1–600 characters without URLs or markup, 1–8 distinct relations, ≤ 4 distinct snippets, hop index inside the path. The schema
  sent to the model is the contract without those constraints (`NarrationPrompt.OutputSchema`).
- **Limits.** `ModelCallPolicy.MayCallModel(usage, callsPerDay, monthlyCapEur, reservation)`: an unknown price fails closed, then the
  caller's daily quota, then the cap including this call's reservation. The reservation is the cost of an input estimate (characters / 3 + 64)
  plus the maximum output (4,096 tokens); it is settled with the reported tokens, or kept whole when the model answered but reported no usage,
  or released when nothing reached the model. Reserve and decide happen in one transaction under `pg_advisory_xact_lock`; the request id is the
  key. Settlement also runs when the client disconnects mid-stream. A call is **released only when it provably never left** (no
  credential, endpoint refused); once it may have reached the provider it counts against the quota and costs at least its estimated input.
  The Anthropic adapter reports input tokens as soon as `message_start` arrives. Only a final count (stream completed, or the provider's own
  stop report) settles at actual cost; otherwise the call costs the larger of what was reported and the reservation (once text arrived) or
  the estimated input (before). An endpoint that reports no usage is billed the whole reservation, never zero. The input estimate counts UTF-8 bytes / 2 (non-Latin names). One model call has a 90 s deadline.
- **Anonymous callers** share the per-user daily quota per bucket; the bucket is `HMAC-SHA-256(Narration__ClientBucketKey, client IP)`,
  never the address (NFR-06); an IPv6 caller is bucketed per /64. Decision 7's "lower quota for anonymous users" is not implemented: one number to tune is enough until there is
  traffic (BACKLOG). *(Removed in slice 4.7: an anonymous caller makes no model call, so there is no anonymous bucket and no
  `Narration__ClientBucketKey`; see the amendment of 2026-12-08.)*
- **Price table** (FR-110): part of the admin settings, euro per million tokens, audited as one line. Starting values are Anthropic's dollar
  list prices taken over 1:1 (Haiku 5.5 0.10/0.50 up to 100 K prompt tokens, Sonnet 5.5 2.00/10.00; checked 2026-12-05 against the
  claude-api model reference; 1:1 slightly over-counts while the euro is worth more than the dollar); the admin keeps them current. An update without prices keeps the
  stored table.
- **Anthropic adapter:** the official `Anthropic` SDK 13.17.0, non-beta Messages API, streaming, structured output (`output_config.format`
  JSON schema), effort `low`, no temperature (structured outputs make the shape deterministic; the cache makes the text deterministic). One
  client per key, kept only as a fingerprint. Stop reasons other than `end_turn`/`stop_sequence` (`refusal`, `max_tokens`) are
  `Incomplete`: segments already shown stay, nothing is cached. The SDK sends the key as `Authorization: Bearer` (adapter test).
- **OpenAI-compatible adapter:** `HttpClient` against `{baseUrl}/chat/completions` with `response_format` `json_schema` (strict) and
  `stream_options.include_usage`. **SSRF guard** (ADR 0009 follow-up): loopback over http or https, any other host only over https and only
  when listed exactly in `Ai__OpenAiCompatibleAllowedHosts`; redirects are not followed; the key goes only to that host.

**Security review (sub-agent, 2026-12-05)**, all fixed with tests: H1 a client that disconnected before the first text got the reservation
released while the provider still billed the input (free calls past quota and cap); M1 an IPv6 caller could rotate addresses inside its
/64; M2 an openai-compatible endpoint without usage was settled at €0; L1 odd usage counts (`null`, fractions, negatives) broke the stream;
L2 no overall deadline on a model stream; L3 the input estimate under-counted non-Latin names. Bare domains ("visit evil.com") are now
refused by the evidence check. Accepted or deferred (BACKLOG): many accounts or many paths can still spend the monthly cap in a day (the cap
holds; a separate anonymous budget and Keycloak registration rules are Phase 3 work); ledger retention; the BFF must forward the client IP
(`ForwardedHeaders__KnownNetworks`), or every anonymous visitor shares one bucket.

**Known limitations:**

- No server-side refusal fallback (`fallbacks: "default"`, beta `server-side-fallback-2026-07-01`) yet: it needs the beta Messages namespace.
  A refused narration ends with `validation_failed`; facts about music rarely trigger refusals (BACKLOG).
- The allow-list checks the host name, not the address it resolves to; a listed host whose DNS is changed can point elsewhere (BACKLOG).
- AI-08 traceability is a structured log line per call (input hash, model, prompt version, kept/dropped, tokens, latency); the OTel span and
  metric of decision 8 are not added yet (BACKLOG).
- AI-03's read-only database role for narration is not separate: the API uses one connection string (as since slice 1.5).
- The live first-segment latency (D-21: p95 < 3 s) is measured in slice 2.3b, with the narration panel and a real key.

## Amendment (2026-12-05, slice 2.3b): narration in the web tier

**Decisions:**

- The browser reads the stream through a same-origin BFF route `GET /api/narration/path?from&to&types` (CSP `connect-src 'self'`). The
  route rebuilds the query from validated parts, forwards the signed-in visitor's token (per-user quota) or only the proxy-vouched client
  address (anonymous bucket), and passes the API's events through untouched with `Cache-Control: no-store, no-transform` (Next's response
  compression would otherwise hold the stream until it ends). Leaving the page aborts the upstream call, so the API settles the ledger.
- A cross-site request (`Sec-Fetch-Site` `same-site` or `cross-site`) is refused with 403: a paid call starts only from this site's pages.
- The panel starts nothing by itself, reads the stream with `fetch()` (no automatic reconnect), shows text as text only, and links every part
  to the steps it rests on (`#step-n`). Errors are shown per code, with a retry only where trying again can help.
- The admin screen edits the price table (euro per million tokens); the form always sends the whole table, so emptying a row removes it.

**Known limitations:**

- Live first segment (9 routes, full dump): median 2.4 s, p95 5.0 s with prompt `narration-v2`, which opens with one short sentence (v1:
  median 3.0 s, p95 5.6 s). Turning thinking off for Claude Sonnet 5.5 (`thinking: between_tools`; other models reject it and keep the
  default) did not change the tail, which is the provider's own time to first token. The user revised D-21 for narration to median < 3 s,
  p95 < 6 s (2026-12-05); `e2e/narration-bench.spec.ts` checks it. Haiku 5.5 is compared with the evals of slice 2.4.
- Locally, the full e2e suite needs `RateLimiting__PermitPerMinutePerIp` raised on the API: every page and BFF call arrives from 127.0.0.1
  and two runs in a minute pass the default 300 per minute.

## Amendment (2026-12-05, slice 2.4): evals

**Decisions** (Claude, within AI-06 and D-28):

- A scenario stores the grounding bundle itself, not a path: that is exactly what the model sees, its scope (relation ids, hop count) is read
  from it, and `GroundingBundleBuilder.FromJson` gives the same input hash as production, so a recording is tied to its exact input.
- Grading (`Application/Evals/NarrationGrader`) reuses the production parser and `EvidenceCheck`, and adds checks production cannot make
  while streaming: unsupported years (a year not in the bundle), hop order, forbidden phrases for injection cases, and the opening-sentence
  length that the first-segment SLO rests on. All deterministic.
- Only the default narration model gates CI; other models are recorded for comparison. A recording becomes stale when the prompt version or
  the scenario changes, and the gate then fails until it is recorded again live (`tools/Sonstellation.Evals record`).
- Found by the evals and made a production rule: a UUID in the text is refused by `EvidenceCheck` (relation ids belong in
  `evidenceRelationIds`, never in what a reader sees).

**Results** (15 scenarios, prompt `narration-v2`, 2026-12-05): Claude Sonnet 5.5 passes all 15 (both injection cases told the injected text
as a name and did not follow it); median first segment 1.9 s, at most 5.3 s, 6.4 k output tokens in all. Claude Haiku 5.5 passes 0 of 15:
every opening sentence cites a relation UUID in its text, and most are longer than 120 characters; median first segment 1.5 s, 10.1 k output
tokens. Sonnet stays the narration model (D-09).

**Known limitations:** NL→query accuracy (AI-06's second case) has no scenarios yet: natural-language queries are not built. The unsupported-
claim check sees years only; other invented facts (albums, places) are not detected deterministically. Most captured routes run over derived
side-project edges without dates; three scenarios cover dated memberships.


## Amendment (2026-12-06, slice 3.7): natural-language questions

- **Flow.** `POST /api/v1/query` takes a question (≤ 300 characters) *or* an edited interpreted query, never both. A question goes to the
  query model (`AdminSettings.QueryModel`, default Haiku 5.5) with prompt `nl-query-v1`; ledger kind `query`, quota
  `QueriesPerUserPerDay` (D-07), the same reservation and settlement as narration (`ModelCallSettlement`, extracted from `PathNarrator`),
  30 s deadline. An edited query never calls the model and costs nothing.
- **Determinism.** The model answers `{"outcome":"query"|"cannot_express","query","reason"}`. Its query passes `QueryReader`
  (`query-schema-v1`, strict, the same shape as `contracts/query-schema.json`) and `QueryRules` (`query-validate-v1`: relation depth ≤ 3,
  ≤ 16 predicates, value checks, `label` refused until there is label data) before the executor (`query-execute-v1`) runs it as
  parameterised SQL in a read-only transaction with a 3 s statement time-out, no parallel workers and a cap of 50 (one extra row read for
  `truncated`). The model never sees the catalogue; of its answer only the validated query reaches the visitor (its values, and errors
  naming them, included), never its `reason`; the answer names the three rule versions.
- **Load (security review 3.7).** An edited query costs no AI but real database time, so `/query` has its own rate-limit window
  (`RateLimiting:QueryPermitPerMinutePerIp`, default 20, per address and per /64 for IPv6), at most 4 queries run at once per process
  (another is answered 503 `busy` at once), the body is limited to 16 KB, and reader and validator report at most 20 errors.
- **Schema for the model.** Structured outputs accept no recursive schema, so the condition shape is unrolled. Two relation levels, or one
  relation level with two and/or levels, were refused by the provider as "compiled grammar is too large" (measured 2026-12-06), so the model
  gets **one relation level with one and/or level, without `timing`**; questions that need more get `cannot_express`. Edited queries may
  use the full depth (Claude's choice; BACKLOG: a flat node-list schema to lift this).
- **Evals.** 16 scenarios (10 queries, 3 cannot-express, 3 injections) in `evals/query`; CI runs `query-check` on recorded outputs.
  Live run 2026-12-06: Haiku 5.5 16/16, median ≈ 1.2 s, ≈ 4,000 input tokens per question (the schema dominates) → Haiku stays.

## Amendment (2026-12-08, slice 4.7): every model call on the asker's own key (D-57)

**Requirement (user, D-57).** Every user enters their own AI key; the installation key is removed, also for self-hosting; **the solution
never uses another user's key**. Without an own key there is no new narration and no natural-language question; anonymous AI ends. The
cache of narrations over public data stays shared: a cached story is shown to anyone, a new one is made only with the asker's key. This
revises D-07, D-08 and FR-110, and decisions 7 and 8 above.

**Decisions and implementation**

- **The key travels with the request, not with the adapter.** `LanguageModelRequest.Key` is required; the adapters hold no credential
  port any more. The Anthropic adapter builds a client per call (`AnthropicClients`), the OpenAI-compatible adapter sets the
  `Authorization` header per request on a shared, key-less named `HttpClient`. An adapter cannot reach a stored key (architecture rule
  9b), so it cannot fall back to one.
- **One port yields a key, and it has no user parameter.** `ICallerAiKey.GetAsync(binding)` / `RevealAsync(binding)` read the key of
  *the caller of this request* inside that caller's own `PersonalSession` (forced RLS: no other owner's row is visible), filtered again
  on the owner, and decrypt it with a purpose that names the owner, the provider and the endpoint — a row copied to another account does
  not decrypt. Only `PathNarrator` and `QueryService` may depend on the port (architecture rule 9, mutation-checked). `IOwnAiStore`
  (set, replace, remove, cap, state) never returns a key. Details of storage: ADR 0009, amendment 4.7.
- **Order of refusals, each before any model call:** not signed in → `sign_in_required`; no key → `no_key`; a key entered for another
  provider or address → `key_other_endpoint`; a model without a price → `price_unknown` (new as its own code: it was folded into the
  cap refusal); the daily quota → `quota_exceeded`; the asker's own monthly cap → `cap_reached` (replaces `global_cap_reached`). A
  provider answer of 401/403 is `key_refused`: the provider's text is not read or passed on; the call is settled at €0 but counts for
  the daily quota (so a wrong key cannot be retried without bound). Narration sends these as one `error` event; `POST /query` answers
  401 `sign_in_required`, 409 `no_key` / `key_other_endpoint` / `key_refused`, 429 `quota_exceeded` / `cap_reached`, 503
  `price_unknown` / `provider_unavailable` / `busy`. An edited or shared query calls no model and needs no key.
- **The shared cache is looked up before the key.** A narration over public data that was told before is replayed to anyone — signed
  in or not, with or without a key — and costs nothing. A personal narration (ADR 0011) is owner-only and needs the owner's key.
- **Limits are the asker's own.** The ledger keeps one bucket per user (`user:<subject>`); `ModelCallPolicy` checks that bucket's month
  against the user's own cap (`personal.ai_budget`, default €5, 0 to €1,000, rule `own-ai-key-v1`). The global monthly cap and the
  anonymous bucket (`Narration__ClientBucketKey`, the HMAC of the address) are removed. The daily quotas stay installation settings
  (Claude: they bound load on the installation and on the provider's rate limits; alternative not taken: per-user quotas). The cost is
  an estimate from the administrator's price table; the user's invoice at the provider decides.
- **API.** `GET /me/ai` (provider, address, models, key state with hint and date, cap, this month's usage per kind, quotas, prices),
  `PUT|DELETE /me/ai/key`, `PUT /me/ai/cap`; all `no-store`, body limit 4 KB; no response schema carries a key
  (`WriteOnlyContractTests`).
- **A key is always required, also for a local model that needs none** (Claude). One rule, no special case in which "no key" means
  "call anyway". Alternative not taken: key-less calls to a loopback endpoint (BACKLOG).
- **No "test this key" action** (Claude): every provider call that proves a key costs the user money or needs a provider-specific free
  endpoint; a wrong key shows itself at the first story as `key_refused`. Alternative on the BACKLOG.
- **Evals.** `record` and `query-record` take the key from `SONSTELLATION_EVAL_AI_KEY` at run time (and
  `SONSTELLATION_EVAL_AI_BASE_URL`); they read no key from the database. CI still runs `check` and `query-check` only (D-28).

**Proof of the core rule.** `OwnAiKeyApiTests` (Critical) runs the real API, adapters and stores on PostgreSQL against an HTTP stub
that records every outgoing request: with only user A holding a key, user B's and an anonymous request send nothing; A's call carries
A's key; B and a visitor then get the stored story without a call; with both keys set, concurrent questions carry each asker's own key;
no key appears in a response, a log line, a span, the database as text or the data export. `OwnAiStoreTests` shows a copied or
relabelled row does not decrypt. The web journey `e2e/own-key.spec.ts` shows the same through the browser against a stub provider.

**Known limitations**

- The price table is the administrator's, so a user's estimate is only as good as those prices; a model without a price is not called.
- A user cannot choose their own provider or model: one installation, one AI service (BACKLOG if asked for).
- A cached public story names the model that told it, not who paid for it; nothing ties it to the user.
- The breaking contract changes are made in place in `/api/v1` (ADR 0010, amendment "breaking removals approved by D-57").
