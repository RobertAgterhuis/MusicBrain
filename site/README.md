# The Sonstellation website

The generator of <https://robertagterhuis.github.io/sonstellation/> (GitHub Pages). Nothing on the site is written here twice: every
page is generated from a file elsewhere in the repository. The decision and its alternatives are in
[ADR 0020](../docs/adr/0020-public-repository-licence-and-site.md).

## Build, look, test

Node 26 (`.nvmrc`); no Docker, no running application.

```bash
cd site
npm ci
npm run build      # writes dist/ for https://<owner>.github.io/sonstellation/
npm run serve      # http://127.0.0.1:43117/sonstellation/
npm test           # unit tests and a whole-site build in memory: links, determinism, policy, nothing local
npm run e2e        # builds both variants, serves them on ports 43117 and 43118, Playwright + axe at 1440 and 390 wide
```

`npm run e2e` needs a browser once: `npx playwright install chromium`.

For a custom domain the site is served from the root: `node build.mjs --base / --origin https://example.org`. All options are at the
top of [build.mjs](build.mjs).

The build **stops with exit code 1** and lists every problem when a source cannot be rendered, when a document links to a file that
does not exist, or when a finished page links to a page or an anchor the site does not have. Two builds of the same commit are
identical byte for byte.

## Where each page comes from

| Pages | Source |
|---|---|
| Home, *Use it*, *Run or build it* | `content/strings.mjs` (the only prose that lives here; English and Dutch) |
| `use/guides/*`, `build/administration/`, `build/architecture/` (also under `nl/`) | The app's help guides, `frontend/content/help/{en,nl}/*.md`, parsed by the app's own parser (`frontend/src/lib/help`) |
| `use/glossary/` | `docs/Terminology.md`, `docs/Terminology.nl.md`, through the app's glossary module |
| `use/release-notes/` | `release.md`, `release.nl.md` |
| `build/install/`, `build/domain-model/`, `build/terminology/`, `build/processing-register/` | `docs/install.md`, `docs/domain-model.md`, `docs/Terminology.md`, `docs/privacy/processing-register.md` |
| `build/adr/` and one page per record | `docs/adr/*.md`; the index is made from the records themselves |
| `build/api/` | `contracts/openapi.json` |
| `build/quality/` | `quality/tiers.json` and the job names of `.github/workflows/ci.yml` |
| `build/contributing/`, `security/`, `support/`, `code-of-conduct/` | The community files in the repository root |
| `build/licences/` and below | `NOTICE.md`, `THIRD-PARTY-NOTICES.md`, `LICENSE` |
| Screenshots | `frontend/public/help/{en,nl}/` — only the ones a published guide shows |
| Colours, sizes, spacing | `packages/design-tokens/tokens/*.json` |

A link in a document to another file of the repository becomes a link to that file's page when the site has one, and a link to the
file on GitHub otherwise.

## Adding a page

- **A new help guide** appears by itself once it is in the app's guide list (`frontend/src/lib/help/guides.ts`); guides of the group
  *Administration* and *Architecture* land under `build/`, the rest under `use/guides/`.
- **A new decision record** appears by itself.
- **Another document:** add it to `DOCS` in `lib/site.mjs`, give it a one-line summary in `content/strings.mjs` (`docSummaries`) and
  add its path to the filters in `.github/workflows/pages.yml`. Read it first for local paths, names and anything else that should
  not be public.

## Rules the pages keep

- Static files only. No cookies, no analytics, no request to another website (the tests check this).
- A strict content security policy in a `<meta>` element (`lib/layout.mjs`): no inline script, no inline style, no `style` attribute.
- WCAG 2.1 AA; usable at 390 px; everything but the search works without JavaScript.
- English is British English; the end-user part exists in Dutch too.
- No personal details, no internal working notes.

## Publishing

`.github/workflows/pages.yml` checks every pull request that touches a source and deploys from `main`. It can be started by hand and
can be called from a deployment workflow (`workflow_call`); the header of that file shows the three lines to add.

## Known limitations

- The diagrams of the Architecture guide are drawn by a React component in the app; the site shows a note where they would be.
- Mermaid diagrams in ordinary documents are shown as their source.
- Node prints an `ExperimentalWarning` for `stripTypeScriptTypes` during the build: the search module shipped to the browser is the
  app's TypeScript with its types removed by Node itself.
- `tools/og-image.mjs` (the preview image for social media) and `tools/screenshots.mjs` are run by hand; `assets/og.png` is committed.
