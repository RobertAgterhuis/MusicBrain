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
export type AccountOutcome = "signedOut" | "failed" | "unconfirmed";

export function accountOutcome(value: string | undefined): AccountOutcome | null {
  return value === "signedOut" || value === "failed" || value === "unconfirmed" ? value : null;
}
