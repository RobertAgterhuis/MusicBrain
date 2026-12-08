// The design tokens (packages/design-tokens/tokens/*.tokens.json, W3C DTCG) as CSS custom properties with the names the app uses
// (--color-sky-950, --font-size-body, --radius-card …). The site reads the token files directly, so it needs no build of that package
// and no Style Dictionary; the value rules below are the ones of packages/design-tokens/build.mjs (`cssValue`).

/** The token files the site uses; the graph tokens are for the app's WebGL renderer. */
export const TOKEN_FILES = ["color.tokens.json", "typography.tokens.json", "layout.tokens.json", "motion.tokens.json"];

/** `{ value: 15, unit: "px" }` → "15px"; a font stack → a CSS list; a cubic bezier → `cubic-bezier(…)`; an alias → `var(--…)`. */
export function cssValue(type, value) {
  const alias = typeof value === "string" ? /^\{([^}]+)\}$/.exec(value) : null;
  if (alias) return `var(--${alias[1].replaceAll(".", "-")})`;
  if (type === "dimension" || type === "duration") return typeof value === "object" ? `${value.value}${value.unit}` : String(value);
  if (type === "fontFamily") return (Array.isArray(value) ? value : [value]).map((f) => (/\s/.test(f) ? `'${f}'` : f)).join(", ");
  if (type === "cubicBezier") return `cubic-bezier(${value.join(", ")})`;
  if (typeof value === "object") return null; // composite tokens (the graph's edge styles) are for the WebGL renderer, not for CSS
  return String(value);
}

/** Every token of a DTCG tree as `[name, cssValue]`, the type inherited from the nearest group that sets one. */
export function flatten(tree, path = [], type = undefined, out = []) {
  const here = tree.$type ?? type;
  if ("$value" in tree) {
    const value = cssValue(here, tree.$value);
    if (value !== null) out.push([path.join("-"), value]);
    return out;
  }
  for (const [key, child] of Object.entries(tree)) {
    if (key.startsWith("$") || child === null || typeof child !== "object") continue;
    flatten(child, [...path, key], here, out);
  }
  return out;
}

/** `:root { --name: value; … }` for the given token files, sorted by name. */
export function tokensCss(trees) {
  const all = trees.flatMap((tree) => flatten(tree)).sort((a, b) => (a[0] < b[0] ? -1 : a[0] > b[0] ? 1 : 0));
  return `/* Generated from packages/design-tokens/tokens/*.tokens.json — do not edit. */\n:root {\n${all
    .map(([name, value]) => `  --${name}: ${value};`)
    .join("\n")}\n}\n`;
}
