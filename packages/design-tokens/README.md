# @sonstellation/design-tokens

Design tokens of Sonstellation in the W3C Design Tokens (DTCG) format, built with Style Dictionary (ADR 0006).

- **Source:** `tokens/*.tokens.json` (values from `.superdesign/design-system.md`, direction D-17).
- **Build:** `npm run build` → `dist/tokens.css` (CSS variables), `dist/tailwind-theme.css` (Tailwind v4 `@theme`), `dist/tokens.js` + `.d.ts`
  (constants for the WebGL graph renderer), `dist/tokens.json` (flat, for tests). Deterministic output, no timestamps.
- **Test:** `npm test` — WCAG contrast of text tokens on `sky.950` / `sky.900`, a style for every relation type, a colour for every genre family.
- **Tier:** Low (rendering glue), but its tests guard accessibility and the domain vocabulary.
