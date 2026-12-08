// Draws the Open Graph image (assets/og.png, 1200 × 630) that link previews show. It is a committed file, not a build step: the site
// build must not need a browser. Run `npm run og` after changing the name, the tagline or the tokens it uses, and commit the result.
// The picture is made only of the design tokens and the logo mark: no screenshot, no photo, no font file.
import { readFileSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";
import { chromium } from "@playwright/test";
import { strings } from "../content/strings.mjs";
import { esc } from "../lib/html.mjs";
import { TOKEN_FILES, tokensCss } from "../lib/tokens.mjs";

const here = dirname(fileURLToPath(import.meta.url));
const tokens = tokensCss(TOKEN_FILES.map((f) => JSON.parse(readFileSync(join(here, "../../packages/design-tokens/tokens", f), "utf8"))));

// Star positions from a fixed seed, so the picture is the same on every run.
let seed = 20261208;
const random = () => (seed = (seed * 1664525 + 1013904223) >>> 0) / 2 ** 32;
const stars = Array.from({ length: 140 }, () => {
  const size = random() < 0.85 ? 1 : 2;
  return `radial-gradient(${size}px ${size}px at ${(random() * 100).toFixed(2)}% ${(random() * 100).toFixed(2)}%, rgb(255 255 255 / ${(0.35 + random() * 0.5).toFixed(2)}), transparent 60%)`;
}).join(",\n");

const html = `<!doctype html><html lang="en"><head><meta charset="utf-8"><style>
${tokens}
html, body { margin: 0; }
body {
  width: 1200px; height: 630px; display: flex; flex-direction: column; align-items: center; justify-content: center; gap: 28px;
  color: var(--color-text-primary); font-family: Georgia, 'Times New Roman', serif; text-align: center;
  background: ${stars},
    radial-gradient(ellipse 60% 55% at 50% 45%, rgb(92 64 168 / 0.45), transparent 72%),
    radial-gradient(ellipse 35% 30% at 70% 22%, rgb(255 138 91 / 0.1), transparent 70%),
    var(--color-sky-950);
}
svg { width: 120px; height: 120px; color: var(--color-accent-starlight); filter: drop-shadow(0 0 28px rgb(245 198 107 / 0.55)); }
h1 { margin: 0; font-size: 104px; font-weight: 400; letter-spacing: 0.01em; }
p { margin: 0; font-size: 38px; color: var(--color-text-secondary); font-family: Georgia, 'Times New Roman', serif; }
</style></head><body>
<svg viewBox="0 0 24 24" aria-hidden="true"><path fill="currentColor" d="M12 0c.6 6.4 5 11 12 12-7 1-11.4 5.6-12 12-.6-6.4-5-11-12-12 7-1 11.4-5.6 12-12Z"/></svg>
<h1>${esc(strings.en.siteName)}</h1>
<p>${esc(strings.en.tagline)}</p>
</body></html>`;

const browser = await chromium.launch();
const page = await browser.newPage({ viewport: { width: 1200, height: 630 }, deviceScaleFactor: 1 });
await page.setContent(html);
await page.screenshot({ path: join(here, "../assets/og.png"), type: "png" });
await browser.close();
console.log("assets/og.png written.");
