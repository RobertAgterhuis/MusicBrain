// ADR 0004: the open-redirect guard, in a module of its own (no imports) so the header's client component and the proxy's wall can use
// it without pulling in the sealing code. Tested with the session module (test/auth.test.ts).

/**
 * Open-redirect guard for `returnTo` after sign-in and sign-out: only a path on this site. Rejects absolute and protocol-relative URLs,
 * backslash tricks and control characters; anything else falls back to `fallback`.
 */
export function safeReturnTo(raw: string | null | undefined, fallback: string): string {
  if (!raw || raw.length > 512) return fallback;
  if (!raw.startsWith("/") || raw.startsWith("//") || raw.startsWith("/\\")) return fallback;
  if (/[\u0000-\u001f\u007f\\]/.test(raw)) return fallback;
  try {
    const url = new URL(raw, "http://sonstellation.invalid");
    const path = url.pathname + url.search;
    // Check the normalised path again: "/.//evil.example" becomes "//evil.example", which a browser reads as another host.
    if (url.origin !== "http://sonstellation.invalid" || path.startsWith("//") || path.includes("\\")) return fallback;
    return path;
  } catch {
    return fallback;
  }
}
