"use client";
// D-60: invite somebody — an address and a role. Native form with a server action; every refusal is said next to the field it is about.
import { useActionState, useId } from "react";
import { useTranslations } from "next-intl";
import { inviteUser, type InviteState } from "@/app/[locale]/admin/users/actions";
import { TemporaryPassword } from "@/components/admin/users/TemporaryPassword";
import { ROLES } from "@/lib/access";

const INPUT = "mt-1 min-h-11 w-full rounded-card border border-glass-border bg-sky-900 px-3 py-2 text-body text-text-primary";

export function InviteForm({ createsAccounts }: { createsAccounts: boolean }) {
  const t = useTranslations("users");
  const id = useId();
  const [state, action, pending] = useActionState<InviteState, FormData>(inviteUser, { status: "idle" });
  const refused = state.status === "refused" ? state : null;
  const emailError = refused && (refused.fields.includes("email") || refused.reason === "already_listed");
  const roleError = refused?.fields.includes("role") ?? false;
  const general = refused && !emailError && !roleError;
  return (
    <div className="rounded-panel glass p-5" data-testid="invite">
      {/* key: a refused attempt shows the values again (React resets the form after an action). */}
      <form action={action} key={refused ? `${refused.email}|${refused.role}` : "new"} className="grid gap-4 md:grid-cols-[2fr_1fr_auto]">
        <div>
          <label htmlFor={`${id}-email`} className="text-small text-text-secondary">
            {t("invite.email")}
          </label>
          <input
            id={`${id}-email`}
            name="email"
            type="email"
            required
            maxLength={254}
            autoComplete="off"
            spellCheck={false}
            defaultValue={refused?.email ?? ""}
            aria-invalid={emailError ? true : undefined}
            aria-describedby={`${id}-email-hint${emailError ? ` ${id}-email-error` : ""}`}
            className={INPUT}
            data-testid="invite-email"
          />
          <p id={`${id}-email-hint`} className="mt-1 text-caption text-text-muted">
            {t(createsAccounts ? "invite.emailHint" : "invite.emailHintProvider")}
          </p>
          {emailError ? (
            <p id={`${id}-email-error`} className="mt-1 text-caption text-state-danger" data-testid="invite-email-error">
              {t(refused.reason === "already_listed" ? "refusal.already_listed" : "invite.emailInvalid")}
            </p>
          ) : null}
        </div>
        <div>
          <label htmlFor={`${id}-role`} className="text-small text-text-secondary">
            {t("invite.role")}
          </label>
          <select
            id={`${id}-role`}
            name="role"
            defaultValue={refused?.role || "user"}
            aria-invalid={roleError ? true : undefined}
            aria-describedby={roleError ? `${id}-role-error` : undefined}
            className={INPUT}
            data-testid="invite-role"
          >
            {ROLES.map((role) => (
              <option key={role} value={role}>
                {t(`roles.${role}`)}
              </option>
            ))}
          </select>
          {roleError ? (
            <p id={`${id}-role-error`} className="mt-1 text-caption text-state-danger">
              {t("invite.roleInvalid")}
            </p>
          ) : null}
        </div>
        <div className="md:pt-6">
          <button
            type="submit"
            disabled={pending}
            className="min-h-11 rounded-pill bg-accent-starlight px-5 py-2 text-small font-medium text-sky-950 disabled:opacity-60"
            data-testid="invite-submit"
          >
            {t("invite.submit")}
          </button>
        </div>
      </form>
      <div role="status" data-status={state.status} data-reason={refused?.reason} data-testid="invite-status">
        {state.status === "invited" ? (
          <>
            <p className="mt-4 text-small text-text-primary">{t("invite.done", { email: state.email })}</p>
            {state.temporaryPassword ? (
              <TemporaryPassword email={state.email} password={state.temporaryPassword} />
            ) : (
              <p className="mt-2 text-caption text-text-secondary">{t(createsAccounts ? "invite.linked" : "invite.providerInvites")}</p>
            )}
          </>
        ) : general ? (
          <p className="mt-4 text-small text-state-danger">{t(`refusal.${refused.reason}`)}</p>
        ) : null}
      </div>
    </div>
  );
}
