# 0012 — Languages, notation and spelling per layer

- **Status:** Accepted (Phase 0 gate, 2026-12-04)
- **Date:** 2026-12-04
- **Decision makers:** the user (product owner), Claude (proposal)
- **Related:**
  - Decisions: D-06 (UI English + Dutch, notation follows the language, narration English), D-14 (UI/docs British, API/code American).
  - Kit rules: 00 (British English, Cambridge spelling), 21 (languages — adapted; conflict C8).
  - Docs and ADRs: `docs/Terminology.md`; ADR 0005, 0007.

## Context

Kit rule 21 says every product runs in English and Dutch, the **English text is the resource key**, and numbers and dates use **Dutch notation
in both languages**. Sonstellation is an international consumer product. The user decided that the notation follows the chosen language (D-06)
and that the AI narration is English only for now. D-14 splits the spelling: British English in the UI and docs, American English in API paths,
JSON fields and code (`/neighborhood`).

The frontend is Next.js (ADR 0005). The common i18n library there is **next-intl**, which works with server and client components and uses ICU
message syntax.

## Options

### A — next-intl with **English text as key** (kit rule 21 as written)
- `t("Search artists")`, with Dutch in `nl.json` keyed by the English sentence.
- No English resource file is needed.

### B — next-intl with **semantic message ids** (`search.placeholder`) and an English and a Dutch file
- The common practice in the React ecosystem.
- Keys stay stable when the English wording changes.
- Type-safe keys (next-intl's TypeScript augmentation) fail the build on a missing or misspelt key.

### C — Hybrid: semantic ids, with the English text kept next to each id in `en.json`, and a CI check that `nl.json` has the same keys

### Notation sub-options
- (a) Dutch notation in both languages (kit rule 21).
- (b) The notation follows the UI language (`Intl` with `en-GB` / `nl-NL`) — D-06.

## Evaluation

| Criterion | A — English as key | B — semantic ids | C — B + parity check |
|---|---|---|---|
| Determinism | + | + | + |
| Technology independence | 0 next-intl supports it awkwardly (dots and colons in keys clash with namespaces) | + ICU messages portable to other libs | + |
| Modularity | 0 one flat namespace | + namespaces per feature | + |
| Coupling | − changing English wording changes the key and breaks Dutch | + wording and key decoupled | + |
| Idempotency | n/a | n/a | n/a |
| Security | 0 | 0 | 0 |
| Scalability | − long keys, collisions on identical English for different meanings | + | + |
| Observability | 0 | 0 | 0 |
| Testability | 0 missing Dutch only found by a runtime check | + type-safe keys: compile error | ++ type-safe + CI parity of `en`/`nl` |
| Maintainability | − | + | + |
| Operational complexity | + no English file | 0 two files | 0 |
| TCO | 0 | + | + |

Notation: (b) wins on user expectation for an international audience. It is a deviation from kit rule 21, already decided by D-06.

## Decision

1. **UI languages:** `en` (default, **British English**, Cambridge spelling) and `nl`. URL prefix routing `/{locale}/…` (indexable per language,
   `hreflang` alternates on artist pages). The choice is stored in a cookie, and in the user's settings once accounts exist (Phase 3).
2. **next-intl with semantic message ids** (option C, deviating from kit rule 21's "English text as key"):
   - **Files and keys:** `frontend/messages/en.json` and `nl.json`, namespaced per feature (`search.*`, `graph.*`, `panel.*`), with ICU
     plurals and placeholders. Whole sentences, never glued fragments (kit rule 21 kept).
   - **Type-safe keys** via next-intl's TypeScript augmentation.
   - **CI parity test:** both files have the same key set, no empty values, and the same ICU placeholders per key.
   - Every UI term comes from `docs/Terminology.md`. A term used in the messages but absent there fails review, and a lint script checks the
     domain terms table against the `en`/`nl` glossary keys.
3. **Notation follows the language:** numbers, dates and lists via `Intl.*` with the active locale (`en-GB` or `nl-NL`), through a single
   `format` helper (next-intl's `useFormatter`). Years on the time slider are plain integers in both languages.
4. **API and data are language-neutral and American English** (D-14):
   - **Paths, JSON fields, enum values:** American English (`/api/v1/artists/{mbid}/neighborhood`, `relationType: "member_of"`,
     `genreFamily`).
   - **Error responses:** problem-details `title`/`detail` in English only.
   - **Data values:** names and titles from sources are never translated.
   - **Localised content** from sources (Wikipedia snippets) carries its own `language` field.
5. **AI narration is English only** (D-06). The **language is part of the narration cache key** (ADR 0007) from day one (`"en"`), so Dutch
   narration later is a configuration change (backlog), not a cache migration. NL questions (FR-080) are accepted in either language. The
   interpreted query object is language-neutral.
6. **Docs, ADRs and code comments:** British English prose. Identifiers stay American.
7. **Dutch style** (kit rule 21 kept): short and plain, *je*, only the first word of a title capitalised.

## Consequences

- **Positive:**
  - Missing translations fail the build, not production.
  - Notation matches each user's language.
  - Adding narration languages later is cheap.
- **Negative:**
  - This deviates from two kit rule 21 points (English-as-key, Dutch notation). It is recorded in `docs/fabricsuite-kit-summary.md`.
  - Every UI change touches two message files.
- **Next:**
  - Phase 0: empty `en.json`/`nl.json` with the parity test.
  - Phase 1: all P1 screens in both languages, and axe checks run in both.

## Known limitations

- Source data (artist names, bios) is mostly English. A Dutch UI will show English bios unless a Dutch Wikipedia snippet exists. The
  snippet's language is shown.
- British English in the UI next to American English in the API docs (Scalar) is a visible inconsistency for developers. It is accepted by
  D-14.
