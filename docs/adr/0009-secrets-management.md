# 0009 — Secrets: environment for infrastructure, encrypted admin-entered secrets for external services

- **Status:** Accepted (Phase 0 gate, 2026-12-04)
- **Date:** 2026-12-04
- **Decision makers:** the user (product owner), Claude (proposal)
- **Related:** D-07, D-08, FR-110, NFR-05, ADR 0004, ADR 0007, ADR 0013, kit rules 00 (conflict C1), 02, 14, 16

## Context

- Three sources disagree (conflict C1, `docs/fabricsuite-kit-summary.md`): the brief (NFR-05: secrets in a secret store, never in code or config
  files) and the user's global instructions (never secrets in files) versus kit rule 00 (connection strings in `appsettings.json`, committed). Kit
  rule 14 adds: *settings of another service are entered on a screen*, encrypted with Data Protection, never shown again.
- The user wants **everything settable in the admin UI** (D-07) and chose the **hybrid** model (D-08).
- Hosting is **local first** (D-02); a cloud target is chosen at the Phase 1 gate.
- Kinds of secret:
  1. **Infrastructure / bootstrap**: PostgreSQL credentials, Keycloak admin and client secrets, the Auth.js session secret, the OTLP endpoint
     key (if any). Needed **before** the app can read its own database, so they cannot come from the admin UI.
  2. **External-service credentials**: Anthropic API key, OpenAI-compatible endpoint key, Spotify / YouTube / Deezer client credentials, Discogs
     and Last.fm keys. Changeable at run time by an admin (FR-110).
- Facts (Microsoft Learn): when the key ring is persisted to an explicit location, **at-rest encryption of the keys is switched off unless
  configured** ([key storage providers](https://learn.microsoft.com/aspnet/core/security/data-protection/implementation/key-storage-providers));
  a custom `IXmlRepository` can persist keys anywhere and an `IXmlEncryptor` (certificate, DPAPI, or custom) protects them
  ([key management extensibility](https://learn.microsoft.com/aspnet/core/security/data-protection/extensibility/key-management)); in containers
  keys must be persisted outside the container's lifetime
  ([default settings](https://learn.microsoft.com/aspnet/core/security/data-protection/configuration/default-settings)); keys roll every 90 days
  by default and retired keys stay usable for decryption.

## Options

### A — Hybrid (chosen by the user, D-08)
Infrastructure secrets from **environment variables** (locally a `.env` file that is git-ignored; in the cloud Key Vault references with managed
identity). External-service secrets entered in the **admin UI**, encrypted with **ASP.NET Core Data Protection** (purpose per kind), stored in
`admin.external_credential`, write-only.

### B — Everything in a secret store (Key Vault / Docker secrets), nothing in the UI
Admins change external credentials in the vault, not in the product.

### C — Kit rule 00 as written
Secrets in `appsettings.json`, committed to git.

## Evaluation

| Criterion | A — Hybrid | B — Secret store only | C — appsettings in git |
|---|---|---|---|
| Determinism | + same code path everywhere; values outside the repo | + | 0 |
| Technology independence | + env vars are universal; Key Vault only via configuration provider | − ties admin workflow to the vault product | + |
| Modularity | + one `ICredentialStore` port for external secrets | 0 | − |
| Coupling | + adapters ask the port, not the configuration | 0 | − |
| Idempotency | + re-saving the same secret is a no-op (no new version, kit rule 11) | + | 0 |
| Security | + nothing secret in git; external secrets encrypted at rest, never returned, never logged; key ring must itself be protected (open item) | ++ strongest, central rotation | −− secrets in git history forever |
| Scalability | + key ring in the shared database works for several API instances | + | 0 |
| Observability | + every change audited (who, when, which credential — never the value) | 0 changes happen outside the product | − |
| Testability | + port can be faked; encryption round-trip testable | 0 vault needed in tests | + |
| Maintainability | + rotation by an admin without a deployment | 0 rotation needs vault access | − |
| Operational complexity | 0 key ring protection to manage | 0 vault + identities | + simple, unsafe |
| TCO | + free locally; Key Vault pennies later | 0 vault from day one | + |

## Decision

1. **Option A.** No secret is ever committed. `.env` is in `.gitignore`; a committed **`.env.example`** lists every variable with an empty value
   and a comment. CI fails when a tracked file matches the secret-scan rules (GitHub secret scanning + push protection, ADR 0013).
2. **Infrastructure secrets** are read only through .NET configuration (environment provider; Key Vault configuration provider added when cloud
   hosting is chosen, with managed identity — no client secret for the vault). Next.js reads its own (`AUTH_SECRET`, `AUTH_KEYCLOAK_SECRET`) from
   the environment. Start-up fails with a clear message naming a **missing** variable, and logs a connection as `Database: <name> on <host>`, never
   with the password (kit rule 02).
3. **External-service credentials** go through the port `ICredentialStore` (`Task<Secret?> GetAsync(CredentialKind)`, `Task SetAsync(CredentialKind,
   string value, Actor)`, `Task<CredentialHint?> GetHintAsync(CredentialKind)`):
   - encrypted with Data Protection, purpose `Sonstellation.Credentials.{Kind}.v1`, application name `Sonstellation`;
   - **write-only**: the API never returns a stored value; the admin UI shows only a hint (last 4 characters of values ≥ 20 characters, nothing for
     shorter ones) and "set by … on …"; an empty field on save means *keep*;
   - every change writes an audit row (who, when, kind, action) **without** the value; a save with the same value makes no new version;
   - a `Secret` type wraps values: its `ToString()` returns `***`, it is excluded from logging/serialisation (Critical-tier test).
4. **Key ring:** persisted in PostgreSQL (`admin.data_protection_key`, custom `IXmlRepository` or the EF Core store), application name fixed
   (`SetApplicationName("Sonstellation")`). **At-rest protection of the key ring locally:** a certificate (`ProtectKeysWithCertificate`) whose PFX
   path and password come from the environment; without it, start-up in Production **fails** (never silently unprotected). Development may run
   unprotected and logs a warning. The cloud choice (Key Vault key wrapping `ProtectKeysWithAzureKeyVault` vs certificate) is an **open item** for
   the hosting decision.
5. Secrets are never printed in chat, logs, traces (span attributes), exceptions, or problem-details responses (kit rule 16).

## Consequences

- Positive: meets NFR-05 and the user's rule; admins rotate external credentials without a redeploy (D-07).
- Negative: losing the key ring (or its protecting certificate) makes stored external credentials unreadable — they must then be re-entered.
  Runbook: back up the certificate; the credentials themselves are re-enterable, so no data loss beyond that.
- Follow-up: `docs/runbooks/secrets.md` (Phase 0 skeleton): variables, rotation, what to do after a leak (rotate at the provider first).
- Follow-up: tests — encryption round-trip, write-only API contract (no `value` field in any response schema), hint rules, audit without values,
  `Secret.ToString()`.

## Known limitations

- Locally, `.env` is a plaintext file on the developer's disk; acceptable for development only.
- Data Protection keys are symmetric and shared by all API instances; a compromised database **plus** the protecting certificate exposes the
  external credentials.
- Key-ring protection for the cloud is not decided yet (open item, hosting gate).
