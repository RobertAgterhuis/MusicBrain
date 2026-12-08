// D-49 / ADR 0018 "Slice 4.2" and "Review of 4.2" (C-L3, C-M3): what the proxy does with a page request, given the installation's phase.
// Until setup is completed every page leads to it; while the API cannot say (starting, down, an answer nobody knows) a page waits — the
// app is never served ungated on a guess. No Node-only imports: the proxy loads this module.

export type GatePhase = "not_started" | "in_progress" | "completed" | "unavailable" | null;
export type GateOutcome = "pass" | "redirect" | "starting";

/** Pages that stay reachable before setup is completed: the setup screen itself and the administration guide it links to. */
const SETUP_EXEMPT = /^\/(?:(?:en|nl)\/)?(?:setup|help\/administration)(?:\/|$)/;

/** `null` (no API configured: a static build) and `completed` gate nothing; only page loads (GET, HEAD) are gated. */
export function setupGate(phase: GatePhase, method: string, pathname: string): GateOutcome {
  if (phase === null || phase === "completed") return "pass";
  if ((method !== "GET" && method !== "HEAD") || SETUP_EXEMPT.test(pathname)) return "pass";
  return phase === "unavailable" ? "starting" : "redirect";
}

export type StartingText = { title: string; text: string; retry: string };

const escapeHtml = (text: string) =>
  text.replace(/[&<>"']/g, (c) => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" })[c] as string);

/** Seconds after which the waiting page asks again. */
export const STARTING_RETRY_SECONDS = 5;

/**
 * The page shown while the API cannot say whether setup is completed: self-contained (no script, no app code: the app's own pages need
 * the API), reloads itself, and is never cached or indexed. Colours are the design tokens' night sky and starlight.
 */
export function startingPage(locale: string, t: StartingText): string {
  return `<!doctype html>
<html lang="${escapeHtml(locale)}">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<meta name="robots" content="noindex, nofollow">
<meta http-equiv="refresh" content="${STARTING_RETRY_SECONDS}">
<title>${escapeHtml(t.title)} · Sonstellation</title>
<style>
html{color-scheme:dark}
body{margin:0;min-height:100vh;display:grid;place-items:center;background:#05070f;color:#e8ecf7;font:16px/1.6 system-ui,sans-serif}
main{max-width:34rem;padding:2rem}
h1{font-size:2rem;line-height:1.15;margin:0 0 1rem;font-weight:500}
p{margin:0 0 .75rem;color:#b9c2d8}
</style>
</head>
<body>
<main data-testid="setup-starting">
<h1>${escapeHtml(t.title)}</h1>
<p>${escapeHtml(t.text)}</p>
<p role="status">${escapeHtml(t.retry)}</p>
</main>
</body>
</html>
`;
}
