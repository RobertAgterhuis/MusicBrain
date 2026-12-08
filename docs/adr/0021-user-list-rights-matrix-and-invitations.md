# 0021 — User list, rights matrix and invitations (D-60, D-64)

- **Status:** Proposed (slice 4.9). The user's decisions D-60 and D-64 are fixed; everything marked *(Claude)* below is a design choice
  made while building and is the owner's to confirm at the gate.
- **Date:** 2026-12-08
- **Decision makers:** the user (product owner: D-60, D-64), Claude (design)
- **Related:** D-36, D-42, D-51, D-57, D-58, D-60, D-63, D-64; FR-090, FR-110, NFR-05, NFR-06; ADR 0004 (authentication, amended by this
  slice), ADR 0009 (secrets), ADR 0018 (worker, setup); kit rule 03 (access and rights matrix, adapted);
  [`docs/privacy/processing-register.md`](../privacy/processing-register.md) §2a; [`docs/install.md`](../install.md)

## Context

Until this slice one thing decided who was an administrator: the realm role `sonstellation-admin` in the token (ADR 0004 §4), and
everybody who could sign in at the provider could use the application. Two decisions of the user replace that:

- **D-60:** roles and rights are kept in the application's own database and assigned on a screen "Users and rights". Three roles:
  Administrator, Data manager (data updates and maintenance; no users, no settings) and User. An administrator invites people from the
  application. The worker gets a lasting, scoped Keycloak client to create invited accounts; the API still gets no Keycloak rights
  (D-42 stands for the API). The Keycloak role `sonstellation-admin` remains only for the break-glass account. The first administrator
  is whoever setup creates.
- **D-64:** self-hosted installations and the tests sign in with Keycloak, a hosted installation in Azure with Microsoft Entra External
  ID. One user list and one rights matrix serve both. **The list is the gate**: being able to sign in at the provider gives no access by
  itself. The web tier's OIDC port stays provider-neutral.

## Requirements

- R1. Deny by default, at every layer: a right nobody was given belongs to nobody; an endpoint that names no right is refused.
- R2. The installation never loses its last active administrator, and nobody changes their own role or status.
- R3. An invitation can only be taken up by the person it was meant for. A claim the signed-in person may have chosen themselves never
  captures an invitation.
- R4. Nobody is locked out when the list arrives on an existing installation.
- R5. Every change of the list is audited (who, when, old → new) without secrets and without the invited address.
- R6. No secret in a log, an audit row, a URL or a job's stored payload in clear text.
- R7. No address, name or identifier of a real person in code, tests or documentation (public repository).
- R8. No Entra tenant, app registration or call to Azure in this slice (tenant changes need the owner's confirmation at that moment).

## Assumptions

- A1. **Migrations run as the database owner or a superuser.** The one-time adoption (decision 3) reads `personal.user_account`, which is
  under forced row-level security; a superuser bypasses it. That is how `Ingest migrate` connects today (ADR 0004 amendment, slice
  3.1). Under a least-privilege login the adoption would read no rows and adopt nobody — to be revisited with that login (BACKLOG).
- A2. One Keycloak realm per installation, with the repository's realm file (the marker attribute `sonstellation_setup_job` is declared
  in its user profile).
- A3. For Entra External ID: **not verified** that a customer's token carries a claim proving the address was verified — see decision 5.

## Decision

### 1. The rules (Domain, Critical tier)

All in `Sonstellation.Domain.Access` (`AccessRules.cs`), pure, with MC/DC tests and in the Stryker scope.

| Rule | What it decides |
|---|---|
| `user-list-v1` | The states of an entry: **Invited → Active** at the first sign-in; **Active ↔ Disabled** by an administrator. Nothing else: an invitation is removed rather than disabled, and a sign-in never switches a disabled user back on. An entry of any status may be removed (subject to the guard) |
| `rights-matrix-v1` | Role × right → allowed (table below). A pair the table does not name is refused |
| `access-v1` | A validated token gives access only through an **Active** entry bound to that token's issuer and subject. The one exception: a token that carries the provider's role `sonstellation-admin` (the break-glass account) counts as Administrator whatever the list says |
| `access-guard-v1` | Nobody changes their own role or status. The last active administrator (status Active, role Administrator — an invited administrator does not count) is never removed, disabled or given another role, and cannot use "delete my account" |
| `invitation-binding-v1` | How an Invited entry becomes the entry of the person who signs in (decision 5). After binding only issuer and subject identify the person; the address is never looked at again |
| `temporary-password-v1` | The one-time password of an invitation where the installation creates the account (decision 6) |

**`rights-matrix-v1`:**

| Right (wire name) | What it covers | User | Data manager | Administrator |
|---|---|:-:|:-:|:-:|
| `use-app` | Explore the catalogue; one's own maps, notes, links, AI key, data download and account deletion | yes | yes | yes |
| `run-data-updates` | Source data: status, check now, update now; see and cancel the worker's data jobs | – | yes | yes |
| `run-maintenance` | The Database card and "Run maintenance now" | – | yes | yes |
| `manage-users` | The screen "Users and rights": invite, role, disable, enable, remove, new temporary password | – | – | yes |
| `change-settings` | Installation settings and external-service keys (FR-110) | – | – | yes |
| `see-audit` | The change log | – | – | yes |
| `handle-deleted-accounts` | The list of deleted accounts to remove at the provider (D-42) | – | – | yes |

Three roles are the user's decision (D-60); the split into seven named rights is Claude's, so that every endpoint and menu entry names
what it needs and a fourth role later is a new column, not new code.

### 2. Storage *(Claude)*

- Schema **`access`**, one table **`access.user_entry`**: id, the normalised invited e-mail address (null for an adopted account),
  status, role, issuer and subject (once bound), the state of the invited sign-in account (`none`, `pending`, `created`, `linked`,
  `failed` with an error code), who invited, created and activated times.
- The table is modelled in the **admin** EF context, so it shares the admin migration history and **a change of the list and its audit
  row are one transaction** in `admin.audit`. The adapter (`PostgresAccessStore`) is plain SQL on the shared data source: the API reads
  the list for every request, the worker records invited accounts on it.
- **No row-level security.** RLS in this product scopes rows to their owner (`personal`); the list has no owner — every administrator
  manages all of it, and every request must read the caller's row before the caller is known to be anybody. What the database keeps by
  itself instead, whoever writes:
  - check constraints on status, role, account state, a normalised address, non-blank identity, and "Invited has no issuer; any other
    status has issuer and subject";
  - unique indexes on the address, on (issuer, subject) for bound entries and on the subject of unbound invitations;
  - trigger **`access.user_entry_guard`** (before update or delete): an entry keeps its id; **a bound identity never changes**, so
    nobody can point somebody's entry and role at another sign-in account; **the last active administrator stays** (SQLSTATE `SN409`).
    The trigger takes the same transaction-level advisory lock as the adapter, so two administrators who demote each other at the same
    moment cannot both succeed.
- **No new database roles.** The API still connects as the schema owner (known since slice 3.1); the least-privilege login for the whole
  API stays on the BACKLOG and would be the place to deny the API everything on `access` but what the adapter needs.
- Subject uniqueness is per issuer for bound entries: a developer database may hold the same subject under two issuers.

### 3. Arrival on an existing installation *(Claude)*

The admin migration `UserList` adopts what exists, **once** — not at every start, which would put back people an administrator removed:

- every row of `personal.user_account` becomes an **Active User** without an address (none was ever stored, NFR-06);
- the administrator that setup created is known by the subject in the succeeded `first-admin` job's result: **Administrator** on their
  adopted entry, or — when they never signed in — an invitation bound to that subject;
- where no such job is known (an installation from before the setup screen, a developer stack), **nobody is Administrator**: the
  break-glass account appoints one. On a new database the `personal` and `ops` schemas do not exist yet and there is nothing to adopt.

Job results are deleted with their chain after 90 days (ADR 0018), so an installation whose setup is older than that falls in the last
case. Assumption A1 applies.

The adoption is "who was here when the list arrived", not "whoever has an account row". Its marker is the migration's own row in the
admin context's migration history: a later `Ingest migrate` or worker start runs nothing, so an account row that appears afterwards is
never adopted (tested: a row added after the migration stays off the list, and a removed entry stays removed). Nor can such a row appear
for a stranger: every endpoint that makes an account (`/me` and everything under it) needs the right `use-app`, so a sign-in by somebody
who is not on the list leaves nothing behind (tested). Each adopted entry gets one audit row `user_adopted` (actor `migration`, target
the entry id, new value the role).

This was the choice between locking everybody out until invited and adopting them. Adopted, because registration has been closed since
D-36: every existing account was made by an administrator, which is what an invitation is. From the arrival on, the list is the gate
(D-64), and an administrator can change the role of, disable or remove an adopted entry like any other.

#### Addresses of adopted entries *(Claude; found when the branch met a long-lived installation)*

An adopted entry has no address, and that is more than a gap on the screen: the list refuses a second invitation by its unique
address, so an administrator who invited an adopted person by address got a **second entry for the same person** and a queued account
job. Rule **`list-address-v1`** (Domain, Critical tier) and three places that apply it close this:

1. **The worker reads the address from Keycloak, by the account's id.** `EntryAddressResolver` runs in the worker's control loop
   between jobs (as `SetupAccessRevoker` does): at the worker's start — which is when an upgraded installation first runs this code —
   and every hour after, so an address added in Keycloak later still arrives; five minutes after a failure. One read of the list, one
   request per bound entry of this realm without an address (at most 200 a look) through the invitations client. Nothing is written for
   an entry that stays unknown, so a look is safe to repeat. Only entries whose issuer is this realm's (`…/realms/<realm>`) are asked
   about: the subject of another issuer is no account id here. The address is Keycloak's e-mail address of the account, else a user
   name that is an address; whether Keycloak calls it verified is not asked, because **an address recorded this way binds nothing** —
   rule `invitation-binding-v1` binds only invitations that hold no identity. It is for reading and for refusing a second invitation.
2. **The invitation's job looks at the list before it judges the account.** When the account found for an invited address already has
   an entry, `FoldDuplicateInvitationAsync` removes the invitation and records the address on that entry, in one transaction; the job
   ends as `already_listed`. No account is created, and **no password is set**: the account is its owner's, with a password of their
   choosing — handing the inviting administrator a temporary password for it would let them sign in as that person. The entry keeps
   its own role and status: an invitation never promotes or re-enables somebody on the side (the screen would have refused it had the
   address been known). An account that exists but is **not** on the list is linked as before (decision 6): verified address →
   linked, password untouched; unverified → `account_not_verified`.
3. **The developer command** `list-user … [--subject]` records the address on the entry of that account when it has none, and says what
   it changed.

The rule itself: an entry that has an address keeps it; an address nobody holds is recorded; an address held by an **unused invitation
for the same person** (no account yet, or this entry's own account) replaces that invitation — one entry per person; an address held by
anything else (a bound entry, an invitation that waits for another account) is left alone. An address never moves an identity, and a
person with access is never removed for one. The race "invited before the address was resolved" ends with one entry whichever of the
resolver and the job comes first (both tested; rehearsed on an upgraded stack, where the resolver won and the job ended
`invitation_gone`). Each recorded address is one audit row `user_address_recorded` (actor `worker` or `developer command`, the entry's
id, no values — an address is never in the change log); a folded invitation is a `user_removed` row by the same actor.

Alternatives not taken: a **job** enqueued by the migration (a new job kind, its migration and wire names, for something that must
also run again later — an hourly look needs no queue and cannot be lost with a pruned job); asking Keycloak from the **API** at
invitation time (it holds no provider credential, D-42); recording the address **only when verified** (most accounts made by hand in
the console before the list are not, and nothing is bound by it); **raising the adopted entry's role** to the invited one (a side
effect the administrator did not see).

**The screen says "address unknown" only while the worker has not looked yet, or where it cannot know:** Keycloak no longer has the
account or holds no address for it, another person's entry holds that address, the worker has no invitations client, or the installation
signs in through Entra External ID (the worker has no access to that directory). **Typing an address by hand** on such an entry is not
offered (BACKLOG): the list would then show, and refuse invitations for, an address nobody verified — typed for the wrong entry it
keeps the address's real owner from being invited until somebody notices. For External ID the right source is the verified address in
the person's own token at their next sign-in; that is on the BACKLOG with it (no hosted installation from before the list exists).

### 4. Enforcement, three times

1. **API.** Every endpoint names the right it needs (`RequireRight`) or declares itself open with a reason (`Open`); a fallback policy
   refuses whatever names neither. **The catalogue is closed too** (`use-app`): this ends the known limitation of the sign-in wall
   (ADR 0004 amendment 4.8). Open are only: the three health probes, the read of a shared map by its secret link (D-41), the setup
   endpoints (behind their own gate, rules `setup-access-v3` / `setup-host-v2` / `setup-origin-v2`), and in Development the contract
   browser. `GET /api/v1/access` needs a validated token and nothing more: it tells a signed-in caller what the list gives them, and is
   how the web tier knows to show the "no access" page.
   A refusal is `403` problem+json with a stable `code`: **`no_access`** — signed in, but the list gives this caller nothing — or
   **`right_required`** — on the list, but not for this. **Not on the list and disabled get the same answer**, so the response tells
   nothing about the list. The right is checked by the authorization middleware and once more right before the handler.
   A caller without a token gets `401` problem+json with the code `sign_in_required` everywhere — also on a path that has no route,
   so the API's shape is no oracle; somebody without access gets `no_access` there too, and only a caller the list lets in hears `404`.
   The contract browser (`/openapi`, Scalar) is mapped in Development only; elsewhere the two routes do not exist.
2. **Application.** Every use case asks `ICallerAccess.RequireAsync(right)` itself (`CallerAccessResolver`, Critical tier). It reads the
   caller's entry **on every request**, so a disabled or removed user loses access at their next action, not when a cache or a token
   expires.
3. **Web tier.** The proxy asks the API what the caller's access is; a signed-in person without access is shown the **"no access" page**
   (en/nl, with a sign-out button, never a redirect loop), menus and pages follow the rights, and server-side calls carry the caller's
   token. The wall's classifier `sign-in-wall-v1` stays deny by default. The web tier remembers the API's answer for **ten seconds
   per access token**, in process memory (rule `access-gate-v1`): it decides only which page shell is shown. Every read and every
   change behind a page still goes to the API with the caller's token and is judged there on that request, so a disabled person may
   see a page frame for up to ten seconds and gets no data in it. When the API cannot answer, the web tier shows "starting" (503),
   never the app on a guess and never "no access".

The break-glass token role is the only thing still decided by a role in a token.

**Tooling that reads the API directly** needs a token of a listed account since this slice: the k6 scripts take `API_TOKEN`
(`perf/k6/token.sh`; the password grant it needs is switched on only in a developer's realm, by
`ENABLE_PERF_TOKENS=1 infra/keycloak/provision-dev-users.sh`). The evals do not call the API. The integration tests' host lists every
caller it has not seen as an active User, except the subjects a test names as strangers; `AccessApiTests` tests the gate itself,
endpoint by endpoint and role by role, on the real route table. Developer and e2e accounts get on the list through the command
`Sonstellation.Ingest list-user`, which refuses to run outside Development.

### 5. Binding an invitation at the first sign-in

The entry holds the normalised invited address and, once bound, issuer and subject. How an invitation is bound depends on the provider
kind, which is configuration (`Access__Provider`: `keycloak`, the default, or `entra-external-id`; an unknown name stops the start):

- **Keycloak — by subject.** The worker created the account and recorded its subject on the entry. The first validated token with that
  subject makes the entry Active and stores the token's issuer. **No claim about an address binds anything.**
- **Entra External ID — by a verified address only.** The list entry is the invitation; nothing is created at the provider. A token may
  bind an invitation only when the address claim (`Access__AddressClaim`, default `email`) comes with proof that the provider verified
  it: a claim of the token that says `true` (`Access__AddressVerifiedClaim`, no default — no name, no proof), **or** the operator's
  explicit statement that this provider only ever puts verified addresses in that claim (`Access__ProviderVerifiesAddress`, default
  `false`). A claim that occurs twice in a token proves nothing. Without proof an address is text the signed-in person may have chosen.

**What Microsoft's documentation says, and what it does not** (read 2026-12-08):

- The `email` (and `upn`) claim must not be used for authorization: its value can change and is not guaranteed to be verified —
  <https://learn.microsoft.com/entra/identity-platform/optional-claims-reference>; the related application setting is described at
  <https://learn.microsoft.com/graph/applications-authenticationbehaviors>.
- `email_verified` is documented for the claims mapping of a **federated OpenID Connect provider** in an external tenant —
  <https://learn.microsoft.com/entra/external-id/customers/reference-oidc-claims-mapping-customers>.
- The issuer of an external tenant's tokens: <https://learn.microsoft.com/entra/identity-platform/security-tokens>. `sub` is pairwise
  per application: <https://learn.microsoft.com/entra/external-id/customers/enable-external-id-high-scale-compatibility-mode>.

**It could not be verified from the documentation that a token of an External ID customer (e-mail one-time code or password sign-up)
carries a claim that proves the address was verified.** Therefore the default refuses to bind by address: on External ID nobody gets in
through an invitation until the operator has looked at a real token of their tenant and set one of the two settings. No tenant and no
app registration was created or called in this slice (R8); confirming this on a real tenant is on the BACKLOG, before any hosted
installation.

After binding, the address plays no part: a person who changes their address at the provider keeps their entry, and nobody else can take
it by acquiring the old address.

### 6. Invitations with Keycloak

D-60 fixes: the worker creates the account, through a lasting scoped client; the API holds no Keycloak rights. The rest is Claude's.

- **The job.** Inviting adds the entry (with its audit row) and queues a job of the new kind **`invite-account`** on the control lane.
  The job's public payload names only the entry id. The worker finds or creates the account, records its subject on the entry and
  marks the account with the entry id (the realm's attribute `sonstellation_setup_job`).
- **The client.** `sonstellation-invitations`, a confidential service-account client in the realm file, with the `realm-management`
  role **`manage-users`** and nothing else; no browser or password flow. Its secret is `SONSTELLATION_INVITATIONS_CLIENT_SECRET` in the
  server's environment, given to the worker only (`Keycloak__InvitationsClientSecret`); see `docs/install.md`. It is a second client
  beside `sonstellation-setup`, so that the setup client's rights can still end with setup (ADR 0018).
  **`manage-users` is broader than "create users".** In Keycloak 26 it lets its holder read, create, change, disable and delete every
  user of the realm, set any user's password, and change role mappings — the repository's own integration test grants the realm role
  `sonstellation-admin` with a client that holds exactly this role. So **whoever obtains this secret can make any account a break-glass
  administrator**, or set a password on anybody's account. It cannot read or change clients, realm settings, roles or events, and
  reaches no other realm (tested for both clients). Accepted because the alternative on offer was giving the same right to the API
  (rejected by D-42 and D-60) or shipping no invitations; the secret sits in one container's environment and is never sent to the
  browser or the API. What would narrow it: Keycloak's fine-grained admin permissions (a permission to manage users without mapping
  roles, or only users the client created) → BACKLOG, unverified which Keycloak version offers what is needed.
- **How the invited person gets in — a one-time temporary password** (`temporary-password-v1`): 20 characters from an alphabet of 32
  that cannot be mistaken for each other, in groups of five — 100 bits from the operating system's generator. It is
  - returned **once**, in the answer to the invitation, to the inviting administrator, who hands it over personally;
  - stored nowhere in clear text: in the job it is encrypted with Data Protection (purpose `access.invite`), **wiped when the job ends**
    whatever the outcome, and thrown away unused when the job waited more than an hour for the worker (rule `first-admin-run-v1`'s
    lifetime; also enforced when the list is opened and no worker came);
  - set in Keycloak as a temporary credential with the required action *update password*: Keycloak asks for a new password at the first
    sign-in and issues no token before that;
  - never logged, never audited, never in a URL.
  "New temporary password" on an unused invitation issues another one the same way.
- **Which account may get a temporary password.** Only **the account the worker created for this very entry**. Any other account that
  already carries the address — also one created for an earlier entry that was removed since — is **linked** to the invitation only when
  Keycloak says its e-mail address is verified, and its password is left alone; an unverified one is never linked
  (`account_not_verified`). Without this rule an administrator could remove somebody from the list, invite the same address again and
  receive a working password for that person's used account, with their notes and their own AI key behind it. Consequently a
  "new temporary password" does not exist for a linked account or for an entry that is not an invitation any more.
  More than one account with the address counts as unverified.
- **External ID.** No job, no password: the entry is the invitation and the provider's own sign-up does the rest (decision 5).

### 7. The first administrator and the break-glass account

Setup's `first-admin` job creates the account as before and then puts it **on the user list** as an invitation with the role
Administrator, bound by the account's subject (listed by `setup`). **It no longer grants a Keycloak realm role**: `sonstellation-admin`
is the break-glass account's alone. Listing never lowers a role and never touches a bound identity. The break-glass account
(`infra/setup/break-glass`, password only in `.env`) is the documented way back in when no administrator is left or the adoption found
none.

**An administrator from before this slice still holds that realm role** (setup granted it until now), and the role keeps counting as
Administrator whatever the list says: such a person cannot be demoted or switched off on the screen until the role is removed from
their account in the Keycloak console. Nothing removes it automatically — the worker's lasting client could, but taking a role away
from an account on an upgrade, unasked, is the kind of change this product leaves to the administrator. `docs/install.md` "Upgrading
an installation from before Users and rights" says how; an automatic clean-up offered on the screen → BACKLOG.

**What the lasting client adds to the worker's power.** The worker already connects to the database as the schema owner: it can write
`access.user_entry` and read every personal table. The Keycloak right gives it nothing over Sonstellation's own data it did not
have; what is new is power over the realm's sign-in accounts (passwords, the break-glass role), described in decision 6.

### 8. Audit and privacy

Audit actions `user_invited`, `user_role_changed`, `user_disabled`, `user_enabled`, `user_removed`, `user_first_sign_in`,
`user_password_reissued`, `user_adopted`; old → new holds role and status names. **The target is `user:<entry id>`, never the address.**
A removed entry's address is therefore gone with the entry; the audit row keeps the id only.

Where no person acts, the actor is the thing that did it: `migration` for the adoption (`user_adopted`), and `setup` or
`developer command` when an account is put on the list by its subject (`EnsureListedAsync`: `user_invited` for a new entry,
`user_role_changed` when it raises a role; nothing when the entry already is what was asked). These rows land in the transaction of
the change, like every other.

## Alternatives considered

| Alternative | Why not |
|---|---|
| Roles in the provider (Keycloak realm roles, Entra app roles) | Rejected by D-60 / D-64: two providers would mean two places to manage rights, and the API or the web tier would need provider admin rights to assign them |
| Two roles (Administrator, User) | Claude's first proposal; the user chose three (D-60) |
| A table per role, or rights stored per user | More to manage than three people need; the matrix is a rule in code, shown read-only, versioned |
| `access.user_entry` under row-level security | No owner to scope by (decision 2); a policy "everybody may read their own row, administrators all" would have the database evaluate the very rule the application is resolving, as a superuser that bypasses it anyway |
| Adoption at every start of `Ingest`, or as a database function | Would re-adopt people an administrator removed; a function left behind is one more thing to guard |
| Caching the caller's access in the API, or in the web session | A disabled user would keep access until it expired; one indexed read per request is cheap. (The web tier's ten-second memory of the answer only chooses the page shell, decision 4) |
| Binding a Keycloak invitation by the `email` claim | The claim is whatever the account holds; an account with a chosen, unverified address could capture an invitation. The subject the worker recorded cannot be chosen |
| Trusting `email` on External ID by default | Microsoft says not to authorize on it; a verified-address claim could not be confirmed (decision 5) |
| Invitations by e-mail (SMTP, Keycloak's "execute actions" e-mail) | A self-hosted installation has no mail server (D-49 asks for none), and a mail in transit is a credential outside anybody's control. E-mail delivery as an option → BACKLOG |
| An invitation link with a token of our own | A second credential system beside the provider's (storage, expiry, reuse, its own sign-up page) to build and to defend, and the token would travel in a URL |
| The administrator types the invited person's password | The administrator then knows a lasting password; people reuse them. A temporary one is known to two people for one sign-in |
| The API creates the account | Rejected by D-42 and D-60: the internet-facing process would hold rights over every sign-in account |
| Reusing the setup client for invitations | Its rights must end with setup (ADR 0018 "Review of 4.2"); a lasting right needs its own client and secret |
| A new temporary password for any account with the invited address | The impersonation path described in decision 6 |
| A new help guide and route of its own for "Users and rights" | The guide is a section of *Administration*, where the other administrator tasks are; a separate guide can follow with the PDF manuals (D-55) |

## Consequences

Positive: one place decides access for both providers; every endpoint is closed unless it says why not; a lost or leaked sign-in at the
provider gives nothing by itself; the API holds no provider rights; rights can be explained from one table.

Negative and accepted:

- **No password reset for an active user from the application.** Without SMTP a forgotten password is reset by an administrator of
  Keycloak in the Keycloak console (BACKLOG).
- **Inviting and queueing the job are two transactions.** If the queue write fails after the entry is stored, the entry shows no
  account; "new temporary password" queues the job again.
- **A disabled or unlisted person cannot download or delete their own data themselves** — both need `use-app`. An administrator handles
  such a request (processing register §1); self-service for disabled people → BACKLOG.
- **The lasting client's right is broad** (decision 6).
- The last active administrator cannot use "delete my account" until somebody else is an administrator.
- `IIdentityAdmin.GrantAdminRoleAsync` and its adapter method are unused since setup stopped granting the realm role → BACKLOG clean-up.
- One more read of the database on every API request.
- An invited account's address is marked verified in Keycloak because an administrator typed it; nobody proved the person owns it. It
  is the temporary password, handed over personally, that proves who signs in.

## Known limitations

- The adoption's "first administrator" depends on a job result that is deleted after 90 days and on assumption A1.
- An adopted entry has no address until the worker has read it from Keycloak, and never gets one when Keycloak no longer has the
  account, under Entra External ID, or without a worker: the screen then says only that the account was here before the list. Until
  the address is there, the screen cannot refuse an invitation for it; the worker folds such an invitation afterwards (decision 3).
- The address recorded for an adopted entry is whatever Keycloak holds for the account, verified or not. It binds nothing, but
  somebody who can edit their own address in Keycloak's account console decides what the list shows for them.
- External ID is implemented and unit-tested against the rules, never run against a tenant (R8, A3).
- What `manage-users` allows is stated from Keycloak 26.8 as the integration tests probe it; the tests cover users, role mapping by the
  setup client, and the refusal of clients, roles, events and another realm — not every admin endpoint.
- A person removed from the list keeps their sign-in account and their personal data until they or an administrator delete them; a
  later invitation of the same address is linked to that account again (decision 6), and their data is theirs again.
- Jobs of the control lane (setup, invitations) are shown only to somebody who may manage users; a data manager sees the data lane.
