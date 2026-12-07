# @sonstellation/frontend

Next.js (App Router) frontend of Sonstellation (ADR 0005). Phase 1: landing search and the artist page with the sky (slice 1.6).

- `npm run dev` / `build` / `lint` / `typecheck` / `test` (run from the repository root with `-w @sonstellation/frontend`, or the root scripts).
- Languages: next-intl, `/{locale}/…` with `en` (British English) and `nl`; semantic message ids in `messages/*.json` (ADR 0012).
- Styling: Tailwind v4 themed only by `@sonstellation/design-tokens` (ADR 0006).
- API: only through `@sonstellation/api-client` (ADR 0010), server-side, base URL from `SONSTELLATION_API_URL`. The browser
  calls the BFF routes under `/api` (CSP `connect-src 'self'`). No business logic here.
- Sky: `src/sky/port.ts` (`SkyRenderer` port), seeded layout in a worker (`src/sky/layout.ts`), three.js renderer as a lazy
  chunk (`src/sky/three/`, ADR 0016). URL state in `src/state/url-state.ts` (nuqs parsers).
- E2E: `npm run e2e` (Playwright + axe; Microsoft Edge channel locally, `PW_CHANNEL=` for bundled Chromium). Needs the API with
  the full dump: `SONSTELLATION_API_URL=http://127.0.0.1:8080`. The signed-in journeys need
  `infra/keycloak/provision-dev-users.sh` run once: it adds the Playwright server (`http://localhost:3100`) to the web client's
  redirect URIs — the realm file does not allow it — and creates the `e2e-*` users. `SCREENSHOTS=1` refreshes `docs/design/screenshots/impl-*.png`.
- Security headers / CSP baseline in `next.config.ts`; nonce-based CSP in Phase 1.
- Observability: `src/instrumentation.ts` (OpenTelemetry, ADR 0015).
- Tier: Low (UI glue) — covered by Playwright + axe journeys; picking, labels and keyboard are Standard (ADR 0016).
