# 0020 — Public repository, licence and site (D-62)

- **Status:** Proposed (2026-12-08). The licence and the scope are the owner's decisions (D-62); the choices marked *Claude* below wait
  for the owner's confirmation. Nothing was changed on GitHub.
- **Date:** 2026-12-08
- **Decision makers:** the user (product owner: AGPL-3.0, release notes only, a site for users and developers), Claude (everything else)
- **Related:** D-01, D-10, D-14, D-36, D-55, D-57, D-58, D-59, D-60, D-62; NFR-03, NFR-05, NFR-07; ADR 0008 (data licences),
  ADR 0012 (languages), ADR 0013 (repository and CI); [NOTICE.md](../../NOTICE.md), [site/README.md](../../site/README.md)

## Context

D-62 (user, 2026-12-08): the repository is public as `github.com/RobertAgterhuis/sonstellation`; the code licence is **AGPL-3.0**;
"release" means the release notes, not GitHub Releases, tags or a release workflow; and there is a **GitHub Pages site** for end users
and developers that is brought up to date after every deployment.

Facts found while working this out:

- The repository had no licence file, no licence field in any package and no community files besides a pull-request template and
  `CODEOWNERS`. Without a licence, public code may be read but not used.
- The help guides (en/nl), the release notes, the install guide, the decision records, the terminology and the API contract already
  exist as files in the repository, written for readers. The app renders the guides with a small parser of its own
  (`frontend/src/lib/help`), which is pure TypeScript without imports from the framework.
- The app is used signed in, by invitation (D-58, D-36), with a person's own AI key (D-57); roles are being built (D-60); there is no
  hosted installation (D-59). A public site must say this and must not promise what does not exist.

## Requirements

- R1. An unmodified licence text, one SPDX identifier used everywhere, and an honest account of what the licence does and does not cover.
- R2. The site is generated from the repository's sources; nothing is maintained twice.
- R3. A broken link between documents fails the build.
- R4. Static files only: no server, no cookie, no request to another website; a strict content security policy.
- R5. WCAG 2.1 AA, usable at 390 px, English and Dutch for the end-user part.
- R6. Reproducible: the same commit gives the same site, byte for byte, with one command.
- R7. No personal detail of the owner beyond the public account name; no internal working notes on the site.

## Decisions

### 1. `AGPL-3.0-only` (Claude; the owner chose "AGPL-3.0")

`LICENSE` is the text of <https://www.gnu.org/licenses/agpl-3.0.txt>, byte for byte. The SPDX identifier is **`AGPL-3.0-only`**, in
every `package.json`, in `Directory.Build.props` (`PackageLicenseExpression`), in the README and on the site.

- *Why "only":* the owner chose version 3. "Or any later version" lets the Free Software Foundation change the terms of this code by
  publishing a new version, a text nobody has read yet. Whoever holds the copyright can widen "only" to "or later" at any time;
  narrowing "or later" afterwards is not possible for copies already given out.
- *Not taken — `AGPL-3.0-or-later`:* it is the FSF's recommendation and makes combining with code under a future (A)GPL version
  possible. No such version exists, and no dependency needs it.
- The copyright line is "Copyright (C) 2026 the Sonstellation contributors". No per-file licence headers are added (the SPDX field
  per package and the `LICENSE` file say it; headers on more than a thousand files are noise and a maintenance cost).

### 2. The data keeps its own licences, and that is what makes the project non-commercial

`NOTICE.md` separates three things: the project's own code (AGPL), third-party software (its own licences) and the music data
(MusicBrainz CC0 and CC BY-NC-SA 3.0, Wikidata CC0, Wikipedia CC BY-SA 4.0, Discogs CC0 — as ADR 0008 and `LicensePolicy` have it).
D-01's non-commercial posture follows from the data. The AGPL itself permits commercial use; saying otherwise would be an extra
restriction, which the licence does not allow (section 10: "You may not impose any further restrictions").

### 3. Third-party notices are generated, with an allow-list (Claude)

`tools/third-party-notices.mjs` writes `THIRD-PARTY-NOTICES.md` from the lock files (npm: `package-lock.json`, `site/package-lock.json`;
NuGet: `packages.lock.json` plus each package's `.nuspec`). It is deterministic (`--check` compares) and **stops on a licence that is not
on its accepted list**, so a new kind of licence is a decision, not an accident.

- *Not taken — a licence-scanner dependency* (`license-checker`, `nuget-license`): two more tools and their dependency trees for what is
  a read of three kinds of file.
- *Not yet:* the `--check` in CI. `ci.yml` belongs to no lane in this round; it is on the backlog.

### 4. Contributions: inbound = outbound, with a Developer Certificate of Origin (Claude)

A contribution is licensed under AGPL-3.0-only and the contributor keeps the copyright. Every commit is signed off
(`Signed-off-by`, DCO 1.1).

- *Why:* it asks nothing but a statement of origin, it is what contributors of free software expect, and it needs no legal entity.
- *Not taken — a contributor licence agreement:* it would let the owner relicense contributions later (for instance to sell a
  commercial licence), but it needs a legal text, a signing process and someone to be the counterparty, and it deters contributors.
  **Consequence the owner must know:** without one, changing the licence later needs the agreement of every contributor whose work is
  still in the code.
- *Not enforced yet:* nothing checks the sign-off. A DCO check on pull requests is a GitHub setting or app for the owner to choose.

### 5. Community files (Claude)

`README.md`, `CONTRIBUTING.md`, `CODE_OF_CONDUCT.md` (Contributor Covenant 3.0, adapted: reports go through GitHub's private reporting form, no e-mail address is published — user, 2026-12-08),
`SECURITY.md` (GitHub private vulnerability reporting; supported: `main`), `SUPPORT.md`, two issue forms and a `config.yml` that turns
blank issues off. Questions go to GitHub Discussions, bugs and concrete requests to issues.

- *No `README.nl.md`:* a second README would have to be kept in step by hand with every change. Dutch readers are served by the site
  (`/nl/`), which is generated from the Dutch help guides, and the README links there.
- Contact points are GitHub features only. No e-mail address is published.

### 6. The site: a small generator of our own, in `site/` (Claude)

`site/build.mjs` (Node 26, ES modules) reads the sources and writes `site/dist`. It **imports the app's own help modules**
(`frontend/src/lib/help/*.ts`, through Node's built-in type stripping), so a guide on the site is parsed exactly as in the app, the
glossary and the release notes come from the same functions, and the search in the browser is the app's scorer with its types removed.
Ordinary Markdown (the install guide, the decision records, the community files) is tokenised by `marked` and rendered by our own
renderer; the API reference is rendered from `contracts/openapi.json`; the colours and sizes come straight from the design-token files.

- *Why not a site framework* (Astro, Eleventy, Docusaurus, VitePress, MkDocs): each brings hundreds of packages and its own Markdown
  dialect, so the help guides' dialect (`{#id}` anchors, `shot:` screenshots, `{{diagram:…}}`) would be implemented twice and could
  drift; most put inline scripts or styles in the page, which the strict policy forbids; and the theme would be someone else's look.
  The generator is about 1,600 lines of JavaScript and 1,100 of CSS, with no framework to keep up with.
- *Why `marked` and not our own Markdown parser:* tables, nested lists and code fences in the repository's documents are CommonMark
  and GitHub's dialect; a hand-written parser for that is where the bugs would be. `marked` 18.4.1 is MIT, has no dependencies and is
  used for tokenising only — the HTML is ours, so raw HTML in a document is always escaped.
- *`site/` is a package of its own, not a workspace of the root:* the root `package.json` and lock file are edited by other lanes and
  by Dependabot's grouped updates; the site's three development dependencies (`marked`, Playwright, axe) stay out of the web image's
  dependency tree. Cost: one more lock file, added to `.github/dependabot.yml`.
- **Policy:** `default-src 'none'; script-src 'self'; style-src 'self'; img-src 'self'; font-src 'self'; connect-src 'self';
  base-uri 'none'; form-action 'none'` as a `<meta>` (GitHub Pages sets no headers of ours). No inline script or style, no font
  files (the system's fonts are used; shipping Inter is on the backlog), no analytics, no embeds.
- **Addresses:** English at the root, Dutch under `nl/`; `use/…` for people who use it, `build/…` for people who run or change it.
  Every link is absolute under a configurable base path (`/sonstellation/` by default, `/` for a custom domain).
- **Links:** a link from a document to another file becomes a link to that file's page when the site has one, and otherwise a link to
  the file on GitHub; a link to a file that does not exist stops the build, as does a link on a finished page that leads nowhere
  (`site/lib/links.mjs`).
- **Languages:** the end-user part exists in English and Dutch because its sources do. The developer part is English, except the
  Administration and Architecture guides, which the help has in both.
- **Screenshots:** only the help screenshots that a published guide shows. The design screenshots are not used (five of them show
  avatar initials).

### 7. Publishing: one workflow, called after a deployment (Claude)

`.github/workflows/pages.yml` builds, tests and link-checks on every pull request that touches a source of the site, and deploys only
from `main`: on a push that touches a source, by hand (`workflow_dispatch`), and when another workflow calls it (`workflow_call`).
"Updated after every deployment" is therefore one job in the deployment workflow, once that exists (ADR 0019 is not deployed):

```yaml
  site:
    needs: deploy
    permissions: { contents: read, pages: write, id-token: write }
    uses: ./.github/workflows/pages.yml
```

- *Not taken — `workflow_run` on the deployment workflow:* it needs the name of a workflow that does not exist yet, runs with the
  default branch's file whatever was deployed, and fails silently when the name changes.
- Only the deploy job has `pages: write` and `id-token: write`; pull requests never deploy. Actions are pinned by commit.
- The footer of every page names the commit and its date.

## Evaluation of the generator

| Criterion | Own generator + `marked` | A site framework | Publish the Markdown as it is (Jekyll on Pages) |
|---|---|---|---|
| Determinism | Same commit, same bytes (tested) | Usually; hashes and timestamps vary per tool | No control |
| Technology independence | Node only; output is plain files | Tied to the framework's releases | Tied to GitHub's Jekyll |
| Modularity | Small modules, each tested | Plugins | None |
| Coupling | Imports the app's help modules (wanted: one parser) | Would re-implement the help dialect | Cannot read the help dialect |
| Idempotency | Rebuild replaces the output | Same | Same |
| Security | Strict policy, no inline code, 1 run-time-free dependency | Larger supply chain; inline code common | Little control over the page |
| Scalability | 73 pages in about a second | Fine | Fine |
| Observability | Build lists every problem and exits 1 | Varies | None |
| Testability | Unit tests, whole-site tests, Playwright + axe | Possible | Hard |
| Maintainability | ~2,700 lines we own and must maintain | Upgrades of a framework | Least |
| Operational complexity | One command, one workflow | Same | Least |
| TCO | Our time when the sources' shape changes | Our time at each major version | No audience split, no search, no Dutch |

## Consequences

**Positive.** The repository can be used and contributed to under clear terms. The site cannot drift from the app's help, because it
is the same text through the same parser. A dead link between documents is found at build time (the first build found none in the
sources; it did find that the decision-record index stopped at 0017).

**Negative.** A generator to maintain. The site depends on the *shape* of the help modules: when `frontend/src/lib/help` changes its
exports, the site's build fails (visibly, in the pull-request check).

**Follow-up (backlog).**

- **AGPL section 13 — done 2026-12-08:** the app shows a "Source code" link on the sign-in screen, in the help shell and in the
  landing footer (`SourceLink`, `lib/source-code.ts`); `SONSTELLATION_SOURCE_URL` points it at a modified version's own source, and
  anything but a plain https address falls back to this repository. The static landing reads the setting when it is regenerated.
- Licence texts in the container images; the notices `--check` in CI; a DCO check; the help diagrams as data, so the site can draw
  them; Mermaid diagrams rendered at build time; fonts on the site; a custom domain.

## Known limitations

- **Not legal advice.** The compatibility notes in `NOTICE.md` rest on the licences the packages declare and on the FSF's and OSI's
  published lists; two licences (PostgreSQL, Blue Oak) are assessed by their text, which is marked as an assumption.
- **History.** Commits before 2026-12-08 were published without a licence, by one author working with an AI assistant (the commits
  say so in their trailers). The owner licenses them now. Whether and how far AI-assisted code is protected by copyright differs per
  country and is unsettled; the AGPL can only bind what copyright covers.
- The site's wording about the sign-in wall (D-58) and personal AI keys (D-57) describes the product **after** slices 4.7 and 4.8.
  The help guides it publishes are whatever is in the repository at that commit.
- Diagrams of the help's Architecture guide are drawn by a React component and are not on the site (a note says where they are);
  Mermaid diagrams in `docs/domain-model.md` are shown as their source.
- Only Chromium was used for the browser checks.
- Nothing on GitHub was changed or verified: Pages, Discussions and private vulnerability reporting must be switched on by the owner.
