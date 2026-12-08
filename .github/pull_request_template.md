## What and why

<!-- Requirement IDs (FR-/NFR-/R-/AI-) or decisions (D-xx, ADR) this change implements, e.g. FR-001. Link the issue it closes. -->
Requirements:

## Tier of the touched code

<!-- quality/tiers.json decides; the most critical tier you touched. -->
- [ ] Critical (100 % line and branch, tests per condition, mutation ≥ 80 %)
- [ ] Standard (80 % line and branch)
- [ ] Low

## How it was checked

<!-- Which suites you ran, and what you could not run (the end-to-end journeys need the full music data and run locally, not in CI). -->

## Checklist

- [ ] New behaviour has a test; `dotnet format` and Prettier leave nothing to change
- [ ] Contract change? `contracts/openapi.json` and the client regenerated and committed; a breaking change is labelled
- [ ] No business logic in the frontend (ADR 0005 §2)
- [ ] UI text in `messages/en.json` **and** `nl.json`; help guides in `en` and `nl`; new terms in `docs/Terminology.md`
- [ ] UI changed? Playwright + axe journey passes, and a screenshot was compared side by side with `docs/design/screenshots`
- [ ] No pending migrations
- [ ] No secrets, tokens or personal data in code, logs, telemetry, screenshots or this pull request (ADR 0009, ADR 0015)
- [ ] Dependency changed? `THIRD-PARTY-NOTICES.md` regenerated (`node tools/third-party-notices.mjs`)
- [ ] Decisions recorded (ADR) or ideas parked in `docs/BACKLOG.md`
- [ ] Every commit is signed off (`git commit -s`, CONTRIBUTING.md); AI assistance, if any, is mentioned above
