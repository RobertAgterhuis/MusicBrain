// FR-092: note targets and limits as the web tier checks them before asking the API (rule note-v1 lives in the API's domain).
export const NOTE_KINDS = ["artist", "release-group", "relation"] as const;
export type NoteKind = (typeof NOTE_KINDS)[number];
export const MAX_NOTE = 10_000;

const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/;

export function noteTarget(kind: string, target: string): { kind: NoteKind; target: string } | null {
  const k = NOTE_KINDS.find((n) => n === kind);
  const t = target.toLowerCase();
  return k && UUID.test(t) ? { kind: k, target: t } : null;
}

/** Only web and mail links survive in a rendered note; everything else (javascript:, data:, relative paths) is dropped. */
export function safeNoteUrl(url: string): string | null {
  const trimmed = url.trim();
  if (!/^(https?:|mailto:)/i.test(trimmed)) return null;
  try {
    const parsed = new URL(trimmed);
    return ["http:", "https:", "mailto:"].includes(parsed.protocol) ? parsed.toString() : null;
  } catch {
    return null;
  }
}

/** The body the browser may send: a string of at most MAX_NOTE characters, and a version that is absent or a positive integer. */
export function noteBody(body: unknown): { body: string; version: number | null } | null {
  if (typeof body !== "object" || body === null) return null;
  const b = body as Record<string, unknown>;
  const version = b.version ?? null;
  if (typeof b.body !== "string" || b.body.length > MAX_NOTE) return null;
  if (version !== null && (typeof version !== "number" || !Number.isInteger(version) || version < 1)) return null;
  return { body: b.body, version: version as number | null };
}
