// D-60: which sections of the admin screen a set of rights shows (rule rights-matrix-v1 decides the rights; this only maps them to the
// screen). Pure; the API checks every call behind a section again.
import { can, type Right } from "@/lib/access";

export const ADMIN_SECTIONS = ["settings", "sourceData", "database", "deletions", "audit", "users"] as const;
export type AdminSection = (typeof ADMIN_SECTIONS)[number];

/** The right each section needs. Settings and the keys of external services are one section: both are "change settings". */
export const SECTION_RIGHT: Record<AdminSection, Right> = {
  settings: "change-settings",
  sourceData: "run-data-updates",
  database: "run-maintenance",
  deletions: "handle-deleted-accounts",
  audit: "see-audit",
  users: "manage-users",
};

/** The change log's actions this screen has words for (`admin.audit.actions.*`); any other is shown by its own name. */
export const AUDIT_ACTIONS = [
  "setting_changed",
  "credential_set",
  "credential_cleared",
  "account_deletion_handled",
  "job_cancel_requested",
  "data_update_requested",
  "update_check_requested",
  "maintenance_requested",
  "first_admin_requested",
  "setup_finished",
  "installation_adopted",
  "user_invited",
  "user_role_changed",
  "user_disabled",
  "user_enabled",
  "user_removed",
  "user_first_sign_in",
  "user_password_reissued",
  "user_adopted",
  "user_address_recorded",
] as const;
export type AuditAction = (typeof AUDIT_ACTIONS)[number];

export function isAuditAction(value: string): value is AuditAction {
  return (AUDIT_ACTIONS as readonly string[]).includes(value);
}

/** The sections for these rights, in the screen's order. */
export function adminSections(rights: readonly string[]): AdminSection[] {
  return ADMIN_SECTIONS.filter((section) => can(rights, SECTION_RIGHT[section]));
}
