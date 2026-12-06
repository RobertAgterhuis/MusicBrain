// FR-111: the consent scopes and the outcomes the "AI and your notes" page shows. Pure, so the form handling is unit-tested.
export const CONSENT_SCOPES = ["notes", "personalLinks"] as const;
export type ConsentScope = (typeof CONSENT_SCOPES)[number];

export type ConsentOutcome = "granted" | "revoked" | "failed" | "signedOut";

export function isConsentScope(value: unknown): value is ConsentScope {
  return typeof value === "string" && (CONSENT_SCOPES as readonly string[]).includes(value);
}

/** A form's scope and action, or null when either is not one we know (nothing is sent then). */
export function consentAction(scope: unknown, action: unknown): { scope: ConsentScope; grant: boolean } | null {
  if (!isConsentScope(scope) || (action !== "grant" && action !== "revoke")) return null;
  return { scope, grant: action === "grant" };
}

export function consentOutcome(value: string | undefined): ConsentOutcome | null {
  return value === "granted" || value === "revoked" || value === "failed" || value === "signedOut" ? value : null;
}
