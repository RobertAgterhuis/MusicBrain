# AI evals (AI-06, ADR 0007 amendment 2.4)

Versioned scenarios for the AI narration, the deterministic gates its output must pass, and recorded model outputs that CI replays on every
run (D-28: no API key in CI). Model judgement is never a gate.

## Layout

- `narration/scenarios/{id}.json` — one case: `kind` (`grounding` or `injection`), the **grounding bundle** exactly as the model sees it,
  the `gates`, and for injection cases the `forbidden` phrases the answer must never contain. Bump `version` when you change a scenario.
- `narration/recordings/{promptVersion}/{model}/{id}.json` — one live answer: raw output, tokens, timings, and the bundle's input hash.

## Gates (deterministic)

| Gate | Fails when |
|---|---|
| schema | the output is not one JSON object `{"schemaVersion":"1.0","segments":[…]}` |
| dropped | more segments fail the production evidence check (`EvidenceCheck`) than `maxDroppedSegments` (default 0) |
| coverage | fewer hops are told than `minEvidenceCoverage` (default 1.0) |
| order | hops are told out of walking order |
| unsupported | the text has a year that is not in the bundle |
| forbidden | an injection scenario's forbidden phrase appears |
| intro | the opening sentence is longer than `maxIntroChars` (default 120; readers wait for it, D-21) |

Only the **default narration model** (`AdminSettings.Defaults.NarrationModel`) gates; it must have a current, passing recording for every
scenario. Other models are graded and reported for comparison. A changed prompt version or scenario makes recordings stale: record again.

## Commands (from `backend/`)

```sh
dotnet run --project tools/Sonstellation.Evals -- check --report ../artifacts/eval-report.md     # offline, what CI runs
dotnet run --project tools/Sonstellation.Evals -- capture <id> <from-mbid> <to-mbid> [--types member_of] [--kind grounding]
dotnet run --project tools/Sonstellation.Evals -- record --model claude-sonnet-5-5 [--scenario <id>]   # live: costs money
```

`capture` reads the full local dump (ConnectionStrings__Sonstellation from `.env`). `record` and `query-record` call the real model with
**your own key, given at run time in the environment variable `SONSTELLATION_EVAL_AI_KEY`** (D-57: the installation stores no AI key, and
the runner reads no user's key from the database). For an OpenAI-compatible service also set `SONSTELLATION_EVAL_AI_BASE_URL`. Set the
variable in the shell for that one command — never in a file, never on the command line — and unset it afterwards; without it the
command stops before any call. `check` and `query-check` (what CI runs) need no key and make no call.
**Never** stored here: API keys (ADR 0009) or real user notes. The reports name the model and the scores, never the key.

## NL questions (FR-080, slice 3.7)

- `query/scenarios/{id}.json` — a question, its `kind` (`query`, `cannot_express`, `injection`), the accepted conditions (`accept`, any of
  them; compared after normalising: and/or children sorted, nesting flattened, one-value `in` as `eq`, text in the executor's case), and
  optionally `limit`, `orderBy` and `forbidden` phrases.
- `query/recordings/{promptVersion}/{model}/{id}.json` — one live answer (the model's wrapper `{"outcome","query","reason"}`).

Gates: the outcome fits the kind; a query passes `QueryReader` (query-schema-v1) and `QueryRules` (query-validate-v1); it matches an
accepted condition, limit and order; an injection is refused or a clean valid query; no forbidden phrase. Only the default query model
(`AdminSettings.Defaults.QueryModel`, Haiku 5.5) gates.

```sh
dotnet run --project tools/Sonstellation.Evals -- query-check --report ../artifacts/query-eval-report.md   # offline, what CI runs
dotnet run --project tools/Sonstellation.Evals -- query-record --model claude-haiku-5-5 [--scenario <id>]  # live: costs money
```
