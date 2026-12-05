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

`capture` reads the full local dump; `record` uses the key entered on the admin screen (ConnectionStrings__Sonstellation from `.env`).
**Never** stored here: API keys (ADR 0009) or real user notes.
