# @sonstellation/frontend

Next.js (App Router) frontend of Sonstellation (ADR 0005). Phase 0: skeleton only — no UI until the design gate.

- `npm run dev` / `build` / `lint` / `typecheck` / `test` (run from the repository root with `-w @sonstellation/frontend`, or the root scripts).
- Languages: next-intl, `/{locale}/…` with `en` (British English) and `nl`; semantic message ids in `messages/*.json` (ADR 0012).
- Styling: Tailwind v4 themed only by `@sonstellation/design-tokens` (ADR 0006).
- API: only through `@sonstellation/api-client` (ADR 0010). No business logic here.
- Security headers / CSP baseline in `next.config.ts`; nonce-based CSP in Phase 1.
- Observability: `src/instrumentation.ts` (OpenTelemetry, ADR 0015).
- Tier: Low (UI glue) — covered by Playwright + axe journeys from Phase 1.
