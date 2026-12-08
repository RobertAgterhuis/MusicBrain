# 0004 — End-user authentication: Keycloak behind an OIDC port

- **Status:** Accepted (Phase 0 gate, 2026-12-04)
- **Date:** 2026-12-04
- **Decision makers:** the user (product owner), Claude (proposal)
- **Related:** D-03, D-07/FR-110 (admin role), FR-090, FR-111, NFR-05, NFR-06, ADR 0001, ADR 0009, ADR 0005, kit rules 03 and 16

## Context

- Exploring the graph (Phases 1–2) is **anonymous**. Sign-in is needed for the personal layer (Phase 3: maps, trails, notes, personal links, tags,
  playlist export) and for the **admin UI** (FR-110, Phase 2).
- The user chose **Keycloak, self-hosted** (D-03) over Entra External ID, Auth0/Clerk or deferring. The brief requires the provider to sit
  "behind an abstraction" (FR-090).
- The FabricSuite kit (rule 03) uses one shared Entra app with a rights matrix and invitations; that model is for business users and does not apply
  (`docs/fabricsuite-kit-summary.md`). Kept from rule 03: access is enforced **three times** (UI, endpoint policy, domain check).
- Facts: Keycloak is open source under the Apache License 2.0; the current stream at the time of writing is 26.8.x (26.8.2, November 2026, a
  security release) ([release notes](https://www.keycloak.org/2026/11/keycloak-2682-released)). Auth.js has a first-party Keycloak provider
  configured with `AUTH_KEYCLOAK_ID`, `AUTH_KEYCLOAK_SECRET`, `AUTH_KEYCLOAK_ISSUER` ([authjs.dev](https://authjs.dev/getting-started/providers/keycloak)).
- **Assumption:** Auth.js v5 (`next-auth@5`) may still carry a beta tag when we pin it; this is checked when the version is pinned (ADR 0013).
- The frontend is Next.js App Router with server components (ADR 0005); the API is ASP.NET Core on .NET 10 (ADR 0001). The brief forbids
  **business logic** in the Next.js server layer; session handling is transport, not business logic.

## Options

### A — Next.js as a thin BFF with Auth.js; the API validates JWT access tokens
Next.js runs the OIDC authorisation-code flow with PKCE (confidential client) through Auth.js. Tokens live **server-side** in an encrypted,
`HttpOnly`, `SameSite=Lax` session cookie; the browser never sees an access token. Server components and route handlers attach the access token
when they call the API. The API is a pure **resource server**: `AddAuthentication().AddJwtBearer()` validating issuer, audience, signature (JWKS),
lifetime.

### B — Browser SPA public client (PKCE) with tokens in the browser
`oidc-client-ts` in client components; the browser holds the access token and calls the API directly.

### C — The ASP.NET Core API as BFF (cookie + OIDC handler), Next.js proxies
The API runs the OIDC flow and issues its own cookie; Next.js forwards the cookie to the API for server-side rendering.

## Evaluation

| Criterion | A — Next.js BFF + JWT API | B — SPA tokens in browser | C — API as BFF |
|---|---|---|---|
| Determinism | + realm exported as code; token validation is pure | + same | + same |
| Technology independence | ++ API only knows OIDC/JWT; any OIDC provider (Entra External ID, Auth0) swaps by configuration | + standard OIDC, but library-specific browser code | + standard OIDC in .NET |
| Modularity | + auth in one frontend module (`lib/auth`) and one API module (`Identity`) | 0 token handling spread over client components | 0 API mixes resource server and session concerns |
| Coupling | + frontend ↔ API through a bearer token only | − every client component depends on token state | − Next.js SSR depends on API cookies (same-site constraints) |
| Idempotency | 0 n/a | 0 n/a | 0 n/a |
| Security | ++ no tokens in the browser (XSS cannot steal them); CSRF limited to Next.js routes with SameSite + Auth.js CSRF token | −− access tokens reachable by XSS; refresh tokens in the browser discouraged | + no tokens in the browser, but cross-origin cookie forwarding is easy to get wrong |
| Scalability | + stateless API; session in an encrypted cookie | + stateless | 0 API carries sessions |
| Observability | + one place to log sign-in events; trace context passes through | 0 | + |
| Testability | + API tests mint tokens with a test signing key; frontend mocks `getAccessToken()` | 0 browser token flows are harder to test | 0 |
| Maintainability | + Auth.js is widely used; one adapter file | 0 | 0 two session systems to understand |
| Operational complexity | 0 Keycloak container + its database | 0 same | 0 same |
| TCO | + no licence cost; Keycloak hosting only | + same | + same |

## Decision

1. **Option A.** Next.js is a thin BFF for authentication only (Auth.js, Keycloak provider, authorisation code + PKCE, confidential client).
   Tokens are kept server-side in the encrypted session cookie; **no access or refresh token is ever exposed to browser JavaScript**.
2. The API is an **OIDC resource server only**: JWT bearer validation of `iss`, `aud` (`sonstellation-api`), signature via JWKS, `exp`/`nbf`
   with ≤ 60 s clock skew. The API has **no Keycloak-specific code**; the provider is configuration (`Authentication:Authority`, `Audience`).
3. **Port:** in the backend, the application layer depends on `ICurrentUser` (`UserId? Id`, `bool IsAdmin`, `string? Locale`) — never on
   `ClaimsPrincipal`. An adapter maps OIDC claims (`iss` + `sub` → `User`, first sign-in creates the `User` row, ADR 0011/NFR-06 data minimisation:
   no e-mail stored by default). In the frontend, all token access goes through one module `lib/auth/session.ts`.
4. **Admin role (FR-110):** a Keycloak realm role `sonstellation-admin`, mapped into the access token as `roles`; API policy `AdminOnly` requires it.
   Admin endpoints live under `/api/v1/admin/*`.
5. **Access enforced three times** (kit rule 03): UI hides admin and personal features; endpoint policies (`AdminOnly`, `SignedIn`); domain checks
   (owner scoping, ADR 0002/RLS) as the first statement of every mutating use case.
6. **Realm as code:** the realm (clients, roles, mappers, social IdPs, password policy, token lifetimes) is a versioned JSON export in
   `infra/keycloak/realm-sonstellation.json`, imported at start-up in Docker Compose (`--import-realm`). Client secrets are **not** in the file
   (ADR 0009: injected from the environment).
7. **Local:** Keycloak 26.8.x (exact patch pinned by image digest, ADR 0013) runs in Docker Compose with its own PostgreSQL database
   (`keycloak` database, separate from the product database).
8. Token lifetimes: access token 5 minutes, refresh handled by Auth.js server-side; sign-out ends the Keycloak session (RP-initiated logout).

## Consequences

- Positive: switching to Entra External ID or Auth0 later is a configuration change plus a realm-equivalent setup; the API and domain are unaffected.
- Positive: anonymous exploration needs no auth at all; Phase 1 can ship without Keycloak running.
- Negative: we operate Keycloak (patching — security releases are frequent, backups, its database). Mitigation: pinned image, Dependabot for the
  image tag, runbook `docs/runbooks/keycloak.md` (Phase 2).
- Negative: Next.js server components that call authenticated endpoints must go through `lib/auth/session.ts`; a lint rule (no direct `fetch` to
  `/api/v1/me` or `/api/v1/admin` outside the API client) enforces it.
- Follow-up: Critical-tier tests (brief §7) for the `AdminOnly` policy and owner scoping (MC/DC: valid token × role present × owner match);
  integration tests mint JWTs with a test key; one Playwright journey signs in against the real Keycloak container.

## Known limitations

- Social login (Google, Apple, Microsoft) needs app registrations at those providers; not set up in Phase 0.
- Keycloak's own UI (login pages) must be themed and translated (EN/NL) separately; a basic theme is Phase 3 work.
- **Assumption** to verify when pinning: Auth.js v5 stability and its refresh-token handling with Keycloak (community reports one Docker networking
  issue: issuer URL must be reachable both from the browser and from the Next.js container — use the same host name in both).

## Amendment (2026-12-05, D-29): openid-client instead of Auth.js; backend as built

- **Web tier library.** The assumption above was checked when pinning: Auth.js v5 is still a beta (`next-auth@5.0.0-beta.32`; stable is
  4.24.x). The user chose **`openid-client` v6** (6.9.1, OpenID-certified relying party) with a small session module of our own: authorisation
  code + PKCE, refresh and RP-initiated logout, and tokens in an encrypted `HttpOnly`, `SameSite=Lax` cookie (sealed with `jose`). Decision 1
  otherwise stands: no token ever reaches browser JavaScript, and all token access goes through `lib/auth/session.ts`. Because this is
  security-sensitive code of our own, it gets its own security review. The `AUTH_*` environment names are kept.
- **Backend (slice 2.2):**
  - `AuthenticationSetup` validates issuer, audience, signature, lifetime (60 s skew) and `exp` presence, with `MapInboundClaims = false`.
    It has no provider-specific code.
  - Without `Authentication__Authority` every token is refused, so the anonymous catalog keeps working without Keycloak.
  - Metadata over http is allowed only in Development or when `Authentication__RequireHttpsMetadata=false` is set explicitly.
  - `AdminPolicy` is a pure predicate (authenticated × exact `sonstellation-admin` in `roles`), tested condition by condition.
  - `ICurrentUser` gained `Name` (`preferred_username`). It is used only as the "who" in the admin audit (FR-110); no e-mail is read.
  - `AdminService` re-checks the role as the first statement of every use case (decision 5, third enforcement).
- **Docker Compose:** `KC_HOSTNAME_BACKCHANNEL_DYNAMIC=true`. The API container then fetches JWKS from `http://keycloak:8080`, while tokens
  keep the browser-facing issuer `http://localhost:8081/...` (the known limitation above).


## Amendment (2026-12-05, slice 2.2b): web tier as built

- **Flow.** `GET /api/auth/login` starts authorisation code + PKCE (S256) with `state` and `nonce`; these and the sanitised `returnTo` sit in a
  separate sealed cookie (`sst_login`, 10 min). `GET /api/auth/callback/keycloak` exchanges the code with openid-client (state, nonce, PKCE
  and the ID token checked by the library) and writes the session. Errors are answered as problem+json without provider details; the server
  log gets only the error class and the OAuth error code (`authFailure`).
- **Session cookie.** `sst_session.0..4`: access, refresh and ID token sealed with JWE `dir`/`A256GCM`; the key is HKDF-SHA-256 from
  `AUTH_SECRET` with a purpose per cookie kind (`session-v1`, `login-v1`), so one cannot be replayed as the other. `HttpOnly`, `SameSite=Lax`,
  `Secure` when `AUTH_URL` is https, 10 h (the realm's SSO maximum). Chunked because Keycloak tokens exceed one 4 KB cookie.
- **Refresh.** Server components cannot write cookies, so `proxy.ts` refreshes the token on a page load of `/[locale]/admin` within 60 s of
  expiry and answers 303 to the same URL; server actions refresh themselves. A refused refresh ends the session.
- **Sign-out.** `POST /api/auth/logout` (same-origin `Origin` required) clears every chunk and answers a small page that continues to the
  end-session endpoint with `id_token_hint` (RP-initiated logout). Not a 303: CSP `form-action 'self'` also governs redirects after a form
  post, and widening it to the provider is not needed for this.
- **Three-times enforcement (decision 5):** the admin page only renders the form for the role (UI), the API policy `AdminOnly`, and
  `AdminService.RequireAdmin()`. The UI check reads the role from the access token for display only.
- **Realm as code fixed.** The realm file listed its own `clientScopes`, which made Keycloak skip its built-in scopes (`basic`, `profile`,
  …): sign-in answered `invalid_scope`, and access tokens would have carried no `sub` (Keycloak 25+ puts it in `basic`). The audience and
  `roles` mappers now sit on the `sonstellation-web` client; its default scopes are `basic`, `profile`, `web-origins`, `acr`. An existing
  local realm is not re-imported (`IGNORE_EXISTING`): delete it and restart Keycloak, then run `infra/keycloak/provision-dev-users.sh`.
- **Local users.** `provision-dev-users.sh` (idempotent, development only) creates `e2e-admin@example.invalid` (role `sonstellation-admin`)
  and `e2e-user@example.invalid` (no role); passwords from `.env` (`E2E_ADMIN_PASSWORD`, `E2E_USER_PASSWORD`), passed to `kcadm` through
  the environment, never as arguments. It also re-applies the client's redirect URIs (port 3000 and the Playwright port 3100).
- **Security review (sub-agent, 2026-12-05), fixed:**
  - *H-1 open redirect:* `safeReturnTo` checked the raw input but returned the normalised path, so `/.//evil.example` became
    `//evil.example`. The normalised path is now checked too; the bypass payloads are unit tests.
  - *M-1:* the proxy matcher had lost an escape (`\.` instead of `\.`), so the proxy (refresh and next-intl) skipped every locale page.
    A unit test now reads the literal from `proxy.ts` and checks it (mutation-checked).
  - *M-2:* two tabs refreshing with the same rotated refresh token signed the visitor out. `refreshOrKeep` keeps a session whose access
    token is still valid when a refresh is refused.
  - *Low:* the refresh redirect is built on `AUTH_URL` (not the internal host); `AUTH_URL` must be https unless it is localhost, and on
    https the cookies are `__Host-` prefixed (no cookie tossing from a sibling subdomain); the login cookie is also cleared on a failed
    callback; refused refreshes are logged (error code only); admin calls forward the vouched client address for rate limiting (NFR-05).
- **Accepted (known limitations):** the `id_token_hint` appears in the sign-out page and Keycloak's history (standard for RP-initiated
  logout); a stolen session cookie stays usable until the Keycloak session ends (idle 30 min, at most 10 h), because the cookie session has
  no server-side revocation list; `AUTH_SECRET` has no key rotation yet (a rotation changes every session key and signs everyone out). These
  are on the BACKLOG for the hosting decision (D-20).

## Amendment (2026-12-06, slice 3.1): accounts for every user (FR-090, D-36)

- **Policy `SignedIn`** (validated token of any user) on the `/api/v1/me` group; the use case then resolves the account (`ICurrentUser` now
  also carries `Issuer`). `GET /api/v1/me` answers `{ id, createdAt, isAdministrator }`; the first signed-in call creates the account in
  `personal.user_account` from issuer and subject only (NFR-06: no name, no e-mail). The OIDC callback calls it once, best effort (3 s), so
  the account exists from the first sign-in; a failure never blocks sign-in.
- **Owner scoping in the database:** see the domain model (personal layer) — forced row-level security, reached only through
  `PersonalSession` with `SET LOCAL ROLE sonstellation_personal`. Decision (Claude, 2026-12-06): the role switch per transaction rather than a
  second login for the API now, because locally the API connects as the image's superuser and a second login means a new secret in every
  environment; a least-privilege login for the whole API is on the BACKLOG for the hosting decision (D-20).
- **Registration off (D-36):** `registrationAllowed: false` in the realm file; `provision-dev-users.sh` re-applies it (and the en/nl login
  pages) to an existing local realm. The admin creates accounts in the Keycloak admin console.
- **Login pages in the page's language (D-06):** the login request carries `ui_locales` (`nl` when sign-in starts on a `/nl` page, else `en`).
- **Header:** every page shows sign in / signed in as … / Admin (admins only) / sign out. The status comes from `GET /api/account` in the web
  tier (sealed cookie only, `private, no-store`, never a token), fetched by the browser so the static landing pages stay static.

## Amendment (2026-12-06, slice 3.2): a read-only share link without an account (D-41)

- `GET /api/v1/shared/maps/{token}` is the only anonymous endpoint that reads personal data. The token is the authorisation: 128 random bits
  from the operating system's generator (`ISecretGenerator`), checked for shape before any query, then matched by the database policy
  `map_shared_read` (the API session sets `app.share_token`; nothing else of the owner is visible). The answer has `Cache-Control: no-store`
  (a revoke works at once), `X-Robots-Tag: noindex` and `Referrer-Policy: no-referrer`; the web page adds the same as metadata.
- The owner's map routes stay behind the `SignedIn` policy; another person's map answers 404, never 403, so map ids reveal nothing.
- The web tier's personal BFF routes (`/api/me/trail`, `/api/me/maps`) accept same-origin requests only (`Sec-Fetch-Site`) and use the
  session cookie's token server-side; the map pages use server actions (origin checked by Next.js). `proxy.ts` refreshes tokens on `/me` and
  `/map` page loads, as for the admin screen.
- Security review (sub-agent, slice 3.2), fixed: the token was stored in traces (`url.path` of the API span; the page path and fetch URL in
  the web tier) — now replaced by `{token}` in the API (`EnrichWithHttpRequest`) and in a web span processor before export; the shared read
  has its own rate-limit window (`RateLimiting:SharedPermitPerMinutePerIp`, default 60 per minute per address) because each read expands
  the map's relations.


## Amendment (2026-12-07, slice 4.6): the Playwright redirect is a developer's, not the realm file's

Found by the clean-install rehearsal: `realm-sonstellation.json` allowed `http://localhost:3100` (the Playwright server) as redirect URI,
web origin and post-logout redirect of `sonstellation-web`, so every installation accepted a redirect to a port it never runs.

- The realm file now names only `SONSTELLATION_PUBLIC_URL` (from `Site__PublicUrl`).
- `infra/keycloak/provision-dev-users.sh` (development only) adds the three port-3100 entries with `kcadm`: it reads what the client
  allows, adds an entry only when it is missing, and removes nothing. This replaces the earlier behaviour of overwriting the lists with
  ports 3000 and 3100, which also discarded a public address other than `localhost:3000`.
- Verified on a throwaway Keycloak 26.8.2 (own Compose project): a fresh import has no 3100 entry; after the script exactly one of each;
  a second run changes nothing.
- **Known limitation:** a realm that was imported earlier keeps its 3100 entries (the import skips an existing realm). On an installation
  made before this change, remove them by hand in the Keycloak admin console (client `sonstellation-web`) or re-create the realm.

## Amendment (2026-12-08, slice 4.8): Sign-in wall (D-58)

Owner decision D-58: *a sign-in wall for the whole app, with shared-map links and the help pages open*. Accounts stay by invitation
(D-36). This revises decision 5 for the web tier ("UI hides … personal features" assumed an anonymous visitor could explore) and the
slice 3.1 note that the landing pages are static for everyone.

### Requirements

- Every page and every BFF route of the web tier needs a valid session, decided in one place, deny by default.
- Open without a session: shared maps (D-41), the help, first-run setup (its own loopback rules, `setup-access-v3`, unchanged and in
  front), the sign-in routes, `goodbye`, health, static assets.
- A page without a session leads to a sign-in screen and comes back to the page asked for, query string intact (FR-070), with no open
  redirect. A BFF route answers `401` problem+json, never a redirect.
- An expired session whose refresh fails is no session. Nothing of the catalogue is fetched or rendered for a visitor the wall refuses.
- The API is unchanged.

### Decisions

1. **Rule `sign-in-wall-v1`, one pure classifier** (`frontend/src/lib/wall.ts`, used only by `frontend/src/proxy.ts`):
   `classify(method, path) → open | entry | session` × `page | api | asset`. A path must be **plain** — ASCII, no `%`, `\`, `;`, empty or
   dot segments, no trailing slash — and match an exact pattern of the open list, or it needs a session. The open list is closed by a
   unit test that walks `src/app`: a new page or route handler fails the test until someone classifies it.
   *Alternatives not taken:* a check in every page and route handler (the 4.7 state: easy to forget one, and the page's data is
   fetched before the check); a matcher that lists the protected paths (allow by default).
2. **Open, exactly** (`[l]` = `/en` or `/nl`, optional where next-intl redirects):
   | What | Paths | Methods |
   |---|---|---|
   | Help | `[l]/help`, `[l]/help/<page>`; pictures `/help/(en\|nl)/<name>.png` | GET, HEAD |
   | Shared map | `[l]/shared/<22-character token>` | GET, HEAD |
   | Setup | `[l]/setup`; `/api/setup/<segments>` | GET, HEAD; all (the setup gate decides, and answers 404 once completed) |
   | Sign-in | `/api/auth/login`, `/api/auth/callback/keycloak` (GET); `/api/auth/logout` (POST); `[l]/sign-in` | as listed |
   | After deletion | `[l]/goodbye` | GET, HEAD |
   | Who am I | `/api/account` | GET |
   | Health | `/api/health` | GET, HEAD |
   | Files | `/_next/static/…`, `/favicon.ico`, `/icon.svg`, `/robots.txt` | GET, HEAD |
   | Entry | `/` (language redirect), `/en`, `/nl` — two faces, decision 3 | GET, HEAD |

   Closed although they look harmless: `/_next/image` (the optimiser fetches a local URL server-side, outside the proxy; help pictures
   are served unoptimised and `images.localPatterns` is empty), `/api/additions` (the sign-in screen does not show the notice; the hook
   asks only when signed in), and **any other method on an open page** (a server action can be posted to any page).
3. **The entry has two faces.** Without a session `/en` and `/nl` are rewritten to `[l]/sign-in`: the same sky and title as design 01,
   one *Sign in* action, "accounts are by invitation", a link to the help, the language switch and the attribution footer. No search
   box, no Try chips, no named-artist links, **no catalogue counts** (they describe what is behind the wall, and need an API read).
   With a session the entry is the landing as before. Both answer `Cache-Control: private, no-store`.
   *Alternative not taken:* redirecting to a separate `/sign-in` address — the entry address would then never show the product's name
   to a search index, and every bookmark of the start page would bounce.
4. **The way back.** A refused page is redirected (307) to `[l]?returnTo=<path and query>`; the router's `_rsc` parameter is dropped.
   The screen's action and the header's sign-in link carry it to `/api/auth/login`, which already seals a checked `returnTo` in the
   login cookie. The check is `safeReturnTo` (moved to `lib/auth/return-to.ts`, unchanged: a path on this site, checked again after URL
   normalisation; no `//`, `\` or control characters, at most 512 characters); the sign-in screen additionally (`entryReturnTo`) takes
   only a plain path and refuses its own addresses and `/api`, `/_next`. A signed-in visitor who opens `[l]?returnTo=…` or `[l]/sign-in`
   is sent on. The language switch on the sign-in screen keeps the page and swaps its language prefix.
5. **`/api/account` stays open and answers `200 {"signedIn": false}`** without a session. It reads nothing but the caller's own cookie,
   every header asks it, and a 401 on every open page (help, shared map, sign-in screen) would be noise in the console and in
   monitoring. *Alternative not taken:* 401 like the other routes.
6. **Session upkeep for every request** (replaces "`proxy.ts` refreshes tokens on admin / `/me` / `/map` page loads" and its
   303-to-the-same-URL): for each request behind the wall the proxy reads the sealed cookie and, inside the 60-second margin, refreshes
   — **once per refresh token in this process** (`lib/auth/upkeep.ts`: single flight, the result remembered for at most 90 seconds).
   The realm rotates refresh tokens (`revokeRefreshToken`), and one page load is several parallel requests with the same cookie:
   without this all but one would be refused. The refreshed cookie is put on the request going on (so the page or route handler reads
   the new session) and on the response. Refresh refused by the provider (`invalid_grant`): the session is kept while its access token
   is valid, then it is no session and the cookie is cleared. Provider unreachable: the same, but the cookie stays.
7. **Headers.** Behind the wall and on every answer of the wall: `X-Robots-Tag: noindex, nofollow`; pages and redirects
   `Cache-Control: private, no-store` (BFF routes keep their own `no-store` / `private`). `robots.txt` allows the two entry addresses
   and the help, and disallows the rest. The 401 is the same body for every path (`Sign in first.`), so it tells nothing about what
   exists. CSP and `form-action 'self'` are unchanged.
8. **No switch to turn the wall off.** A development or test flag would be the one line that opens an installation.
   The e2e suite signs in instead (below).
9. **e2e runs signed in** (`frontend/e2e/fixtures.ts`): a role option (`user` default, `admin`, `leaver`, `anonymous`), one real Keycloak
   sign-in per role **per Playwright worker**, saved in `e2e/.auth/` (git-ignored) and checked before each test.
   *Deviation from the brief's "sign in once per role in a global setup":* with rotating refresh tokens six workers cannot share one
   saved session — the first refresh by one worker spends the token the others hold. Global setup only empties the folder.

### Security review (self-review, 2026-12-08)

Probed on a throwaway stack, each also a test (`frontend/test/wall.test.ts`, `frontend/e2e/wall.spec.ts`):

- Case (`/EN/admin`, `/API/search`), trailing slash, `//`, encoded slash and dot (`..%2F`, `%2e%2e`), `;x`, `\`, raw `/../` sent with
  `--path-as-is` (Next.js normalises before the proxy; the classifier refuses what is left): closed or 404/308 to a closed path.
- `/_next/data/…`, `?_rsc=`, `RSC` and prefetch headers, `OPTIONS`, `HEAD`, a `Next-Action` POST to an open page: 307 or 401.
- Internal headers (`x-middleware-subrequest` in the forms of CVE-2025-29927, `x-middleware-rewrite`, `x-middleware-next`,
  `x-middleware-override-headers`, `x-invoke-path`, `x-matched-path`, `x-nextjs-data`): no effect on Next.js 16.5.0; `npm audit` clean.
- Forged or damaged session cookie: no session; `Host` / `X-Forwarded-Host` do not change the redirect target.
- Finding fixed while building: `/_next/image` was first classified as an open asset (the optimiser fetches a local URL server-side,
  outside the proxy) → closed, and `images.localPatterns` emptied so it optimises nothing.
- Session fixation: unchanged — the session cookie is only ever written by the callback after the state/PKCE check, or by a refresh of
  a cookie that already unsealed.
- Share token: the wall logs nothing; the trace redaction of slice 3.2 is unchanged.

### Known limitations

- **The API itself is not behind the wall.** In the self-hosted Compose file it publishes no port (only the web tier does; PostgreSQL,
  Keycloak, the collector and Grafana are bound to 127.0.0.1), so it is reachable only from the Compose network. Its catalogue
  endpoints still answer without a token to anything on that network, and to any local process when a developer runs it from source on
  `127.0.0.1:8080`. Closing those endpoints in the API (policy `SignedIn` everywhere but the shared map and health) is the
  defence-in-depth step before public hosting → BACKLOG.
- A session counts as valid on the cookie's own expiry until the next refresh: an account disabled in Keycloak keeps access for at
  most the access token's five minutes (the API validates the same token, so this is the existing bound).
- The single flight is per process. With several web instances a refresh race can lose; the loser keeps its still-valid access token
  and is signed out when that expires (≤ 60 seconds of margin). One process serves the self-hosted variant.
- The static landing is no longer served from the full-route cache to anyone: the proxy runs and marks it `private, no-store`.
- Signed-out states inside pages (`maps-signed-out`, `consent-signed-out`, the admin page's sign-in prompt) are now unreachable through
  the web tier; they stay as the second check (decision 5 of this ADR) and are no longer covered by e2e.
- With everyone signed in, every visit to an artist page is a trail step of that person (90 days, D-38); the help's privacy page says
  so. There is no anonymous browsing any more.
- The first-run setup journey (`e2e/setup.spec.ts`) was adapted to the wall but not run in this slice (its own container stack).

## Amendment (2026-12-08, slice 4.9): Rights from the user list (D-60, D-64)

Details, rules and alternatives: [ADR 0021](0021-user-list-rights-matrix-and-invitations.md). What changes in this ADR:

1. **§4 is replaced.** Admin endpoints no longer require the realm role `sonstellation-admin`. Every endpoint names a right of rule
   `rights-matrix-v1` (`use-app`, `manage-users`, `change-settings`, `run-data-updates`, `run-maintenance`, `see-audit`,
   `handle-deleted-accounts`); the right comes from the caller's **Active entry of the application's user list** (rule `access-v1`),
   read on every request. The policies `AdminOnly` and `SignedIn` are gone. A refusal is `403` with the code `no_access` (the list gives
   this caller nothing; the same answer for "not on the list" and "disabled") or `right_required`.
2. **The break-glass exception.** A validated token that carries `sonstellation-admin` in its `roles` claim still counts as
   Administrator, whatever the list says: the way back in when no administrator is left. `AdminPolicy.IsSatisfiedBy` is now only that
   predicate. Setup no longer grants this role to the first administrator; it lists them instead.
3. **Signing in gives nothing by itself (D-64).** The API stays a provider-neutral resource server; which claims may bind an invitation
   at the first sign-in is configuration of the provider kind (`Access__Provider`, `Access__AddressClaim`,
   `Access__AddressVerifiedClaim`, `Access__ProviderVerifiesAddress`). With Keycloak no address claim is ever read for this.
   `ICurrentUser` loses `IsAdministrator` and gains `HasBreakGlassRole`, `Address` and `AddressProof`, each denying by default.
4. **The API is closed.** This revises the first known limitation of the amendment "Sign-in wall (D-58)": the catalogue endpoints need
   `use-app` like everything else, and an endpoint that names neither a right nor a reason to be open is refused by a fallback policy.
   Open are health, the shared-map read (D-41), setup (its own gate) and, in Development, the contract browser. `GET /api/v1/access`
   needs a validated token only. The web tier's server-side catalogue calls therefore carry the caller's token.
5. **`GET /api/v1/me`** keeps `isAdministrator` and adds `role` and `rights` (additive).
6. **The bound of five minutes for an account disabled in Keycloak** (same amendment) still holds for the token; an entry disabled or
   removed **on the user list** loses access at the next request.

Known limitations added: see ADR 0021 (no password reset from the application; the invitations client's `manage-users` right is
broader than creating accounts; Entra External ID not run against a tenant).
