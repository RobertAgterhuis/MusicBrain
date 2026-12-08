# Terminology

One term per concept per language (kit rule 21, adapted by D-06). A new concept gets its row **before** it is used in the UI, the API or the code.

Spelling (D-14): the **UI and the docs** use British English (Cambridge spelling: -ise, colour, centre, neighbourhood); **API paths, JSON fields
and code identifiers** use American English (`neighborhood`, `color`), as most libraries and the brief's API do. Dutch: short and plain, *je*,
only the first word of a title capitalised.

## Domain

| Concept | UI (en-GB) | UI (nl) | API / code (en-US) | Definition |
|---|---|---|---|---|
| Artist | Artist | Artiest | `artist` | A person or a group that makes music. Identified by its MusicBrainz ID (MBID). |
| Person | Person | Persoon | `person` | An artist that is one human being. |
| Group | Band / group | Band / groep | `group` | An artist made of members (band, orchestra, choir, duo). |
| Release | Release | Release | `release` | A published product (album, single, EP) as in MusicBrainz. |
| Recording | Recording | Opname | `recording` | A distinct audio recording; appears on releases. |
| Label | Label | Label | `label` | A record label. |
| Relation | Connection | Verbinding | `relation` | A typed, sourced, dated link between two entities of the source graph (R-02). |
| Relation type | Connection type | Soort verbinding | `relationType` | `member_of`, `side_project`, `solo_project`, `collaboration`, `featured_on`, `credit`, `similar_to`, … |
| Member of | Member of | Lid van | `member_of` | A person belongs (or belonged) to a group, with a period. |
| Side project | Side project | Zijproject | `side_project` | A group a member of another group also plays in. |
| Solo project | Solo project | Soloproject | `solo_project` | A member's own work under their own name or alias. |
| Collaboration | Collaboration | Samenwerking | `collaboration` | Artists who made work together without forming a group. |
| Featured on | Featured on | Gastoptreden | `featured_on` | An artist appears as guest on another's work. |
| Credit | Credit | Credit | `credit` | Producer, engineer, songwriter or session musician on a release or recording. |
| Similar to | Sounds like | Klinkt als | `similar_to` | A similarity signal (an opinion, not a fact); never drawn as a hard line. |
| Neighbourhood | Neighbourhood | Omgeving | `neighborhood` | An artist and the entities directly connected to it (depth 1, or more). |
| Centre | Centre | Middelpunt | `center` | The artist the graph is currently focused on. |
| Prominence | Prominence | Bekendheid | `prominence` | The deterministic, documented metric that sets node size (FR-012). |
| Genre family | Genre family | Genrefamilie | `genreFamily` | The coarse genre grouping that sets node colour (FR-012). |
| Cluster | "+N more …" | "+N meer …" | `cluster` | Neighbours above the node cap, folded into one node (FR-013). |
| Lens | Lens | Lens | `lens` | A view of the graph: People, Sound or Credits (FR-020). |
| Line-up | Line-up | Bezetting | `lineup` | The members of a group at a given time (FR-031). |
| Time slider | Time slider | Tijdlijn | `at` (query parameter) | Shows the graph as it was in a chosen year (FR-030). |
| Path | Path | Route | `path` | The shortest chain of relations between two artists (FR-050). |
| Hop | Step | Stap | `hop` | One relation in a path. |
| Narration | Story | Verhaal | `narration` | AI-written explanation of a path or relation, grounded in evidence (AI-02). |
| Evidence | Source | Bron | `evidence` / `evidenceRelationIds` | The relations (and their sources) a narration segment is based on. |
| Own AI key | Your AI key | Je AI-sleutel | `ownAiKey` | The key a user enters for the AI service of the installation. Only that user's own stories and questions use it; the installation has no AI key (D-57). |
| Monthly cap | Your monthly cap | Je maandlimiet | `monthlyCapEur` | The amount a user sets for their own AI calls in a month; calls stop when the estimated cost would pass it (D-57). |
| Source | Source | Bron | `source` | The dataset a fact comes from (MusicBrainz, Wikidata, …). |
| Attribution | Attribution | Bronvermelding | `attribution` | The visible credit to a source, with its licence (NFR-07). |
| Licence | Licence | Licentie | `license` | The terms a source's data is published under (CC0, CC BY-SA, …). |
| Confidence | Confidence | Betrouwbaarheid | `confidence` | 0–1, by documented rules per source (R-02). |
| Import run | Import | Import | `importRun` | One execution of an ingest pipeline for one source version (R-03). |
| Data version | Data version | Dataversie | `dataVersion` | The set of import runs a response is computed from (NFR-02). |
| Surprise me | Surprise me | Verras me | `surprise` (with `seed`) | A seeded jump to a less-explored region (FR-060). |
| Breadcrumbs | Your path | Je spoor | `breadcrumbs` | The exploration path of this session (FR-015). |
| Derived | Derived | Afgeleid | `derived` | A connection Sonstellation works out from MusicBrainz memberships (a side project shared by members); marked as derived, never shown as a source fact. |
| Writer credits | Writer credits | Schrijverscredits | `writerCredits` | Songwriter credits from Discogs; left out of routes unless switched on, because a cover links its writer to every act that recorded it (`path-rule-v2`). |
| Rule | Rule | Regel | `rule` | A named, versioned rule that decides an outcome the same way every time (`path-rule-v2`, `time-filter-v1`); named where its effect is visible. |

## Personal layer

| Concept | UI (en-GB) | UI (nl) | API / code (en-US) | Definition |
|---|---|---|---|---|
| Trail | Trail | Spoor | `trail` | An automatically saved exploration session (FR-091). |
| Map | Map | Kaart | `map` | A named, kept collection of nodes, notes and personal links (FR-091). |
| Note | Note | Notitie | `note` | The user's own Markdown on an artist, release or relation (FR-092). |
| Personal link | Personal link | Eigen verbinding | `personalLink` | A user-made connection between two nodes with the user's own label; never part of the source graph (FR-093). |
| Tag | Tag | Tag | `tag` | The user's own label on a node (FR-094). |
| Favourite | Favourite | Favoriet | `favorite` | A starred node (FR-094). |
| AI consent | Use my notes for AI | Mijn notities gebruiken voor AI | `aiConsent` | Permission to put the user's notes and personal links into AI prompts (FR-111). |
| Share link | Read-only link | Alleen-lezen link | `shareToken` | A secret, revocable link that shows one map without an account and without changes (D-41). |
| Listening list | Listen along | Meeluisteren | `playlist` | A map as a list per streaming service of links to each artist's page, in map order (FR-095). |
| Vault | Obsidian vault | Obsidian-vault | `vault` | A ZIP of Markdown notes, one per artist of a map, that opens as an Obsidian vault and can bring edited notes back (FR-096, FR-097). |

## Access and administration

Slice 4.9 (D-60, D-64, ADR 0021). Not yet in the help's glossary: that reads the two sections above, and each of its terms needs an
entry in `frontend/src/lib/help/glossary-meta.ts`. The Dutch definitions are in the section *Toegang en beheer* of `Terminology.nl.md`.

| Concept | UI (en-GB) | UI (nl) | API / code (en-US) | Definition |
|---|---|---|---|---|
| User list | Users and rights | Gebruikers en rechten | `userList` / `access.user_entry` | The installation's own list of who may use it, with a status and a role each. Signing in gives no access without an active entry (D-64). |
| Entry | Entry | Regel | `userEntry` | One person on the user list: the invited e-mail address, status, role and, once they signed in, the sign-in service's identifier. |
| Role | Role | Rol | `role` | What a person may do: `user`, `data-manager` or `administrator` (D-60). |
| Administrator | Administrator | Beheerder | `administrator` | May do everything, including users and rights, settings, the change log and deleted accounts. |
| Data manager | Data manager | Databeheerder | `data-manager` | May use Sonstellation, update the source data and run database maintenance; no users, no settings. |
| User | User | Gebruiker | `user` | May use Sonstellation: explore and keep their own maps, notes, links and AI key. |
| Right | Right | Recht | `right` | One named thing a role may do (`use-app`, `manage-users`, `change-settings`, `run-data-updates`, `run-maintenance`, `see-audit`, `handle-deleted-accounts`). |
| Rights matrix | What each role may do | Wat elke rol mag | `rights-matrix-v1` | The table role × right; what it does not name is refused. Shown read-only on the screen. |
| Status | Status | Status | `status` | Where an entry stands: `invited`, `active` or `disabled`. |
| Invited | Invited | Uitgenodigd | `invited` | On the list, never signed in yet. |
| Active | Active | Actief | `active` | Signed in at least once and allowed in. |
| Disabled | Disabled | Uitgeschakeld | `disabled` | No access; the entry and the person's own data are kept. |
| Invitation | Invitation | Uitnodiging | `invite` | An entry made by an administrator for an e-mail address with a role; it becomes the person's own at their first sign-in. |
| Temporary password | Temporary password | Tijdelijk wachtwoord | `temporaryPassword` | The one-time password shown once to the inviting administrator; the sign-in service makes the person replace it at the first sign-in (`temporary-password-v1`). |
| No access | No access | Geen toegang | `no_access` | The page a signed-in person sees when the user list gives them nothing: not on it, or disabled — the page does not say which. |
| Break-glass account | Break-glass account | Noodaccount | `sonstellation-admin` (token role) | The one account whose administrator rights come from the sign-in service instead of the user list: the way back in when no administrator is left. |
| Last administrator | Last administrator | Laatste beheerder | `last_administrator` | The only active administrator: cannot be removed, disabled, given another role or delete their own account (`access-guard-v1`). |

## General screens

| UI (en-GB) | UI (nl) |
|---|---|
| Search | Zoeken |
| Sign in / Sign out | Aanmelden / Afmelden |
| Settings | Instellingen |
| Language | Taal |
| Administration | Beheer |
| Save / Cancel / Delete / Close | Opslaan / Annuleren / Verwijderen / Sluiten |
| List view | Lijstweergave |
| Export to Obsidian | Exporteren naar Obsidian |
