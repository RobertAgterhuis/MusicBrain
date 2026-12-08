# 0011 — Public source data and (consented) personal data in AI prompts

- **Status:** Accepted (Phase 0 gate, 2026-12-04)
- **Date:** 2026-12-04
- **Decision makers:** the user (product owner), Claude (proposal)
- **Related:**
  - Decisions: D-13 (conflict C5 with kit rule 16, *"AI: never data values in a prompt"*), D-07, D-09.
  - Requirements: FR-052, FR-080, FR-092, FR-093, FR-111; NFR-06; AI-02, AI-08.
  - ADRs: 0007, 0008.

## Context

Grounded narration (AI-02) works only if the model sees the relations and text snippets it narrates. Kit rule 16 forbids data values in
prompts. That rule was written to protect *customer* data in B2B products. Sonstellation's catalog is **public data**: MusicBrainz and
Wikidata (CC0), Wikipedia (CC BY-SA). The user decided (D-13) on two things:

1. public source data may go into prompts;
2. **personal notes and personal links may too, but only with the user's explicit consent**, in Phase 3 (FR-111).

Personal-layer data is personal data under the AVG/GDPR (NFR-06). Sending it to an AI provider is processing by a processor, and possibly a
transfer outside the EEA depending on the provider and region.

Fact: under Anthropic's commercial terms, API inputs and outputs are not used for training without express permission. By default, prompts and
outputs are not retained, except for "Covered Models" that need 30-day retention. **Zero data retention** is available per organisation on
request, with exceptions ([API and data retention](https://platform.claude.com/docs/en/build-with-claude/api-and-data-retention)).

**Assumption:** a self-hosted Ollama adapter (ADR 0007) processes personal data locally without a third-party processor.

## Options

### A — Field allow-list in one GroundingBundle builder; personal fields only with an active, scoped consent
- All prompt input comes from **one builder**.
- Catalog fields are on an explicit allow-list.
- Personal fields (note bodies, personal-link labels) are added **only** when the requesting user has an active `AiConsent` for that scope and
  asks about their own content.
- Identity fields are never included (user id, display name, e-mail, IP).

### B — Public source data only (kit rule 16 adapted, no personal data ever)
- Simplest compliance.
- But it does not deliver D-13 ("tell me about my map", narration that uses my notes).

### C — No data values (kit rule 16 literal); send only ids
- The model cannot narrate without content, so FR-052 fails.

## Evaluation

| Criterion | A — allow-list + consent | B — public only | C — ids only |
|---|---|---|---|
| Determinism | + builder is a pure function of (request, consent state, data) | + | + |
| Technology independence | + provider-neutral; consent independent of provider | + | + |
| Modularity | + one builder, one consent service | + | + |
| Coupling | 0 Narration reads Personal through a port, owner-scoped | + | + |
| Idempotency | + consent changes are events with timestamps | + | + |
| Security | + (with Critical tests) — risk of leakage contained to one builder | ++ | ++ |
| Scalability | 0 personal narrations are not shareable cache entries | + | n/a |
| Observability | + log records "personal fields included: yes/no", never the values | + | + |
| Testability | + MC/DC on `MayIncludePersonalData` | + | + |
| Maintainability | 0 | + | + |
| Operational complexity | − processing register, consent records, DPA with provider | + | + |
| TCO | 0 | + | − product loses FR-052 |

## Decision

1. **One `GroundingBundleBuilder`** (Narration module) builds every prompt input, for both narration and NL queries. No other code path may
   pass data to `ILanguageModel` (an ArchUnitNET rule plus a test that the adapters accept only `GroundingBundle` / `QueryPrompt` types).
2. **Catalog allow-list** (always allowed):
   - entity MBIDs, names, kinds, countries and life spans;
   - relation ids, types, roles, periods, sources, confidence;
   - Wikipedia snippets with their attribution (ADR 0008; share-alike carried into the output);
   - genre names.

   Not allowed:
   - fields marked `NonCommercialOnly` when `commercialMode` is on (via `LicensePolicy`, channel `AiPrompt`);
   - anything from the `personal` or `admin` schemas, except as in point 3.
3. **Personal fields** (note Markdown bodies, personal-link labels, map names, tags) are included only if
   `MayIncludePersonalData(user, request, consent, now)` holds:
   - the user is signed in, **and**
   - the request concerns content the user owns, **and**
   - an `AiConsent` exists for the scope (`Notes`, `PersonalLinks`), **and**
   - it was granted before `now` and is not revoked.

   It is one named predicate (brief §7: more than three conditions) and Critical tier.
4. **Never in a prompt:** user id, OIDC subject, display name, e-mail, IP address, session or trail metadata, other users' content, secrets.
   The builder has no access to these. Its input type does not carry them.
5. **Consent model (FR-111).**
   - Off by default.
   - Asked in Settings with a plain explanation: what is sent, to which provider, retention, how to revoke.
   - Granted per scope, stored with timestamps (`granted_at`, `revoked_at`), revocable at once.
   - A revocation applies to the next request.
   - Narrations that included personal data are stored **owner-scoped** (`personal` schema, RLS), are **never shared through the global cache**,
     and are deleted with the account or on revocation.
6. **AVG/GDPR.**
   - Lawful basis: **consent, art. 6(1)(a)**, for sending personal content to an AI provider.
   - A **processing register entry** (`docs/privacy/processing-register.md`, Phase 3) names the purpose, categories, processor (the configured
     provider), retention and transfers.
   - The admin UI shows which provider is active. Switching to a provider without a data processing agreement in place is refused while any
     consent exists. This is checked against an admin flag `providerDpaConfirmed`.
7. **Provider settings.**
   - Anthropic is used under its **commercial API terms** (no training). **Zero data retention** is requested for the organisation before
     Phase 3 goes live.
   - Models that require 30-day retention are not selectable for personal-data requests.
   - The OpenAI-compatible adapter pointed at a local Ollama instance needs no processor. Azure OpenAI is used only with abuse-monitoring
     retention documented.
8. **Traceability (AI-08)** records `personalDataIncluded: true/false` and the consent id, never the values.
9. **Tests (Critical tier, MC/DC + mutation gate):**
   - each condition of `MayIncludePersonalData` independently flips the outcome;
   - the builder output for a fixture without consent contains no personal string (a property-based test seeds unique markers into personal
     fields and asserts that none reaches the bundle);
   - revocation takes effect;
   - personal narrations are absent from the shared cache.

## Consequences

- **Positive:**
  - Delivers D-13 without weakening the protection of personal data.
  - The deviation from kit rule 16 is explicit, scoped and tested.
- **Negative:**
  - Extra Phase 3 work: consent UI, processing register, DPA check, per-user narration storage.
  - Personal narrations cost tokens per user, because there is no shared cache.
- **Next:**
  - Phase 2: the builder with the catalog allow-list (personal path compiled out or behind the predicate returning false).
  - Phase 3: consent and the personal path.

## Amendment 3.8 (2026-12-06): consent and the personal path, as built

- **Rule `personal-data-consent-v1`** (`Domain.Personal.PersonalDataConsent.MayIncludePersonalData`, Critical, MC/DC + Stryker 100 %):
  signed in ∧ own content ∧ an active consent for the scope ∧ `providerDpaConfirmed`. Evaluated per scope on every narration request,
  *before* anything personal is read and before the cache lookup, so a withdrawal applies to the next request and also stops replays.
- **Scopes and what they send:** `notes` — the latest text of the caller's notes on the route's artists, cut at 2,000 characters;
  `personalLinks` — the labels of the caller's links with both ends on the route. The bundle gains `yourNotes` / `yourLinks` only when
  something is included; otherwise it is byte-identical to the public bundle (same input hash). The NL-question path sends nothing personal.
- **Prompt `narration-personal-v1`**: v2 plus "refer to it as the listener's own view, never as fact or source; every segment still cites
  relation ids". Cache key kind `path-personal` with the bundle's input hash in it; stored only in `personal.narration` (RLS, owner only)
  with the consent ids (AI-08). The start event carries `personalDataIncluded` (narration-schema.json, additive).
- **Deleted** with a withdrawal (same transaction as the stamp), with a changed or deleted note or personal link (same transaction), and with
  the account. A narration whose consent was withdrawn while it ran is not stored (checked under the same per-user lock as the withdrawal).
- **§6 changed (Claude):** instead of *refusing* a provider change while consents exist, a change of provider or base URL **clears**
  `providerDpaConfirmed` in the same save (audited); the admin confirms the new provider in a separate save. Fail-closed: personal content
  stops at once, and admins are not blocked by users' consents. A missing flag in a request or in stored settings reads as `false`.
- **§7 not built yet:** zero data retention with Anthropic, and refusing models with 30-day retention for personal requests, are a gate
  before any public launch (BACKLOG). The "confirmation dialog linking to the provider's terms" is replaced by the admin checkbox and its
  hint for now.
- **Record of consent:** one row per grant; the personal role may only stamp `revoked_at` once (column grant + trigger) and cannot delete
  rows (security review 3.8).

## Amendment 4.7 (2026-12-08): the user's own key replaces the installation's agreement (D-57)

- **Rule `personal-data-consent-v2`** (same place, Critical, MC/DC + Stryker): signed in ∧ own content ∧ an active consent for the scope
  ∧ **the caller has a usable AI key of their own** (state `usable` under rule `own-ai-key-v1`). `providerDpaConfirmed` is gone from the
  rule, the admin settings, the contract and the admin screen.
- **Why.** With D-57 the installation holds no AI key and makes no call of its own: a narration runs on the asker's key, under the
  terms the asker agreed with the provider for their own account. An administrator cannot confirm an agreement the installation is
  not party to, and a checkbox that says otherwise would be a false assurance. What the rule now requires is what is true: without the
  user's own usable key nothing leaves at all. Alternative not taken: keeping the checkbox as a second condition.
- **Shown to the user.** The consent section sits on "AI and your key"; it names the recipient "with your own key and under the terms
  of your own account there", and says *Not active yet* while there is no usable key (`ownKeyUsable` in `GET /me/consents`). The help
  guide tells the user to read the provider's terms before allowing their notes.
- **Unchanged:** the scopes, what they send, the owner-only store, deletion on withdrawal, note or link change and account deletion,
  and the immutable consent record. After an administrator changes the provider or address the user's key is `other_endpoint`, so
  personal content stops at once until the user enters a key for the new service — the same fail-closed effect §6's clearing had.
- **§7** (zero data retention, refusing 30-day-retention models for personal requests) is now a matter of each user's own account at
  the provider; the installation cannot check it. It stays a point for the consent text and the review before any public launch.
- **Role of the installation's operator** under the GDPR for personal content sent on a user's own key is not settled by this ADR; it
  is listed in the processing register (§5) as an open point for the review before a public launch (D-20).

## Known limitations

- Consent cannot stop a user from typing personal data of third parties into a note. Notes are the user's own responsibility. The consent
  text says so.
- Provider retention terms can change. They are re-checked when the provider or model is changed in the admin UI (a confirmation dialog
  links to the provider's current terms).
