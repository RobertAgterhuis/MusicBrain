# 0006 — Design tokens as a separate package

- **Status:** Accepted (Phase 0 gate, 2026-12-04)
- **Date:** 2026-12-04
- **Decision makers:** the user (product owner), Claude (proposal)
- **Related:** brief §6.2 ("themed with FabricSuite design-system tokens … if the token package does not exist yet, create it as a separate,
  reusable package and raise an ADR"); D-12, D-15; ADR 0005; kit rules 06, 20 (not applicable)

## Context

The brief asks for Tailwind + shadcn/ui themed with **FabricSuite design-system tokens**, held in one package and consumed by the Tailwind config.

Facts:
- **No such package exists.** The kit (`fabric-suite-rules@e0405e6`) keeps its tokens inside each Blazor product's `layout.css` (kit rule 06,
  *"rename prefix; keep the tokens"*). There is no JSON source of truth and no npm package.
- Sonstellation is **not a FabricSuite product** and carries no FabricSuite branding (kit summary, rules 06 and 20). The visual direction is
  its own: a dark "night sky" canvas, luminous nodes and restrained typography.
- The **W3C Design Tokens Community Group format** reached its first stable version, 2025.10, on 28 October 2025. It is a community-group
  report, not a W3C standard ([announcement](https://w3.org/community/design-tokens/2025/10/28/design-tokens-specification-reaches-first-stable-version/),
  [Format Module 2025.10](https://www.w3.org/community/reports/design-tokens/CG-FINAL-format-20251028/)).
- **Style Dictionary** v4 reads DTCG tokens (`$value`, `$type`), and v5 is reported to build on the 2025.10 format. Style Dictionary is
  named among the reference implementations
  ([DTCG announcement](https://w3.org/community/design-tokens/2025/10/28/design-tokens-specification-reaches-first-stable-version/),
  [Style Dictionary changelog](https://github.com/amzn/style-dictionary/blob/main/CHANGELOG.md)).

Tokens must cover:
- **Graph colours:** genre-family colours (FR-012) and edge styles per relation type (FR-011).
- **Personal-layer accents:** a distinct style for personal links (FR-093).
- **UI surface, text and focus colours:** these must meet WCAG 2.1 AA contrast (FR-100).
- **Motion durations:** with reduced-motion values (FR-102).
- **Spacing and typography.**

The **design spec** (D-12, Superdesign canvas) is the source of the values. This ADR fixes only the mechanism.

## Options

### A — Separate package `packages/design-tokens`: DTCG JSON → Style Dictionary → CSS variables + Tailwind theme + TS constants
One source of truth. Outputs:
- `tokens.css` (CSS custom properties, dark default, light variant if ever needed);
- a Tailwind v4 `@theme` file;
- typed TS constants for the WebGL graph, because Sigma cannot read CSS variables in shaders.

### B — Tokens inline in the Next.js app's Tailwind config / `globals.css`
The simplest option. But the WebGL graph needs the same colours in JS, so values get duplicated, and nothing is reusable by another app.

### C — Adopt the kit's `layout.css` tokens and extend them
Follows the kit's habit, but those tokens are FabricSuite-branded Blazor/Radzen CSS without a JSON source. It conflicts with "no FabricSuite
branding".

## Evaluation

| Criterion | A — package, DTCG + Style Dictionary | B — inline in app | C — kit CSS |
|---|---|---|---|
| Determinism | + build output is a pure function of the JSON; committed snapshot test | 0 | 0 |
| Technology independence | + DTCG is tool-neutral; outputs to CSS, Tailwind and TS (and later Figma/Superdesign import) | − Tailwind-only | − Radzen CSS |
| Modularity | + one package, one responsibility | − mixed into the app | − |
| Coupling | + app and graph depend on generated outputs only | − graph duplicates values | − |
| Idempotency | + regenerating gives identical files (checked in CI) | n/a | n/a |
| Security | 0 no secrets, no runtime | 0 | 0 |
| Scalability | + reusable by a second app (admin UI, a future FabricSuite adoption) | − | − |
| Observability | 0 | 0 | 0 |
| Testability | + contrast test (WCAG AA pairs) and snapshot test on the JSON | − contrast only via axe at runtime | − |
| Maintainability | + change a colour once | − two places (CSS and graph) | − foreign branding to strip |
| Operational complexity | 0 one build step in the workspace | + none | 0 |
| TCO | + small | + smallest now, grows with duplication | − |

## Decision

1. Create **`packages/design-tokens`** (npm workspace package `@sonstellation/design-tokens`) with the source in **DTCG 2025.10 JSON**
   (`src/*.tokens.json`): `color` (surface, text, accent, focus, genre families, relation types, personal), `dimension`, `fontFamily`,
   `fontWeight`, `duration`, `cubicBezier`, `shadow`/glow.
2. Build with **Style Dictionary** (pinned major, exact version in the lockfile) into `dist/`:
   - `tokens.css`: CSS custom properties, prefix `--sn-`;
   - `theme.css`: the Tailwind v4 `@theme` block, consumed by the frontend and mapped to shadcn/ui's variables;
   - `tokens.ts`: typed constants for Sigma programs and the 3D mode.
3. **Tests in the package:**
   - every text/background pair declared in `contrast-pairs.json` passes WCAG 2.1 AA (4.5:1 normal text, 3:1 large text and UI components);
   - a snapshot of `dist/` (identical output for identical input);
   - every `RelationType` and `GenreFamily` of the domain model has a token. The list is generated from the OpenAPI enums, so the check fails
     on a missing one.
4. **Naming is product-neutral** (`--sn-color-genre-rock`, not FabricSuite names). The package is shaped so the FabricSuite could adopt it later
   with its own token values. That is a generic option for the kit, but it is **not** pursued now (no scope creep; noted in `docs/BACKLOG.md` by
   the parent if wanted).
5. Values come from the approved design spec (D-12). Until the gate, the package holds placeholder values marked `"$description": "placeholder"`.

## Consequences

- **Positive:**
  - One place for every colour. The WebGL graph and the HTML UI always match.
  - Contrast is checked before any UI is built.
  - The design spec can be expressed in tokens and handed to the Superdesign canvas.
- **Negative:**
  - One more build step and package in the workspace.
  - Style Dictionary's DTCG support has evolved between v4 and v5. We pin the version and test the output.
- **Next:**
  - Phase 0: skeleton package with placeholder tokens and the tests.
  - After the design gate: the real values.

## Known limitations

- The DTCG format is stable but still evolving (not a W3C Recommendation). Later revisions may need a migration of the JSON.
- WebGL glow and bloom effects are approximations of the tokens (shader parameters), not CSS. The visual match is checked by screenshot review,
  not by a unit test.
