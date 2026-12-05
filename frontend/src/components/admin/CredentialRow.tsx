"use client";

// ADR 0009: write-only key entry. The field is always empty (the stored value is never sent to the browser); only the hint and who/when show.
import { useActionState, useId } from "react";
import { useTranslations } from "next-intl";
import { clearCredential, saveCredential, type CredentialState } from "@/app/[locale]/admin/actions";
import type { CredentialKind } from "@/lib/admin-kinds";

export function CredentialRow({ kind, isSet, detail }: { kind: CredentialKind; isSet: boolean; detail: string | null }) {
  const t = useTranslations("admin.credentials");
  const id = useId();
  const [saved, save, saving] = useActionState<CredentialState, FormData>(saveCredential, { status: "idle" });
  const [cleared, clear, clearing] = useActionState<CredentialState, FormData>(clearCredential, { status: "idle" });
  const latest = cleared.status !== "idle" && (saved.status === "idle" || clearing) ? cleared : saved;
  const service = t(`kind.${kind}`);

  return (
    <li className="rounded-card glass p-4" data-testid={`credential-${kind}`}>
      <div className="flex flex-wrap items-baseline justify-between gap-2">
        <h3 className="text-body text-text-primary">{service}</h3>
        <p className="text-caption text-text-secondary" data-testid={`credential-${kind}-status`}>
          <span className={isSet ? "text-state-success" : "text-text-muted"}>{isSet ? t("set") : t("notSet")}</span>
          {detail ? <span> · {detail}</span> : null}
        </p>
      </div>
      <form action={save} className="mt-3 flex flex-wrap items-end gap-3">
        <input type="hidden" name="kind" value={kind} />
        <label htmlFor={`${id}-value`} className="sr-only">
          {t("newValue", { service })}
        </label>
        <input
          id={`${id}-value`}
          name="value"
          type="password"
          autoComplete="off"
          spellCheck={false}
          placeholder={t("newValue", { service })}
          className="min-w-0 flex-1 rounded-card border border-glass-border bg-sky-800/80 px-3 py-2 text-small text-text-primary"
        />
        <button type="submit" disabled={saving} className="rounded-pill border border-glass-border px-4 py-2 text-small text-text-primary">
          {t("save")}
        </button>
      </form>
      {isSet ? (
        <form action={clear} className="mt-2">
          <input type="hidden" name="kind" value={kind} />
          <button type="submit" disabled={clearing} className="text-caption text-text-secondary underline underline-offset-2">
            {t("clear")}
          </button>
        </form>
      ) : null}
      <p role="status" className="mt-2 text-caption text-text-secondary" data-testid={`credential-${kind}-message`}>
        {latest.status === "idle" ? null : t(latest.status)}
      </p>
    </li>
  );
}
