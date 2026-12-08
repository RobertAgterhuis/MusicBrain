# Security

## Reporting a vulnerability

**Please do not report a security problem in a public issue, discussion or pull request.**

Report it in private through GitHub: open the repository's **Security** tab and choose **Report a vulnerability**
(<https://github.com/RobertAgterhuis/sonstellation/security/advisories/new>). Only the maintainer can read the report. You need a GitHub
account; no other private channel exists at the moment.

Please include:

- what an attacker could do, and who is affected (an anonymous visitor, a signed-in user, an administrator, someone on the same computer);
- the steps to reproduce it, on an installation of your own — never on someone else's;
- the commit you tested, and how the installation was started (Docker Compose as in `docs/install.md`, or from source);
- anything that limits it (a setting, a role, a network position).

Do not include secrets, other people's personal data or the contents of someone's installation.

## What to expect

Sonstellation has one maintainer and no paid support. A report is read and answered as soon as that is possible; there is no promised
response time. You will hear whether the report is accepted, what will be done and when a fix is on `main`. Please give the fix time
to land before you publish details; if you plan to publish on a date, say so in the report.

There is no bug bounty.

## Supported versions

| Version | Supported |
|---|---|
| The `main` branch | Yes: fixes land here |
| Anything else (older commits, forks, branches) | No |

There are no numbered releases yet; a fix is a commit on `main`.

## In scope

The code in this repository:

- the web tier (`frontend/`): sign-in and session handling, the backend-for-frontend routes, the first-run setup screen and its
  "this computer only" rules, the content security policy, rendering of user-written Markdown;
- the API and the worker (`backend/`): authorisation, the owner scoping of personal data (row-level security), share links, the
  export and import of vaults, the handling of keys entered on the admin screen, the AI prompt boundary (what may reach a model),
  downloads and imports of source data;
- the installation files (`infra/`): the Compose file, the Keycloak realm file, the setup and break-glass scripts;
- the build and delivery (`.github/`): the workflows and what they are allowed to do;
- this site (`site/`).

## Out of scope

- Vulnerabilities in the software Sonstellation runs on (PostgreSQL, Keycloak, Docker, .NET, Node.js, npm and NuGet packages): report
  those to their projects. A report that a vulnerable version is **reachable through Sonstellation** is in scope.
- An installation that is set up against the install guide: for example one whose setup screen was opened to a network before setup
  was finished, or one exposed without TLS. `docs/install.md` says what the installation relies on.
- What an administrator of an installation, or someone with access to its host or its `.env`, can do. They are trusted by design.
- Denial of service by volume, social engineering, and findings of automated scanners without a way to exploit them.
- The content of the music data. A wrong fact is corrected at its source (MusicBrainz, Wikidata, Wikipedia, Discogs).

## How the project guards itself

Every pull request is scanned: CodeQL for C# and TypeScript, dependency review, Dependabot alerts and updates, Trivy on the container
images and gitleaks for secrets. Third-party GitHub Actions are pinned by commit. Security-relevant code is in the Critical tier of
[quality/tiers.json](quality/tiers.json), with full coverage and mutation testing.
