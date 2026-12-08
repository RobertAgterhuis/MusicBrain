# Processing register (AVG / GDPR art. 30)

Sonstellation, local and invite-only while not public (D-36, D-20). Controller: the operator of the instance. This register covers what the
code stores; it is reviewed at the hosting decision (D-20) and before any public launch. Requirement IDs: NFR-06, FR-090..FR-097, FR-110,
FR-111. Last reviewed: 2026-12-08 (slice 4.9: the user list, §2a).

## 1. Accounts and personal content (`personal` schema)

| Item | Value |
|---|---|
| Purpose | Let a signed-in person keep their own journeys in the music map: maps, trails, notes, personal links, tags, favourites (FR-090..FR-095) |
| Legal basis | Performance of the service the person asked for (art. 6(1)(b)) |
| Data subjects | Invited users (D-36) |
| Categories | Identity-provider issuer + subject (no name, no e-mail address: slice 3.1), creation time; content the person writes (map names and descriptions, notes with 50 versions of history, link labels, tags); browsing trail (artist, lens, year, time) |
| Recipients | Nobody, except: a map's **read-only share link** shows that map, its artist notes and personal links between its artists to whoever has the link, until revoked (D-41) |
| Storage | PostgreSQL, forced row-level security per owner; the API reaches the schema only as role `sonstellation_personal` (ADR 0004 amendment, slice 3.1) |
| Retention | Until the person deletes it or their account. **Trails not kept as a map: 90 days after their last step** (D-38, daily job `TrailRetentionWorker`). Since the sign-in wall (D-58, 2026-12-08) nobody browses anonymously: every artist a person opens becomes a step of their own trail, visible to them alone |
| Rights | **Access / portability:** "Download my data" on `/me/account` (`POST /api/v1/me/export`): a ZIP with every row of every personal table as JSON, the notes as Markdown and the person's AI usage. **Erasure:** "Delete my account" (`DELETE /api/v1/me`): first the person's entry of the user list (§2a), then every row of the person, in one statement through `ON DELETE CASCADE`, then sign-out. Refused for the last active administrator until somebody else is one. **Rectification:** the person edits their own content, also by re-importing an exported Obsidian vault (FR-097: only their own notes, nothing stored from the upload itself). **Since slice 4.9 both need access (the right `use-app`): a person who was disabled or removed from the user list cannot do either themselves and asks the administrator, who gives them access again for as long as that takes (enable the entry, or invite them again); a self-service path is on the BACKLOG.** The data download does not contain the person's user-list entry (it is not a `personal` table); their role is shown to them in the application |

## 2. Sign-in account (Keycloak)

| Item | Value |
|---|---|
| Purpose | Authentication (ADR 0004) |
| Categories | E-mail address as user name, password hash, sessions; Keycloak's own event logs |
| Storage | Self-hosted Keycloak (D-03), its own database |
| Retention | Until an administrator removes the user |
| Erasure | **Manual step (D-42):** when a person deletes their account, the API records the issuer + subject in `admin.account_deletion` — it has no Keycloak admin rights. The admin screen lists these; the administrator removes the user in Keycloak (Users → search by id) and confirms. Confirming deletes any account the person started again in the meantime, makes their AI usage anonymous (§3) and removes the entry |

With Keycloak, the sign-in account of an invited person is created by the worker (ADR 0021): e-mail address as user name and e-mail
address, marked verified, a temporary password that Keycloak makes the person replace at the first sign-in, and an attribute holding the
id of the user-list entry it was made for. With Microsoft Entra External ID (D-64, hosted installations; not in use yet) the provider's
own sign-up creates the account and this installation writes nothing there.

## 2a. The user list (`access.user_entry`; D-60, D-64, ADR 0021)

| Item | Value |
|---|---|
| Purpose | Decide who may use this installation and what they may do: an administrator invites a person by e-mail address and gives a role; signing in at the provider gives no access without an active entry |
| Legal basis | Legitimate interest in controlling access to the installation (art. 6(1)(f)); for the invited person, steps at their request before using the service (art. 6(1)(b)) |
| Data subjects | Invited people and users; the administrator who invited |
| Categories | The invited **e-mail address** (trimmed, lower case; none for an account that existed before the list did); role (User, Data manager, Administrator); status (Invited, Active, Disabled); once the person has signed in: the provider's issuer + subject; the state of the invited sign-in account and an error code; the **display name or subject of the administrator who invited** (`setup` for the first administrator); created and first-sign-in times |
| Recipients | Administrators of the installation, on the screen "Users and rights". Nobody else; the API answers "no access" the same way for somebody not on the list and somebody disabled |
| Storage | PostgreSQL, schema `access`. No row-level security (the list has no owner); the database itself refuses a change of a bound identity and the loss of the last active administrator (ADR 0021 decision 2) |
| Retention | Until an administrator removes the entry or the person deletes their account; then the row, and with it the address, is gone. Removing an entry does **not** remove the person's own content (§1) or their sign-in account (§2) |
| Audit | `admin.audit` rows `user_invited`, `user_role_changed`, `user_disabled`, `user_enabled`, `user_removed`, `user_first_sign_in`, `user_password_reissued`, `user_adopted` name the entry by **id only** (`user:<id>`), with the role or status old → new — never the address, an issuer or a subject. Where no person acts the actor is `migration`, `setup` or `developer command`. Kept as §4 |
| The temporary password (Keycloak only) | Made by the API from the operating system's random generator; shown **once** to the inviting administrator in the answer to the invitation; encrypted (Data Protection, purpose `access.invite`) in `ops.job.encrypted_payload` together with the address until the worker has created the account — wiped in the transaction that ends the job, and thrown away unused after one hour; set in Keycloak as a temporary credential. Never in a log, an audit row or a URL. The administrator hands it to the person outside the application (the operator's responsibility) |
| Arrival of the list | One-time, in the migration: everybody with an account became an active User without an address; the administrator that setup created became Administrator where the setup job's result was still stored. One audit row `user_adopted` per entry. Never repeated: an account from after the arrival is not adopted |

## 3. AI usage ledger (`admin.ai_usage`)

| Item | Value |
|---|---|
| Purpose | Enforce each person's own monthly AI cap and the per-user daily quotas, and show the person their usage and estimated cost (FR-110, D-57) |
| Categories | Per call: a bucket (`user:<subject>`; since D-57 only signed-in people make model calls, so no address-derived bucket is written any more), kind, model, tokens, estimated cost, time |
| Retention | Not yet limited (BACKLOG: blank the bucket after two months) |
| Erasure | When the administrator confirms the account deletion (§2) the person's bucket is renamed `deleted`: the costs no longer point at anyone. Until then the daily quota keeps counting, so deleting cannot reset it. Included in the data download |

## 3a. A person's own AI key and cap (`personal.ai_key`, `personal.ai_budget`; D-57, ADR 0009 amendment 4.7)

| Item | Value |
|---|---|
| Purpose | Make the stories and plain-language questions a person asks for with **that person's own** AI key, and stop at the monthly cap they chose. The key is never used for anyone else, for an administrator or for a background task |
| Legal basis | Performance of the service the person asked for (art. 6(1)(b)) |
| Categories | The key (a credential of the person's own account at the AI provider), encrypted with a purpose bound to the person, the provider and its address; its last 4 characters; the provider and address it was entered for; the time it was set; the chosen cap |
| Recipients | The key is sent only to the AI provider the administrator configured, as the credential of that person's own calls. Administrators cannot read it; it is not in the admin audit |
| Storage | PostgreSQL, forced row-level security per owner, as §1 |
| Retention | Until the person replaces or removes it, or deletes their account (removed in the same transaction) |
| Rights | The data download lists whether a key is set, for which provider and address, and since when — never the key or its last characters. Erased with the account |

## 4. Admin audit (`admin.audit`)

| Item | Value |
|---|---|
| Purpose | Accountability for admin changes (FR-110): who changed which setting or key, when, old → new (never secret values) |
| Categories | The subject and display name of whoever made the change — an administrator or, for data updates and maintenance, a data manager (here and in `admin.credential.updated_by_*`); the display name may be the e-mail address. A first sign-in is recorded with the subject of the person who signed in (`user_first_sign_in`) |
| Retention | Kept; an administrator's own account deletion does not remove their audit rows (legitimate interest, art. 6(1)(f), and art. 17(3)(b)/(e)). The entry for a handled account deletion names no user. A requested job cancel is audited as `JobCancelRequested` (who, when, `job:<id>`; never the job's payload) |

## 4a. Data jobs (`ops.job`, `ops.job_log`; ADR 0018)

| Item | Value |
|---|---|
| Purpose | Run and show downloads, imports and maintenance (D-49..D-54) |
| Categories | `ops.job.requested_by`: the **administrator's** display name or subject who started a chain (or `setup` / a command-line marker); job logs hold no personal data. The first admin's e-mail and password pass through `ops.job.encrypted_payload` (Data Protection) only while that job runs and are wiped in the transaction that ends it (slice 4.2); since slice 4.9 the job then puts the first administrator on the user list (§2a: address, role Administrator, the account's subject, listed by `setup`) and grants no role in Keycloak. An invitation's job (`invite-account`) names only the entry id in its readable payload; address and temporary password are in the encrypted payload as described in §2a |
| Legal basis | Legitimate interest in operating the instance (art. 6(1)(f)) |
| Retention | **90 days** after a chain finished: the worker deletes whole finished chains and their logs once a day (`JobHousekeeping`, review 4.1 L8) |

## 5. Processors and transfers

| Processor | What it receives | When |
|---|---|---|
| Anthropic (Claude API), or the OpenAI-compatible provider set on the admin screen (D-09) | Public catalogue facts of the route being narrated (D-13). **Personal content only as in §6** (consent per scope, the person's own usable key); never a name, e-mail address, account id or subject. Every call is made with the asking person's own key (§3a) | When a signed-in person with their own key asks for a new narration or a question |
| Spotify, YouTube, Deezer | Nothing from the API. A listening-list link (FR-095) or an embed (FR-041) the person clicks opens the service in their own browser | Only on the person's click |

Since D-57 (2026-12-08) the installation holds no AI key and has no account of its own at the AI provider: each call runs on the asking
person's key, under the terms that person agreed with the provider for their own account. The administrator's checkbox "A data
processing agreement with this provider is confirmed" is therefore removed (ADR 0011 amendment 4.7); no personal content is sent unless
the person consented **and** has a usable key of their own. After the administrator changes the provider or its address, every stored
key is unusable until its owner enters one for the new service, so nothing is sent to a provider the person did not choose a key for.

**Open point for the review before a public launch (D-20):** whether, for personal content sent on a person's own key, the operator of
the installation is a controller, a processor or neither towards the AI provider, and whether the provider's terms for personal API
accounts are enough. Not decided here; the consent text and the help guide tell the person to read their provider's terms.

## 6. Personal content in AI prompts (FR-111, ADR 0011)

| Item | Value |
|---|---|
| Purpose | Let a person's own notes and personal-link labels colour the story of a route they ask to narrate |
| Legal basis | **Consent, art. 6(1)(a)**, per scope (`notes`, `personalLinks`), off by default, withdrawn at any moment on `/me/ai`; a withdrawal applies to the next request |
| Categories | The latest text of the person's notes on the artists of that route (at most 2,000 characters each) and the labels of their links between two of those artists. May contain third parties' data the person typed; the consent page asks them not to |
| Record of consent | `personal.ai_consent`: one row per grant with `granted_at`; a withdrawal stamps `revoked_at` once (a trigger refuses undoing or moving it; the personal role cannot delete rows) |
| Recipients | The configured AI provider (§5), only through the person's own usable key (rule `personal-data-consent-v2`). Not other users: such a narration is never in the shared cache |
| Storage | `personal.narration` (forced row-level security, owner only), with the consent ids it was made under |
| Retention | Until the person withdraws a consent, changes or deletes a note or personal link, or deletes their account — each deletes these narrations in the same transaction |
| Logs | Narration logs say whether personal data was included and which consent ids; never the content, and not the input hash of a personal bundle |
| Rights | In the data download (both tables); erased with the account |

## 7. Not personal data

The catalogue (MusicBrainz, Wikidata, Wikipedia, Discogs) and the narration cache `narration.narration_record` (keyed by route and prompt,
holds no user). Telemetry (OpenTelemetry traces and logs) carries no user id or token; share tokens are redacted from spans (slice 3.2).
