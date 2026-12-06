// D-41: a share link's token is the authorisation to see a map, so it must never reach telemetry (traces are kept and readable by operators).
// Pure: replaces the token in any URL, path or span name with a placeholder.
const SHARE_TOKEN_IN_PATH = /(\/shared\/(?:maps\/)?)[A-Za-z0-9_-]{22}(?=$|[/?#\s"])/g;

export function redactShareTokens(value: string): string {
  return value.replace(SHARE_TOKEN_IN_PATH, "$1{token}");
}

/** The span fields a processor may have to rewrite: its name and every string attribute. */
export type RedactableSpan = { name: string; attributes: Record<string, unknown> };

export function redactSpan(span: RedactableSpan): void {
  const name = redactShareTokens(span.name);
  if (name !== span.name) (span as { name: string }).name = name;
  for (const [key, value] of Object.entries(span.attributes)) {
    if (typeof value === "string") {
      const clean = redactShareTokens(value);
      if (clean !== value) span.attributes[key] = clean;
    }
  }
}
