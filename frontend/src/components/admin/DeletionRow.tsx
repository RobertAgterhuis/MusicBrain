"use client";
// NFR-06 / D-42: one deleted user whose sign-in account the admin removes in Keycloak by hand (the subject is the Keycloak user id), then
// confirms here. Native form with a server action; the result is announced politely.
import { useActionState } from "react";
import { useTranslations } from "next-intl";
import { resolveDeletion, type DeletionState } from "@/app/[locale]/admin/actions";

export function DeletionRow({ id, issuer, subject, deletedAt }: { id: string; issuer: string; subject: string; deletedAt: string }) {
  const t = useTranslations("admin.deletions");
  const [state, action, pending] = useActionState<DeletionState, FormData>(resolveDeletion, { status: "idle" });
  return (
    <li className="rounded-card glass flex flex-wrap items-center gap-3 px-3 py-2 text-small" data-testid="account-deletion">
      <span className="text-text-secondary">
        {t("entry", { when: deletedAt })} · <code className="text-text-primary">{subject}</code> ·{" "}
        <span className="text-text-muted">{issuer}</span>
      </span>
      <form action={action} className="ml-auto">
        <input type="hidden" name="id" value={id} />
        <button
          type="submit"
          disabled={pending}
          className="rounded-pill border border-glass-border px-3 py-1 text-text-primary hover:border-accent-starlight disabled:opacity-60"
        >
          {t("resolve")}
        </button>
      </form>
      <p role="status" className="w-full text-caption text-text-secondary" data-status={state.status}>
        {state.status === "idle" ? null : t(`status.${state.status}`)}
      </p>
    </li>
  );
}
