# FabricSuite kit — how it applies to Sonstellation

Phase 0 deliverable (brief §8: *"Summary of the FabricSuite rules and kit as they apply here, plus any conflicts with this brief"*).

- **Kit version read:** `fabric-suite-rules@e0405e6` (plugin snapshot, local copy
  `G:/PERSONAL/REPOS/ClaudePersonalSkillKit/plugins/fabricsuite/kit`). The brief's `S:\fabric-suite` does not exist on this machine; the
  Azure DevOps repo was not read. **Assumption:** the snapshot equals the kit's `main` at that hash.
- **Standing:** Sonstellation is not a FabricSuite product (user, 2026-12-04). The kit is the **house style** for how we work and for the .NET
  backend; its Blazor/Radzen frontend, SQL Server data layer, suite branding and suite identity do not apply. Decisions D-01…D-16 are in `CLAUDE.md`.

Legend: ✅ applies as written · 🔧 applies, adapted (how) · ❌ does not apply (why) · ⚠️ conflict with the brief (resolution, decided by the user).

## Rule by rule

| Rule | Subject | Status | How it applies here |
|---|---|---|---|
| 00 | Working rules | 🔧 | Open topics at session start, *CONTINUE HERE* note, ask-don't-guess, scratch tools, definition of done (adapted: Playwright instead of headless Edge + Blazor; no help/manual updates). **⚠️ Secrets in `appsettings.json` and git** conflicts with NFR-05 and the user's global rules → **D-08 hybrid** (env/Key Vault + encrypted admin UI). British English for UI/docs ✅, but API/code American (**D-14**). "Generic for the suite?" question: not asked by default, since this is not a suite product — but a generic finding may still be offered to the kit. |
| 01 | Stack | 🔧 | Kept: .NET 10, C# latest, `Nullable`, xUnit, ArchUnitNET, `dotnet-ef` as local tool, Quartz.NET, `NuGetAuditMode all` (stricter than the kit's `direct`, ADR 0013), pinned packages, "comments explain why", GUID keys outward, `EnsureCan…` as first statement of mutating services. **⚠️ Not kept** (D-15): Blazor Server, Radzen, SQL Server, Microsoft.Identity.Web, OpenIddict, puppeteer-core. Class prefix: none needed (namespaces `Sonstellation.<Module>`); CSS prefix: n/a (Tailwind + tokens). |
| 02 | Architecture | 🔧 | **⚠️ Three databases (System / Acceptance / Production)** → **D-15**: one PostgreSQL database with a schema per module (`catalog`, `ingest`, `search`, `paths`, `narration`, `personal`, `admin`), RLS on `personal`; environments dev/test/prod are deployments, not databases. Kept: required connection settings checked at start-up and logged without password; idempotent start-up migration; `IDbContextFactory`; retry on failure via execution strategy; GUID keys (MBIDs are GUIDs); Data Protection with a purpose per secret kind for admin-entered secrets (D-08); pipeline order (forwarded headers → exception handler → problem details → HTTPS → auth → rate limiter). Not kept: workspaces, promotion, the FlowFabric processing library, certificate-protected key ring on IIS (revisit at hosting). |
| 03 | Sign-in and access | ❌ / 🔧 | The shared FabricSuite Entra app, member rule, rights matrix, invitations and user list do not apply (consumer product) → **D-03 Keycloak** behind an OIDC port. Kept: access enforced **three times** (UI, endpoint policy, domain/service check) and access changes taking effect at the next request. |
| 04 | Session lock and resume | ❌ | Inactivity lock, *Lock now*, *Continue where you left off?* are B2B-suite features. The URL is the resumable state (FR-070). |
| 05 | Profile and settings | 🔧 | A user setting for language (D-06) and theme if needed; no PWA offer, no Microsoft photo. |
| 06 | Layout and branding | ❌ | No FabricSuite header, sidebar card, watermark or backdrop. Own visual direction (brief §6.2, D-12). |
| 07 | UI rules | 🔧 | Principles kept where they are not Radzen-specific: named progress steps for long operations, unsaved-changes guard on notes, exact button names in docs. |
| 08 | Grids | 🔧 | Only for the list view (FR-100) and the admin UI; implemented with the frontend stack, not Radzen. |
| 09 | Help system | 🔧 | **Applies since D-55** (2026-12-06), adapted: `/help` in the Next.js app with How-to (Playwright screenshots, one dark theme), a guide per function, Your account, Administration, Architecture, Glossary (built from `docs/Terminology.md`), Release notes, search and print; en/nl. No FabricSuite branding, no Blazor `HelpShell`. |
| 10 | About, introduction, quotes | ❌ | No Galactic Core introduction, no Yoda, no episode number. |
| 11 | ODS / history / audit | 🔧 | The SQL Server implementation (temporal tables, triggers, `df_` columns, fingerprints) does not transfer. Kept as **principles**: (a) "a change that changes nothing makes no version"; (b) who/when stamped by the data layer from an injected actor, never by page code; (c) every change of **personal data** and **admin settings** has history + audit (who, when, action, no values in audit); (d) the **source graph** gets lineage instead: `import_run_id`, `source`, `source_record_id`, `valid_from/valid_to` on every relation (R-02) and desired-state ingest (R-03). Postgres design in the graph-store ADR. |
| 12 | Release notes and manuals | 🔧 | **Revised by D-55**: `release.md` + `release.nl.md` (New / Improved / Fixed); PDF User Guide and Administration Guide from the help pages at the first version bump and every bump after. Version bumps only when the user asks. |
| 13 | Testing | 🔧 | Kept: xUnit, a test factory around `WebApplicationFactory`, throwaway databases per test run, external services stubbed per host, ArchUnitNET architecture tests (domain free of infrastructure; modules only through their public contracts; AI SDKs only inside their adapters), opt-in tests with real volumes. **Changed** (D-15): Testcontainers PostgreSQL instead of LocalDB; Playwright + axe instead of puppeteer-core + Edge. **Added by the brief:** tiers (Critical/Standard/Low), MC/DC-style design and mutation testing (Stryker.NET) for Critical, determinism and idempotency tests, k6 performance tests. |
| 14 | API, connections, AI assistant | 🔧 | Kept: problem details on every error, rate limits, no int ids, OpenAPI + Scalar, examples on query parameters, API keys only as hashes if ever needed. **⚠️ Code-first vs brief's contract-first** → **D-16 code-first**, committed `contracts/openapi.json`, CI drift check. Kept from *Settings of another service are entered on a screen*: external-service credentials in the admin UI (FR-110, D-08). Kept from *the AI assistant*: AI proposes, deterministic code checks, the user decides; reasoning levels as configuration. **⚠️ "never data values in a prompt"** → see rule 16. Not used: OpenIddict client credentials, webhook providers, connection promotion. |
| 15 | Feature patterns | 🔧 | Possibly useful: *Demo generator* (a seeded demo map for screenshots/E2E), *Export* (formal, built in memory — applies to the Obsidian ZIP, FR-096). The rest (promotion, change plan, T-SQL editor, expression editor) does not apply. |
| 16 | Security checklist | 🔧 | Kept: secrets never printed/logged/returned; stored secrets encrypted, write-only ("empty = keep"); antiforgery/CSRF on cookie-authenticated writes; parameterised SQL, identifiers from metadata only; upload limits (vault re-import FR-097); outbound calls with time-outs, no credentialed redirects; logs name the call and status, never tokens or values. **⚠️ "AI: never data values in a prompt"** → **D-13**: public source data may go into prompts; personal notes only with explicit consent (FR-111); a field allow-list in the prompt builder, tested at Critical tier. |
| 17 | Engines (hard rules) | 🔧 | **Quartz.NET** ✅ for anything time-based (replication-packet ingest, cache warm-up) with `[DisallowConcurrentExecution]`, cron from configuration (empty = off, invalid = start-up fails), never at start-up, a **database lock** (Postgres advisory lock instead of `sp_getapplock`, released explicitly), runs recorded. **State machine** ✅ for ingest runs (`ImportRun`: Requested → Processing → Completed / Failed, transitions logged, restart recovery) and narration jobs if they become long-running. **TagBites** ❌ n/a: there are no user-written expressions; NL questions become a JSON query object validated against `query-schema.json` (AI-04), not an expression. |
| 18 | Memory and large jobs | ✅ | Stream the dumps (never buffer), dispose everything, a `MemoryRelease.AfterLargeJob` call after each import step, the opt-in memory test on a real import. |
| 19 | Search | 🔧 | Technique choice by business case kept. MusicBrainz has ~2.5 M artists, so **in-memory fuzzy search (technique D) is excluded** by the rule itself ("only for a bounded set"). PostgreSQL full-text + `pg_trgm` (brief §6.1) behind a search port; the kit's name preparation (accent folding, skeleton) and scoring ideas can be reused. ADR. |
| 20 | Brand | ❌ | No FabricSuite / Galactic Core branding. Name **Sonstellation** (D-04). |
| 21 | Languages | 🔧 | English + Dutch from the first screen ✅; one term per concept in `docs/Terminology.md` ✅; **semantic message ids instead of the English text as key** (ADR 0012, chosen by Claude — open to change; typed keys + an en/nl key-parity check); API English only ✅. **⚠️ Dutch number/date notation in both languages** → **D-06**: notation follows the chosen language. |
| 22 | DB2 sync | ❌ | Not relevant. |

## Conflicts between the brief and the kit — resolutions

All decided by the user on 2026-12-04.

| # | Brief | Kit | Resolution |
|---|---|---|---|
| C1 | Secrets in a secret store (NFR-05) | 00: `appsettings.json` in git | D-08 — hybrid; brief wins |
| C2 | PostgreSQL, dev/test/prod | 01/02: SQL Server, three databases; 13: LocalDB | D-15 — brief wins |
| C3 | Next.js frontend | 01/06/07: Blazor Server + Radzen | D-15 — brief wins |
| C4 | Entra External ID (assumed) | 03: one shared FabricSuite Entra app | D-03 — Keycloak (neither) |
| C5 | Narration grounded in source text (AI-02) | 16: no data values in prompts | D-13 — public data allowed; personal notes with consent (FR-111) |
| C6 | Contract-first OpenAPI | 14: code-first | D-16 — **kit wins** (code-first + committed spec + drift check) |
| C7 | `/neighborhood` | 00: British English | D-14 — UI British, API/code American |
| C8 | UI NL + EN | 21: Dutch notation in both | D-06 — notation follows the language |
| C9 | Playwright + axe | 13: puppeteer-core + Edge | D-15 — brief wins |
| C10 | Name *Music.Fabric* | 20: "…Fabric" = FabricSuite brand | D-04 — **Sonstellation** |

## What we reuse from the kit's reference code

**Assumption:** the reference code is C#/SQL Server, so it is a pattern to follow, not something to copy as is.

| Reference | Use |
|---|---|
| `reference/database-lock/` | Pattern for the Postgres advisory-lock version (explicit release; the "released for another session" test). |
| `reference/memory-release/` | `MemoryRelease.cs` almost as is; the opt-in memory test. |
| `reference/architecture-tests/` | Structure of `ArchitectureTests.cs` (one loaded architecture, one `[Fact]` per rule with `Because`). |
| `reference/connection-settings/` | Pattern for external-service secrets entered on a screen, encrypted and write-only (FR-110). |
| `reference/fuzzy-search/` | Name preparation (accent folding, skeleton) and scoring ideas for search ranking; not the in-memory index. |
