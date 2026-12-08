// D-57 "AI and your key": every user brings their own AI key; the solution never uses anybody else's. Pure helpers for the page, its form
// handler and the refusals the narration and question panels show, so they are unit-tested without a browser.

/** Refusals that are settled on the "AI and your key" page (or by signing in), not by trying again. */
export const OWN_KEY_CODES = ["sign_in_required", "no_key", "key_other_endpoint", "key_refused", "cap_reached"] as const;
export type OwnKeyCode = (typeof OWN_KEY_CODES)[number];

export function isOwnKeyCode(value: unknown): value is OwnKeyCode {
  return typeof value === "string" && (OWN_KEY_CODES as readonly string[]).includes(value);
}

/**
 * Where a refusal sends the visitor: to sign in (and then back to this page), or to the page where they enter their key or raise their
 * cap. `returnTo` must be a path on this site; anything else falls back to the AI page.
 */
export function ownKeyHref(code: OwnKeyCode, locale: string, returnTo: string): string {
  const aiPage = `/${locale}/me/ai`;
  if (code !== "sign_in_required") return code === "cap_reached" ? `${aiPage}#cap` : `${aiPage}#key`;
  const back = /^\/(?!\/)[^\\\s]*$/.test(returnTo) ? returnTo : aiPage;
  return `/api/auth/login?returnTo=${encodeURIComponent(back)}`;
}

export type OwnAiOutcome = "keySaved" | "keyRemoved" | "capSaved" | "keyInvalid" | "capInvalid" | "failed" | "signedOut";

export function ownAiOutcome(value: string | undefined): OwnAiOutcome | null {
  return value === "keySaved" ||
    value === "keyRemoved" ||
    value === "capSaved" ||
    value === "keyInvalid" ||
    value === "capInvalid" ||
    value === "failed" ||
    value === "signedOut"
    ? value
    : null;
}

/** Rule own-ai-key-v1 (the API checks it again): 1 to 500 visible ASCII characters, no spaces. Whitespace around a pasted key is dropped. */
export const MAX_KEY_LENGTH = 500;

export function cleanKey(value: unknown): string | null {
  if (typeof value !== "string") return null;
  const key = value.trim();
  return key.length >= 1 && key.length <= MAX_KEY_LENGTH && /^[\x21-\x7e]+$/.test(key) ? key : null;
}

export const MAX_CAP_EUR = 1000;

/** A cap as typed ("7,50" or "7.50"): 0 to 1,000 euro in whole cents, or null. */
export function parseCap(value: unknown): number | null {
  if (typeof value !== "string") return null;
  const raw = value.trim().replace(",", ".");
  if (!/^\d{1,4}(\.\d{1,2})?$/.test(raw)) return null;
  const cap = Number(raw);
  return cap <= MAX_CAP_EUR ? cap : null;
}

export type OwnAiAction = { kind: "setKey"; key: string } | { kind: "removeKey" } | { kind: "setCap"; cap: number };

/** The form's action, or the outcome to show when it cannot be sent. Nothing of a refused key is kept or echoed. */
export function ownAiAction(action: unknown, key: unknown, cap: unknown): OwnAiAction | OwnAiOutcome {
  switch (action) {
    case "setKey": {
      const cleaned = cleanKey(key);
      return cleaned === null ? "keyInvalid" : { kind: "setKey", key: cleaned };
    }
    case "removeKey":
      return { kind: "removeKey" };
    case "setCap": {
      const parsed = parseCap(cap);
      return parsed === null ? "capInvalid" : { kind: "setCap", cap: parsed };
    }
    default:
      return "failed";
  }
}

/** Share of the cap used, 0 to 100, for the meter; a cap of zero is full. */
export function capUsedPercent(spentEur: number, capEur: number): number {
  if (!(capEur > 0)) return 100;
  const share = Math.round((spentEur / capEur) * 100);
  return Number.isFinite(share) ? Math.max(0, Math.min(100, share)) : 0;
}
