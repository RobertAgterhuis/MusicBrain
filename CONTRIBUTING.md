# Contributing to Sonstellation

Thank you for wanting to help. This page says how the project works, so that a change can be reviewed and merged without surprises.
It is short on purpose; where a rule has a reason, the decision record with that reason is linked.

Sonstellation is a non-commercial project with one maintainer. Reviews happen when there is time for them.

## Before you start

- **A bug:** open an issue with the bug form. **A security problem:** do not open an issue; see [SECURITY.md](SECURITY.md).
- **An idea or a larger change:** start a discussion or an issue first. Scope is kept deliberately: ideas that do not fit the current
  phase go to [docs/BACKLOG.md](docs/BACKLOG.md), not into a pull request.
- **A decision** (a new dependency, another way to store or compute something, anything that changes a rule) needs an architecture
  decision record: copy the template in [docs/adr/README.md](docs/adr/README.md). An accepted record is not rewritten; a later
  decision is added to it as a dated amendment or supersedes it.
- Everyone taking part follows the [Code of Conduct](CODE_OF_CONDUCT.md).

## Set up

You need the .NET SDK named in `global.json`, the Node version in `.nvmrc` and Docker. The commands are in the
[Developing section of the README](README.md#developing). In short:

```bash
cp .env.example .env && bash infra/setup/new-env.sh --dev
docker compose -f infra/docker-compose.yml --env-file .env up -d
dotnet build backend/Sonstellation.slnx
npm ci && npm run generate:api && npm run dev -w @sonstellation/frontend
```

Never commit `.env`, a key, a token or a password. Secrets live in the environment or are entered on the admin screen
([ADR 0009](docs/adr/0009-secrets-management.md)); CI scans every commit with gitleaks.

## Branches and pull requests

- Never commit to `main`. Work on a branch and open a **pull request**; open it as a draft from your first push, so that CI runs on
  every push.
- A pull request is merged when CI is green and the maintainer has reviewed it. `CODEOWNERS` asks for the maintainer's review on
  everything.
- Keep a pull request to one subject. Fill in the template: the requirement ids, the tier of the code you touched, the checklist.

## Commit messages

- English, one line that says what changed, in the present tense; a body when the why is not obvious.
- **Name the requirement or decision** the change belongs to where there is one: `FR-050`, `NFR-02`, `R-05`, `AI-02` (from
  [docs/PRODUCT_BRIEF.md](docs/PRODUCT_BRIEF.md)) or a decision id `D-58` or `ADR 0018`. The ids are stable; commits, tests and
  decision records all use them.
- **Sign off every commit** (`git commit -s`), see [below](#licence-of-your-contribution).

## Definition of done

A change is done when all of this holds:

1. It **builds** with warnings as errors, and `dotnet format` and Prettier leave nothing to change.
2. **Tests pass, and new behaviour has a test.** How strict depends on the criticality tier of the code (`quality/tiers.json`):
   *Critical* code needs 100 % line and branch coverage, tests designed per condition, and survives mutation testing; *Standard* code
   needs 80 %; *Low* is reported only. If you add Critical code, add it to `quality/tiers.json` and to the mutation scope.
3. Where the **user interface** changed: the end-to-end journey passes with the accessibility check (Playwright and axe), in English
   and Dutch, and you compared a screenshot **side by side with the design** in `docs/design/screenshots`. The look is part of done.
4. **No pending migrations**: the EF Core model and the migrations agree.
5. The **API contract** is regenerated and committed when an endpoint or a contract type changed (see below).
6. Decisions are recorded (a decision record) and ideas are parked ([docs/BACKLOG.md](docs/BACKLOG.md)).

## Tests

```bash
dotnet test backend/Sonstellation.slnx                                    # unit, architecture and integration tests
dotnet test backend/Sonstellation.slnx --filter "Category!=Docker"        # without the tests that need Docker
npm run format:check && npm run lint && npm run typecheck && npm test     # the JavaScript workspaces
npm run build                                                             # the web tier builds
```

- **Tests run on throwaway databases only.** Integration tests start their own PostgreSQL in a container (Testcontainers) with
  versioned fixture data. Never point a test, a migration or an experiment at a database someone else uses.
- **Mutation testing** of the Critical code: `dotnet stryker --config-file ../../stryker-config.json` in
  `backend/src/Sonstellation.Domain`.
- **AI evaluations** run on recorded model outputs, so they need no key:
  `dotnet run --project backend/tools/Sonstellation.Evals -- check --evals evals`. No API key ever goes into CI.
- **End-to-end journeys** (`npm run e2e -w @sonstellation/frontend`) need a running stack with the full music data and are run
  locally, not in CI; [frontend/README.md](frontend/README.md) says what they need. If you cannot run them, say so in the pull request.
- **The website:** `cd site && npm ci && npm test && npm run build`; the build fails on a broken link between documents.

## Conventions

- **Two spellings, on purpose** ([ADR 0012](docs/adr/0012-languages-and-spelling.md)): the **user interface and the docs use British
  English** (colour, centre, neighbourhood, -ise); **API paths, JSON fields and code identifiers use American English**
  (`/neighborhood`, `color`).
- **English and Dutch from the first screen.** Every text a user sees goes into `frontend/messages/en.json` **and**
  `frontend/messages/nl.json`, and help guides into `frontend/content/help/en` and `nl`. A new concept gets its row in
  [docs/Terminology.md](docs/Terminology.md) (and its Dutch definition in `docs/Terminology.nl.md`) **before** it is used: one term
  per concept per language.
- **Rules are pure code with a name and a version** (`path-rule-v2`). The same input gives the same output; when a rule's outcome
  changes, its version changes. Rules live in the domain layer and have no dependency on the database, the web framework or an AI SDK;
  architecture tests enforce the layers ([ADR 0001](docs/adr/0001-architecture-style.md)).
- **No business logic in the web tier.** It renders, keeps the session and calls the API through the generated client.
- **The API contract is generated from the code** ([ADR 0010](docs/adr/0010-openapi-code-first.md)): build the API, run
  `npm run generate:api`, and commit `contracts/openapi.json` and the client. CI fails on drift and on a breaking change. Keep the
  XML `<summary>` of contract types and endpoints on one line.
- **Every fact keeps its source and licence**, and nothing is sent to an AI model outside the allow-listed bundle
  ([ADR 0008](docs/adr/0008-data-licensing-per-source.md), [ADR 0007](docs/adr/0007-ai-provider-abstraction.md)).
- **Dependencies:** pinned to an exact version, with a lock file; no new dependency for something small. A new dependency must have a
  licence that `tools/third-party-notices.mjs` accepts — run it after any dependency change and commit `THIRD-PARTY-NOTICES.md`.
  GitHub Actions are pinned by commit SHA with the tag as a comment.
- **Line endings are LF**; `.gitattributes` takes care of it.

## Licence of your contribution

Sonstellation's code is licensed under the GNU Affero General Public License, version 3 only (`AGPL-3.0-only`, [LICENSE](LICENSE)).
**What you contribute is licensed under the same terms**; you keep your copyright. There is no contributor licence agreement to sign.

Instead, the project uses the [Developer Certificate of Origin 1.1](https://developercertificate.org/): by adding a line

```text
Signed-off-by: Your Name <your address>
```

to each commit (`git commit -s` writes it) you state that you wrote the change or otherwise have the right to submit it under the
project's licence. Use a name and an address you are content to have in the public history; a GitHub `noreply` address is fine.

**If an AI assistant helped** write the change, say so in the pull request. You are the one who signs off: read it, test it, and be
sure you may submit it. Much of this repository was written that way, and its commits say so in their trailers.

Do not copy code, text or designs from other products, and do not add data: Sonstellation imports its data from the sources at run
time, and each source has its own licence ([NOTICE.md](NOTICE.md)).
