// D-60 (ADR 0021): the screen "Users and rights" — pure helpers shared by its server actions and components. The API decides and
// validates; this module only names what it answered, so every refusal gets its own words next to the control that caused it.
import { RIGHTS, ROLES, type Right, type Role } from "@/lib/access";
import type { components } from "@sonstellation/api-client";

export type ListedUser = components["schemas"]["ListedUserDto"];
export type UserList = components["schemas"]["UserListResponse"];

export const USER_ID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

export function isRole(value: unknown): value is Role {
  return typeof value === "string" && (ROLES as readonly string[]).includes(value);
}

export const STATUSES = ["invited", "active", "disabled"] as const;
export type Status = (typeof STATUSES)[number];

/** An entry's status as the screen knows it; anything else is shown as it is, without controls. */
export function statusOf(user: Pick<ListedUser, "status">): Status | null {
  return (STATUSES as readonly string[]).includes(user.status) ? (user.status as Status) : null;
}

/**
 * What a change of the list came to. The codes are the API's own (problem+json `code` of a 409): `already_listed`, `own_access`,
 * `last_administrator`, `not_applicable`. `invalid` carries the fields the API named; `gone` is a 404 (somebody removed the entry
 * meanwhile); `forbidden` — the caller's role no longer includes managing users.
 */
export type UserRefusal =
  "already_listed" | "own_access" | "last_administrator" | "not_applicable" | "invalid" | "gone" | "signedOut" | "forbidden" | "error";

const CONFLICTS: readonly UserRefusal[] = ["already_listed", "own_access", "last_administrator", "not_applicable"];

/** The refusal for a status that is not a success. A 409 without a code this screen knows is an error, not a guess. */
export function userRefusal(status: number, body: unknown): UserRefusal {
  if (status === 401) return "signedOut";
  if (status === 403) return "forbidden";
  if (status === 404) return "gone";
  if (status === 400) return "invalid";
  if (status === 409) {
    const code = typeof body === "object" && body !== null && "code" in body ? (body as { code: unknown }).code : null;
    return CONFLICTS.find((known) => known === code) ?? "error";
  }
  return "error";
}

/** "Delete my account" answered 409: the outcome the account page shows. Only the last administrator's refusal has its own words. */
export function deleteRefusal(body: unknown): "lastAdministrator" | "failed" {
  return userRefusal(409, body) === "last_administrator" ? "lastAdministrator" : "failed";
}

/** The fields a validation problem names (`errors` of a 400), lower-cased: `email`, `role`, `status`. */
export function invalidFields(body: unknown): string[] {
  if (typeof body !== "object" || body === null || !("errors" in body)) return [];
  const errors = (body as { errors: unknown }).errors;
  return typeof errors === "object" && errors !== null ? Object.keys(errors).map((field) => field.toLowerCase()) : [];
}

/** The address as typed, trimmed; null when there is nothing a server needs to be asked about (empty, or longer than an address can be). */
export function typedAddress(raw: unknown): string | null {
  if (typeof raw !== "string") return null;
  const value = raw.trim();
  return value.length >= 3 && value.length <= 254 && value.includes("@") ? value : null;
}

const ACCOUNT_STATES = ["none", "pending", "created", "linked", "failed"] as const;
const ACCOUNT_ERRORS = [
  "account_not_verified",
  "already_listed",
  "password_policy",
  "identity_refused",
  "identity_unavailable",
  "payload_expired",
  "configuration_missing",
] as const;

/**
 * The message id (under `users.account`) that says in words how far the worker is with an invited person's sign-in account. A failure
 * code this screen does not know gets the general sentence; the code itself is shown next to it by the caller.
 */
export function accountMessage(user: Pick<ListedUser, "account" | "accountError">): string {
  if (!(ACCOUNT_STATES as readonly string[]).includes(user.account)) return "unknown";
  if (user.account !== "failed") return user.account;
  const known = ACCOUNT_ERRORS.find((code) => code === user.accountError);
  return `failed.${known ?? "other"}`;
}

/** Which controls a row offers, and why not (rule access-guard-v1 as the API applies it — shown, not decided, here). */
export type RowControls = {
  /** Null = the controls work; otherwise the reason they are switched off, in the API's own code. */
  locked: "own_access" | "last_administrator" | null;
  canDisable: boolean;
  canEnable: boolean;
  /** A new temporary password: an invitation with an address, where the worker makes the account and has not linked an existing one. */
  canReissue: boolean;
};

export function rowControls(user: ListedUser, createsAccounts: boolean): RowControls {
  const status = statusOf(user);
  const locked = user.isYou ? "own_access" : user.isLastAdministrator ? "last_administrator" : null;
  return {
    locked,
    canDisable: locked === null && status === "active",
    canEnable: locked === null && status === "disabled",
    canReissue: createsAccounts && status === "invited" && user.email !== null && user.account !== "linked",
  };
}

/** The matrix as rows of rights and columns of roles, in the API's order, keeping only what this screen has words for. */
export function matrixRows(list: Pick<UserList, "matrix" | "allRights">): { roles: Role[]; rows: { right: Right; allowed: boolean[] }[] } {
  const roles = list.matrix.map((entry) => entry.role).filter(isRole);
  const rights = list.allRights.filter((right): right is Right => (RIGHTS as readonly string[]).includes(right));
  return {
    roles,
    rows: rights.map((right) => ({
      right,
      allowed: roles.map((role) => list.matrix.find((entry) => entry.role === role)?.rights.includes(right) ?? false),
    })),
  };
}
