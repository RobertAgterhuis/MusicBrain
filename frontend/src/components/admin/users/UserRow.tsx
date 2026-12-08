"use client";
// D-60: one entry of the user list with its controls — role, disable / enable, a new temporary password, remove. Native forms with
// server actions; the outcome of each is announced next to the control that caused it. The caller's own row and the last
// administrator's row have their controls switched off, with the reason in words (the API refuses those changes anyway).
import { useActionState, useId } from "react";
import { useTranslations } from "next-intl";
import { changeRole, changeStatus, reissuePassword, removeUser, type RowState } from "@/app/[locale]/admin/users/actions";
import { TemporaryPassword } from "@/components/admin/users/TemporaryPassword";
import { ROLES } from "@/lib/access";
import { accountMessage, isRole, rowControls, statusOf, type ListedUser } from "@/lib/users";

const BUTTON =
  "min-h-11 rounded-pill border border-glass-border px-4 py-1.5 text-small text-text-primary hover:border-accent-starlight disabled:opacity-60";
const IDLE: RowState = { status: "idle" };

export function UserRow({ user, createsAccounts, invitedAt }: { user: ListedUser; createsAccounts: boolean; invitedAt: string }) {
  const t = useTranslations("users");
  const id = useId();
  const [role, roleAction, rolePending] = useActionState<RowState, FormData>(changeRole, IDLE);
  const [status, statusAction, statusPending] = useActionState<RowState, FormData>(changeStatus, IDLE);
  const [removal, removeAction, removePending] = useActionState<RowState, FormData>(removeUser, IDLE);
  const [password, passwordAction, passwordPending] = useActionState<RowState, FormData>(reissuePassword, IDLE);
  const controls = rowControls(user, createsAccounts);
  const locked = controls.locked !== null;
  const known = statusOf(user);
  const who = user.email ?? t("list.addressUnknownShort");
  const account = accountMessage(user);
  const lockId = `${id}-locked`;

  const said = (state: RowState, testId: string) => (
    <p role="status" className="mt-1 text-caption text-text-secondary" data-status={state.status} data-testid={testId}>
      {state.status === "done" ? (
        t(`row.done.${state.what}`)
      ) : state.status === "refused" ? (
        <span className="text-state-danger" data-reason={state.reason}>
          {t(`refusal.${state.reason}`)}
        </span>
      ) : null}
    </p>
  );

  return (
    <tr className="border-t border-glass-border align-top text-text-secondary" data-testid="user-row" data-user={user.email ?? user.id}>
      <th scope="row" className="px-4 py-3 text-left font-normal text-text-primary">
        {user.email ? (
          <span className="break-all">{user.email}</span>
        ) : (
          <span className="text-text-secondary" data-testid="user-address-unknown">
            {t("list.addressUnknown")}
          </span>
        )}
        {user.isYou ? (
          <span
            className="ml-2 rounded-pill border border-glass-border px-2 py-0.5 text-caption text-text-secondary"
            data-testid="user-you"
          >
            {t("list.you")}
          </span>
        ) : null}
      </th>
      <td className="px-4 py-3" data-testid="user-status" data-value={user.status}>
        {known ? t(`status.${known}`) : user.status}
      </td>
      <td className="px-4 py-3">
        <form action={roleAction} className="flex flex-wrap items-center gap-2">
          <input type="hidden" name="id" value={user.id} />
          <label htmlFor={`${id}-role`} className="sr-only">
            {t("row.roleOf", { who })}
          </label>
          <select
            id={`${id}-role`}
            name="role"
            key={user.role}
            defaultValue={isRole(user.role) ? user.role : undefined}
            disabled={locked}
            aria-describedby={locked ? lockId : undefined}
            className="min-h-11 rounded-card border border-glass-border bg-sky-900 px-2 py-1 text-small text-text-primary disabled:opacity-60"
            data-testid="user-role"
          >
            {ROLES.map((r) => (
              <option key={r} value={r}>
                {t(`roles.${r}`)}
              </option>
            ))}
          </select>
          <button type="submit" disabled={locked || rolePending} aria-describedby={locked ? lockId : undefined} className={BUTTON}>
            {t("row.saveRole")}
            <span className="sr-only"> {t("row.forWho", { who })}</span>
          </button>
        </form>
        {said(role, "user-role-status")}
      </td>
      <td className="px-4 py-3" data-testid="user-account" data-value={user.account}>
        {t(`account.${account}` as "account.none")}
        {user.account === "failed" && user.accountError ? (
          <>
            {" "}
            <code className="text-caption text-text-muted">{user.accountError}</code>
          </>
        ) : null}
      </td>
      <td className="px-4 py-3">
        {user.invitedBy ? t("list.invitedByAt", { who: user.invitedBy, when: invitedAt }) : t("list.addedAt", { when: invitedAt })}
      </td>
      <td className="px-4 py-3">
        {locked ? (
          <p id={lockId} className="mb-2 text-caption text-text-secondary" data-testid="user-locked" data-reason={controls.locked}>
            {t(`locked.${controls.locked!}`)}
          </p>
        ) : null}
        <div className="flex flex-wrap items-start gap-2">
          {known === "active" || known === "disabled" ? (
            <form action={statusAction}>
              <input type="hidden" name="id" value={user.id} />
              <input type="hidden" name="status" value={known === "active" ? "disabled" : "active"} />
              <button
                type="submit"
                disabled={locked || statusPending}
                aria-describedby={locked ? lockId : undefined}
                className={BUTTON}
                data-testid={known === "active" ? "user-disable" : "user-enable"}
              >
                {t(known === "active" ? "row.disable" : "row.enable")}
                <span className="sr-only"> {t("row.forWho", { who })}</span>
              </button>
            </form>
          ) : null}
          {controls.canReissue ? (
            <form action={passwordAction}>
              <input type="hidden" name="id" value={user.id} />
              <button type="submit" disabled={passwordPending} className={BUTTON} data-testid="user-new-password">
                {t("row.newPassword")}
                <span className="sr-only"> {t("row.forWho", { who })}</span>
              </button>
            </form>
          ) : null}
          {locked ? (
            <button type="button" disabled aria-describedby={lockId} className={BUTTON} data-testid="user-remove-locked">
              {t("row.remove")}
              <span className="sr-only"> {t("row.forWho", { who })}</span>
            </button>
          ) : (
            <details data-testid="user-remove">
              <summary className={`${BUTTON} inline-flex cursor-pointer items-center`}>
                {t("row.remove")}
                <span className="sr-only"> {t("row.forWho", { who })}</span>
              </summary>
              <form action={removeAction} className="mt-2 flex max-w-xs flex-col gap-2">
                <input type="hidden" name="id" value={user.id} />
                <label className="flex items-start gap-2 text-caption text-text-secondary">
                  <input type="checkbox" name="confirm" required className="mt-1" data-testid="user-remove-confirm" />
                  <span>{t("row.removeConfirm", { who })}</span>
                </label>
                <button type="submit" disabled={removePending} className={BUTTON} data-testid="user-remove-submit">
                  {t("row.removeSubmit")}
                </button>
              </form>
            </details>
          )}
        </div>
        {said(status, "user-status-status")}
        {said(removal, "user-remove-status")}
        <div role="status" data-status={password.status} data-testid="user-password-status">
          {password.status === "password" ? (
            password.temporaryPassword ? (
              <TemporaryPassword email={user.email} password={password.temporaryPassword} />
            ) : (
              <p className="mt-1 text-caption text-text-secondary">{t("invite.linked")}</p>
            )
          ) : password.status === "refused" ? (
            <p className="mt-1 text-caption text-state-danger" data-reason={password.reason}>
              {t(`refusal.${password.reason}`)}
            </p>
          ) : null}
        </div>
      </td>
    </tr>
  );
}
