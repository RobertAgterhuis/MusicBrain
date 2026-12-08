// FR-096: the vault's file name as the API offers it, reduced to what is safe in a Content-Disposition header (slug characters only).
const FALLBACK = "sonstellation-vault.zip";

export function vaultFileName(disposition: string | null): string {
  const match = /filename="?([^";]+)"?/i.exec(disposition ?? "");
  const name = match?.[1]?.trim() ?? "";
  return /^[a-z0-9][a-z0-9-]{0,90}\.zip$/.test(name) ? name : FALLBACK;
}

export type ExportOutcome = "signedOut" | "notFound" | "failed";

export function exportOutcome(value: string | undefined): ExportOutcome | null {
  return value === "signedOut" || value === "notFound" || value === "failed" ? value : null;
}

/** NFR-06: what the account page says after a download or deletion came back. */
export type AccountOutcome = "signedOut" | "failed" | "unconfirmed" | "lastAdministrator";

/** `lastAdministrator` (D-60): the only administrator asked to delete their account; nothing was deleted. */
export function accountOutcome(value: string | undefined): AccountOutcome | null {
  return value === "signedOut" || value === "failed" || value === "unconfirmed" || value === "lastAdministrator" ? value : null;
}

// FR-097: the re-import report as the API sends it, checked before the page shows it.
export const VAULT_MAX_UPLOAD = 8 * 1024 * 1024;

export const IMPORT_OUTCOMES = ["applied", "deleted", "unchanged", "conflict", "invalid", "ignored"] as const;
export type ImportOutcome = (typeof IMPORT_OUTCOMES)[number];

/** Reason codes the page explains; any other reason (a note-v1 message for "invalid") is shown as a generic line. */
export const IMPORT_REASONS = [
  "notANote",
  "noArtistId",
  "badNoteVersion",
  "badNoteId",
  "noNoteMarkers",
  "unsafePath",
  "tooLarge",
  "notText",
  "duplicateArtist",
  "unknownArtist",
  "tooMany",
] as const;
export type ImportReason = (typeof IMPORT_REASONS)[number];

export interface ImportItem {
  path: string;
  outcome: ImportOutcome;
  artist: string | null;
  reason: string | null;
  vaultText: string | null;
  currentText: string | null;
  currentVersion: number | null;
}

/** Upload refusals the page explains (from the API's problem `code`, or the BFF's own checks). */
export const UPLOAD_ERRORS = ["notAZip", "tooLarge", "tooManyFiles", "busy", "signedOut", "failed"] as const;
export type UploadError = (typeof UPLOAD_ERRORS)[number];

export function uploadError(value: unknown): UploadError {
  return (UPLOAD_ERRORS as readonly unknown[]).includes(value) ? (value as UploadError) : "failed";
}

export function isImportReason(value: string | null): value is ImportReason {
  return (IMPORT_REASONS as readonly (string | null)[]).includes(value);
}

const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
const str = (v: unknown, max: number) => (typeof v === "string" && v.length <= max ? v : v === null || v === undefined ? null : undefined);

/** The report's items when every one has the expected shape; null otherwise (the page then says the import is unavailable). */
export function importItems(body: unknown): ImportItem[] | null {
  if (typeof body !== "object" || body === null || !Array.isArray((body as { items?: unknown }).items)) return null;
  const items: ImportItem[] = [];
  for (const raw of (body as { items: unknown[] }).items) {
    if (typeof raw !== "object" || raw === null) return null;
    const r = raw as Record<string, unknown>;
    const path = str(r.path, 1024);
    const reason = str(r.reason, 500);
    const vaultText = str(r.vaultText, 20_000);
    const currentText = str(r.currentText, 20_000);
    const artist = str(r.artist, 36);
    const version = r.currentVersion ?? null;
    if (
      !path ||
      !(IMPORT_OUTCOMES as readonly unknown[]).includes(r.outcome) ||
      reason === undefined ||
      vaultText === undefined ||
      currentText === undefined ||
      artist === undefined ||
      (artist !== null && !UUID.test(artist)) ||
      (version !== null && !(Number.isInteger(version) && (version as number) >= 1))
    ) {
      return null;
    }
    items.push({
      path,
      outcome: r.outcome as ImportOutcome,
      artist: artist?.toLowerCase() ?? null,
      reason,
      vaultText,
      currentText,
      currentVersion: version as number | null,
    });
  }
  return items;
}
