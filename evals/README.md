# AI evals (Phase 2)

Reproducible eval scenarios for the AI features (AI-01…AI-08, ADR 0007). Empty in Phase 0 by design.

- **What will live here:** `scenarios/*.json` — a fixed input (fixture neighbourhood or path, prompt version, model id, seed/temperature 0),
  the expected properties of the output (schema-valid, every segment's `evidenceRelationIds` ⊆ the input relations, no personal data unless the
  consent predicate allows it — ADR 0011), and `runner/` — a deterministic harness that replays recorded provider responses in CI and calls the
  real provider only on demand.
- **Gates:** evidence coverage 100 % of displayed segments (correctness SLO, ADR 0015); interpreted queries validate against
  `contracts/query-schema.json`; no regression against the previous prompt version.
- **Never** stored here: API keys (admin UI, ADR 0009) or real user notes.
