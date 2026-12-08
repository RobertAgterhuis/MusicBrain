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

## Amendment (2026-12-05, slice 2.2): as built

- **Port.** `ICredentialStore` is `GetAsync(kind) → Secret?`, `GetStatusAsync()`, `SetAsync(kind, Secret, AuditEntry)` and
  `ClearAsync(kind, AuditEntry)`. The audit row is written in the same transaction as the change.
- **Write rules.** "Empty keeps" and "the same value is a no-op" are rules of `AdminService` (Application), not of the store.
- **Kinds.** `anthropic`, `openai-compatible`, `spotify`, `youtube`, `discogs`, `lastfm`. Each uses its own purpose
  `Sonstellation.Credentials.{Kind}.v1`.
- **Ciphertext that no longer decrypts** (lost key ring) reads as "not set" and logs the kind only. It must be re-entered.
- **Key ring.** It lives in `admin.data_protection_key` (`PersistKeysToDbContext<AdminDbContext>`, application name `Sonstellation`). It is
  certificate-protected when `DataProtection__CertificatePath` (and `DataProtection__CertificatePassword`) are set. Production refuses to start
  without them; Development logs a warning.
- **Migrations.** The `admin` schema has its own migrations history (`admin.__ef_migrations_history`). `Sonstellation.Ingest migrate` applies
  it, so there is still one migrator.
- **Tests.**
  - The contract test `WriteOnlyContractTests` checks that no schema reachable from a response has a `value` property.
  - The integration test checks that the secret appears in no response body, no captured log line, and not in the database as plain text.
  - `Secret` is in the Stryker scope.
- **Security review (2026-12-05) changed three things:**
  - The openai-compatible key is bound to its endpoint. A changed base URL clears the key (audited), so a stored key never follows to a new
    host. Plain http is allowed only on loopback.
  - An unprotected key ring is allowed in **Development only**, not in every environment except Production.
  - Two simultaneous first saves of one credential no longer fail with a 500.
- **Open after the review, recorded here:**
  - The hint (last 4 characters) is stored unencrypted. ADR 0009 shows it, so this was accepted.
  - An admin can still point the endpoint at an internal https host (SSRF). The adapter slice (2.3) adds an outbound allow-list check.
    *Done in slice 2.3a:* only loopback or a host listed in `Ai__OpenAiCompatibleAllowedHosts` (https), no redirects (ADR 0007 amendment);
    a DNS-level check is on the BACKLOG.
  - The audit list shows the user name, not the subject; the subject is stored.
  - Request bodies on `/admin` keep the Kestrel default limit.

## Amendment (2026-12-08, slice 4.7): AI keys belong to users, not to the installation (D-57)

D-57 revises D-08 for AI: the "external-service secret entered in the admin UI" no longer includes an AI key. Every user enters their
own; the installation has none, also when self-hosted (ADR 0007, amendment 4.7).

- **Removed.** The credential kinds `anthropic` and `openai-compatible`; migration `RemoveInstallationAiKey` deletes their rows from
  `admin.credential` (irreversible: the ciphertext is gone) and strips `monthlyCapEur` and `providerDpaConfirmed` from the stored
  settings. The setup wizard's key step asks for nothing. `Narration__ClientBucketKey` left `.env.example`, Compose and the `new-env`
  scripts. No bootstrap AI key exists in any configuration file.
- **Stored.** `personal.ai_key` (one row per owner: provider, endpoint, ciphertext, hint, set time) and `personal.ai_budget`, both under
  forced row-level security on the owner, reachable only through `PersonalSession` as role `sonstellation_personal`, removed with the
  account (cascade).
- **Encrypted** with Data Protection, the same key ring, purpose `Sonstellation.OwnAiKey.v1` + owner id + provider + endpoint
  (`OwnAiKeyCipher`). Three independent guards stand between a key and the wrong caller: the query's owner filter, the RLS policy, and
  the purpose — a row copied or relabelled to another owner, provider or address does not decrypt and reads as "no key".
- **Bound to its endpoint** (rule `own-ai-key-v1`): provider, and for `openai-compatible` the base URL. After an administrator changes
  either, the stored key is *kept but unusable* (`other_endpoint`): it is never sent to the new host, the user is told so and enters a
  key again. (The installation key used to be cleared on such a change; a user's key is not the administrator's to delete.) The
  outbound allow-list of slice 2.3a still applies to every call.
- **Write-only.** Set, replace, remove; the API returns state, hint (the last 4 characters of a key of 20 or more, stored unencrypted as for admin
  credentials) and date. A key is 1 to 500 visible ASCII characters. The web form posts to a BFF route that requires the site's own `Origin`, caps
  the body at 4 KB, never echoes the key and redirects with an outcome code only.
- **Not audited in `admin.audit`** (Claude): setting or removing one's own key is not an administrative act, and the admin audit must
  not name users (NFR-06). The row's own `set_at` is the record.
- **Export and erasure.** The data export lists `ai_key` without ciphertext and hint (state, provider, endpoint, date) and
  `ai_budget`; deleting the account deletes both.
- **Never in logs, traces, exceptions or eval output.** `Secret` still renders as `***`; a provider's 401/403 body is not read; the
  integration test greps responses, captured logs, spans, the database and the export for the key.
- **A database dump** holds the ciphertext and the key ring; without the certificate that protects the key ring (required outside
  Development) the keys do not decrypt. With both, an attacker has every user's key — the same exposure the single installation key
  had, now per user. Users can revoke a key at their provider at any time.

**Found while removing the AI kinds (not changed, for the owner to decide):** nothing in the code reads the remaining admin
credentials (`spotify`, `youtube`, `discogs`, `lastfm`) — `ICredentialStore.GetAsync` has no caller besides the admin screen. They are
kept as the place for keys of later features. The user's remark that "other API keys the user must create" should also be per user
has nothing to apply to today; when a feature first needs such a key, it follows the own-key pattern above (BACKLOG).

