// Small HTML helpers. Everything the generator writes goes through `esc`; there is no raw pass-through of source text.

/** Text or an attribute value, escaped. */
export function esc(text) {
  return String(text).replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;").replace(/"/g, "&quot;").replace(/'/g, "&#39;");
}

/** ` name="value"` for every attribute that has a value; `true` gives a bare attribute. */
export function attrs(map) {
  let out = "";
  for (const [name, value] of Object.entries(map)) {
    if (value === undefined || value === null || value === false) continue;
    out += value === true ? ` ${name}` : ` ${name}="${esc(value)}"`;
  }
  return out;
}

/**
 * GitHub's heading anchors, so `#how-long-it-takes` in a source document lands on the same heading here: lower case, punctuation dropped,
 * spaces to hyphens, and `-1`, `-2` … for a repeated heading.
 */
export function createSlugger() {
  const seen = new Map();
  return (text) => {
    const base = text
      .trim()
      .toLowerCase()
      .replace(/[^\p{L}\p{M}\p{N}\p{Pc}\- ]/gu, "")
      .replace(/ /g, "-");
    const count = seen.get(base) ?? 0;
    seen.set(base, count + 1);
    return count ? `${base}-${count}` : base;
  };
}

/** A short stable fingerprint of a file's content, for cache-busting asset URLs. */
export async function fingerprint(content) {
  const { createHash } = await import("node:crypto");
  return createHash("sha256").update(content).digest("hex").slice(0, 10);
}
