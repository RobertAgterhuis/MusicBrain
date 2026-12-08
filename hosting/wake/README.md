# The "waking up" front page

A static page for an installation whose containers scale to zero (D-59, [ADR 0019](../../docs/adr/0019-azure-hosting-on-a-budget.md)).
It wakes the app, says honestly that it is waiting (elapsed time, no invented percentage) and forwards the visitor to the page they asked
for as soon as the app answers. Plain HTML, CSS and JavaScript: **no build step, no dependency, no request to anyone but the app**.
Target: Azure Static Web Apps, Free plan.

## Files

| File | What it is |
|---|---|
| `index.html`, `wake.css`, `star.svg` | The page; colours and fonts copied from `packages/design-tokens/tokens` |
| `config.js` | **The deployment's addresses** — the only file with settings |
| `wake-core.mjs` | Pure logic: address checks, target, states, language (unit-tested) |
| `wake.mjs` | Probing, rendering, forwarding |
| `staticwebapp.config.json` | Headers (strict Content-Security-Policy, `noindex`) and the fallback that serves the page on every path |
| `test/`, `e2e/` | `node:test` suite; Playwright + axe against stand-ins for the app and sign-in |

## Before uploading: three places name the app

Replace the placeholder origins **`https://app.example.invalid`** (the app) and **`https://id.example.invalid`** (Keycloak) with the real
ones, in:

1. `config.js` — `appOrigin`, `signInOrigin`;
2. `staticwebapp.config.json` — the `Content-Security-Policy` (`img-src`, `connect-src`);
3. `index.html` — the two links (inside `<noscript>` and `#open`).

`npm test` fails when the three do not agree. An origin is scheme and host only (`https://app.example.org`): no path, no trailing slash.

## How it behaves

- **The bookmark is this page**, on any path: `https://<front page>/nl/artist/…?lens=sound` forwards to the same path, query and fragment
  on the app. The target is the configured origin plus this page's own path — it is never read from a parameter, and the result is checked
  to be on the app's origin (no open redirect).
- **Readiness**: by default a `GET` of `readinessPath` (`/en/help`, open without sign-in) on the app, readable because the app's ingress
  allows this page's origin (`frontPageOrigin` in `infra/bicep`). Only `200` counts: a cold web tier answers `503` until the API answers.
  `probe: "image"` loads `readinessPath` as a picture instead, for an edge without CORS (set it to `/icon.svg`; that proves the web tier only).
- **Sign-in**: for a page behind sign-in the page also waits until Keycloak answers anything at all, so the visitor does not land on a
  sign-in redirect that hangs. Help pages and shared maps do not wait for it.
- **Already awake**: forwarded within a fraction of a second; the message is not shown at all.
- **Timeout** (`timeoutSeconds`, default 180): a clear message, *Try again*, and a plain link.
- **Back button**: the forward replaces this page in the history, so *Back* never returns to a page that forwards again; a page restored
  from the browser's cache shows a link instead of forwarding.
- **No JavaScript**: a plain link to the app.
- English or Dutch by the browser's language, with a switch that is remembered; nothing moves under reduced motion.

## Tests

```bash
npm test                 # in this folder: 11 unit tests, no dependencies
# from the repository root, after `npm ci` (uses the repository's Playwright and axe):
npx playwright test -c hosting/wake/e2e/playwright.config.ts
```

`WAKE_SCREENSHOTS=<folder>` keeps pictures of the states; `WAKE_CHROMIUM=<path>` uses a Chromium that is already installed. The checks
start their own servers on free loopback ports and touch no running installation.

## Upload

See [`infra/bicep/README.md`](../../infra/bicep/README.md), step 8. The folder is uploaded as it is (`test/` and `e2e/` may be left out).
