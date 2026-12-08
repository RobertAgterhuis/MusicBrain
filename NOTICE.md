# Licences and notices

Sonstellation is made of three things with different owners: **its own code**, the **software it is built on**, and the **music data**
it shows. Each has its own licence. This page says which, and what follows from it. It is not legal advice; where a statement rests on
someone else's text, the text is linked.

## Sonstellation's own code

Copyright (C) 2026 the Sonstellation contributors.

This program is free software: you can redistribute it and/or modify it under the terms of the GNU Affero General Public License as
published by the Free Software Foundation, **version 3 of the License** (SPDX identifier `AGPL-3.0-only`).

This program is distributed in the hope that it will be useful, but WITHOUT ANY WARRANTY; without even the implied warranty of
MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the GNU Affero General Public License for more details.

The full text is in [LICENSE](LICENSE), unmodified from <https://www.gnu.org/licenses/agpl-3.0.txt>.

"Its own code" is everything in this repository that is not listed below as someone else's: the web tier, the API, the worker, the
packages, the infrastructure files, the tests, the documentation, the help guides and this site. The design prototypes in
`.superdesign/` and the renderer spike in `spikes/` are part of it; they are references, not maintained code.

**Version 3 only.** The licence text allows a program to say "version 3 or any later version". Sonstellation does not: the choice made
was the AGPL version 3 as it reads today, and a future version is a text nobody has read yet. Whoever holds the copyright can still
widen this later ([ADR 0020](docs/adr/0020-public-repository-licence-and-site.md)).

### If you run a changed Sonstellation for others (section 13)

Section 13 of the licence is what makes it the *Affero* GPL: if you **modify** Sonstellation and let people use your version over a
network, you must offer those people the source code of your version, from a network server, at no charge. Running an unmodified copy
asks nothing extra of you; the source is this repository.

The licence asks that the offer be made **prominently to the users of the program**. The app shows a **Source code** link on the
sign-in screen, on every help page and in the footer of the start page — so also to someone without an account. It points at this
repository. An operator of a modified version sets `SONSTELLATION_SOURCE_URL` in `.env` to the https address of their own source.

## The music data is not ours

Sonstellation stores and shows facts from open music databases. Those facts belong to their sources and keep their sources' licences,
whatever the licence of the code. Every stored fact carries its source and licence, and a policy in the code
(`LicensePolicy`, version `license-policy-v1`, in `backend/src/Sonstellation.Domain/Licensing`) decides where it may be shown,
exported or sent, and with which attribution. The decision and the terms found per source are in
[ADR 0008](docs/adr/0008-data-licensing-per-source.md), checked on 2026-12-04.

| Source | Used for | Licence | What the licence asks |
|---|---|---|---|
| [MusicBrainz](https://musicbrainz.org/doc/About/Data_License) — core data: artists, groups, relations, releases, links | The graph of artists and their connections | [CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/) | Nothing; the source is named as a courtesy |
| [MusicBrainz](https://musicbrainz.org/doc/About/Data_License) — supplementary data: genres and tags | Genre families (the colour of a star, the genre filter) | [CC BY-NC-SA 3.0](https://creativecommons.org/licenses/by-nc-sa/3.0/) | Attribution; **non-commercial use only**; what is derived from it is shared under the same licence |
| [Wikidata](https://www.wikidata.org/wiki/Wikidata:Licensing) | Influences, identifiers, links to Wikipedia | [CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/) | Nothing; named as a courtesy |
| [Wikipedia](https://foundation.wikimedia.org/wiki/Policy:Terms_of_Use) — article text | The introduction on an artist's About tab; snippets a story may rest on | [CC BY-SA 4.0](https://creativecommons.org/licenses/by-sa/4.0/) | Attribution with a link to the article and the licence, a note when the text is shortened; adaptations are shared under the same licence |
| [Discogs](https://data.discogs.com/) — the monthly data dumps | Credits: producers, engineers, performers and writers on releases | [CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/) | Nothing; named as a courtesy. Only the dumps are used, never the Discogs API |
| Sonstellation's own derived connections (side projects from shared members) | Extra connections between groups | CC0 1.0, as the MusicBrainz relations they are derived from | Shown as *derived*, with the relations they rest on |

The players of YouTube, Spotify and Deezer on the Listen tab are those services' own embedded players, loaded only when a visitor asks
for one. They are not data sources: nothing of theirs is stored.

ADR 0008 also records terms for sources that are **not in use**: ListenBrainz (allowed by decision D-26, but no dataset to import),
Last.fm (non-commercial terms, never imported) and the Cover Art Archive (no covers are shown).

### Why Sonstellation is non-commercial

The non-commercial posture (decision D-01) **follows from the data, not from the code licence**. The AGPL allows commercial use of the
code. The genre data from MusicBrainz does not allow commercial use of that data, and the share-alike terms of the genre data and of
Wikipedia's text travel with whatever is made from them. A commercial use of Sonstellation would first have to review every source
again; the code has a switch (`commercialMode`) that then withholds the non-commercial data, and ADR 0008 names what would have to be
replaced.

If you run your own installation you download this data yourself, from the sources, and you are the one who must keep to these terms.

## Software Sonstellation is built on

Every npm and NuGet package the repository resolves is listed with its version and licence in
[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md), which `tools/third-party-notices.mjs` writes from the lock files. That script stops
when a package declares a licence that is not on its accepted list, so a new kind of licence is always looked at by a person.

What was found, and why it is accepted (checked 2026-12-08):

| Licence | Where | Assessment |
|---|---|---|
| MIT, ISC, BSD-2-Clause, BSD-3-Clause, 0BSD | Most packages, among them Next.js, React, three.js, ASP.NET Core, Entity Framework Core | Permissive; the Free Software Foundation lists them as compatible with the GNU GPL ([licence list](https://www.gnu.org/licenses/license-list.html)). They ask that their copyright and permission notice stay with copies |
| Apache-2.0 | OpenTelemetry, the Anthropic SDK, sharp, TypeScript, Playwright, xUnit | Compatible with version 3 of the GPL, and so with the AGPL version 3 ([FSF licence list, Apache 2.0](https://www.gnu.org/licenses/license-list.html#apache2)); not with version 2, which is not in play here. Asks that the licence and any NOTICE file stay with copies |
| PostgreSQL Licence | Npgsql (the database driver) | A permissive licence close to MIT and BSD, [approved by the Open Source Initiative](https://opensource.org/license/postgresql). **Assumption:** compatible with the AGPL as those are; it was not found by name on the FSF list |
| LGPL-3.0-or-later | The prebuilt `libvips` libraries that come with `sharp` (optional, per platform; used by Next.js to resize images) | Compatible with the GPL and AGPL version 3 ([FSF licence list](https://www.gnu.org/licenses/license-list.html#LGPLv3)). The library is used unchanged, as a separate shared library. Whoever distributes an image that contains it must pass on its licence and say where its source is: <https://github.com/lovell/sharp-libvips> |
| MPL-2.0 | `lightningcss` (the CSS compiler behind Tailwind), build time only | Compatible with the GPL version 3 and later through its "secondary licences" clause ([FSF licence list](https://www.gnu.org/licenses/license-list.html#MPL-2.0)); not shipped |
| CC-BY-4.0 | `caniuse-lite` — browser support data used by the build tools | Data, not code. Attribution: browser support data from [caniuse.com](https://caniuse.com), CC BY 4.0 |
| BlueOak-1.0.0, Python-2.0, CC0-1.0 | A few build and test tools | Permissive or public-domain dedication; build and test only, not shipped. **Assumption** for BlueOak-1.0.0: permissive as its text reads; it was not found by name on the FSF list |

No package under a licence that is incompatible with distributing Sonstellation under AGPL-3.0-only was found: nothing proprietary,
nothing under the GPL version 2 only, nothing under a "source available" licence.

**Known gap.** The container images built from this repository contain the packages marked *Shipped with the application*, but not
yet a copy of this file, of `THIRD-PARTY-NOTICES.md` or of the packages' own licence texts. Until that is added (backlog), pass these
two files on with any image you give to someone else.

### Not in the package lists

- **Fonts.** The web tier's build downloads *Inter* and *Instrument Serif* through `next/font` and serves them itself. Both are
  published under the [SIL Open Font License 1.1](https://openfontlicense.org/) (Google Fonts keeps them under `ofl/`:
  [Inter](https://github.com/google/fonts/tree/main/ofl/inter),
  [Instrument Serif](https://github.com/google/fonts/tree/main/ofl/instrumentserif)). This site ships no font files.
- **Container images.** Docker Compose pulls PostgreSQL, Keycloak (Apache-2.0), the OpenTelemetry Collector (Apache-2.0) and Grafana's
  `otel-lgtm` image, and the application images are built on Microsoft's .NET images and Google's distroless Node.js image. They are
  separate programs under their own licences, fetched from their publishers by whoever runs `docker compose`; this repository holds
  none of them.
- **The Code of Conduct** is adapted from the [Contributor Covenant 3.0](https://www.contributor-covenant.org/version/3/0/),
  licensed under [CC BY-SA 4.0](https://creativecommons.org/licenses/by-sa/4.0/).
- **Screenshots** on this site and in the help show the app with data from the sources above (artist names, an excerpt of a Wikipedia
  introduction with its attribution).
