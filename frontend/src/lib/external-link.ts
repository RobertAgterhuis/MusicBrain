// 4.0m: a link to another website opens in its own tab; links inside Sonstellation (relative paths, #anchors, the BFF routes, sign-in and
// sign-out, downloads) and mail links stay in the same tab. `ownOrigin` is the page's origin when known; without it every absolute web
// link counts as external.

const ABSOLUTE_WEB = /^https?:\/\//i;
const PROTOCOL_RELATIVE = /^\/\/[^/]/;

/** True when the href leads to a website on another origin (absolute http(s) or protocol-relative `//host`). */
export function isExternalHref(href: string, ownOrigin?: string): boolean {
  const h = href.trim();
  if (!ABSOLUTE_WEB.test(h) && !PROTOCOL_RELATIVE.test(h)) return false;
  let own: URL | null = null;
  try {
    own = ownOrigin ? new URL(ownOrigin) : null;
  } catch {
    own = null;
  }
  try {
    const url = new URL(h, own ? own.origin : "https://sonstellation.invalid");
    if (url.protocol !== "http:" && url.protocol !== "https:") return false;
    return own ? url.origin !== own.origin : true;
  } catch {
    return false;
  }
}

/** The rel for a new-tab link: the given tokens (license, nofollow, ugc) in their order, then noopener and noreferrer if missing; each once. */
export function newTabRel(extra?: string): string {
  const tokens = [...(extra ?? "").split(/\s+/), "noopener", "noreferrer"].filter(Boolean);
  return [...new Set(tokens.map((t) => t.toLowerCase()))].join(" ");
}
