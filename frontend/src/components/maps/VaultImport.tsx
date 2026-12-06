"use client";

// FR-097: bring notes back from an exported Obsidian vault. The ZIP goes to the BFF as the raw body; the report lists what was applied,
// what was left alone and why, and every conflict with both texts — the visitor keeps one of them. Keeping the vault's text is an ordinary
// note save against the version shown (a stale version is refused, never overwritten).
import { useId, useState } from "react";
import { useTranslations } from "next-intl";
import { isImportReason, importItems, uploadError, VAULT_MAX_UPLOAD, type ImportItem, type UploadError } from "@/lib/vault";

type State = { kind: "idle" } | { kind: "busy" } | { kind: "refused"; error: UploadError } | { kind: "done"; items: ImportItem[] };

type Choice = "vault" | "kept" | "stale" | "failed";
type ReportItem = ImportItem & { key: string };

const button = "rounded-pill border border-glass-border px-3 py-1 text-small text-text-primary hover:border-accent-starlight";

export function VaultImport({ locale }: { locale: string }) {
  const t = useTranslations("maps.vaultImport");
  const inputId = useId();
  const [state, setState] = useState<State>({ kind: "idle" });
  const [choices, setChoices] = useState<Record<string, Choice>>({});

  async function upload(form: HTMLFormElement) {
    const file = (form.elements.namedItem("vault") as HTMLInputElement | null)?.files?.[0];
    if (!file) return;
    if (file.size > VAULT_MAX_UPLOAD) return setState({ kind: "refused", error: "tooLarge" });
    setState({ kind: "busy" });
    setChoices({});
    try {
      const response = await fetch("/api/me/vault/import", {
        method: "POST",
        headers: { "Content-Type": "application/zip" },
        body: file,
      });
      const body: unknown = await response.json().catch(() => null);
      if (response.status === 401) return setState({ kind: "refused", error: "signedOut" });
      if (!response.ok) return setState({ kind: "refused", error: uploadError((body as { code?: unknown } | null)?.code) });
      const items = importItems(body);
      setState(items ? { kind: "done", items } : { kind: "refused", error: "failed" });
    } catch {
      setState({ kind: "refused", error: "failed" });
    }
  }

  async function keepVault(item: ReportItem) {
    const url = `/api/me/notes/artist/${item.artist}`;
    const text = item.vaultText ?? "";
    try {
      const response =
        text.trim() === ""
          ? item.currentVersion === null
            ? new Response(null, { status: 204 })
            : await fetch(`${url}?version=${item.currentVersion}`, { method: "DELETE" })
          : await fetch(url, {
              method: "PUT",
              headers: { "Content-Type": "application/json" },
              body: JSON.stringify({ body: text, version: item.currentVersion }),
            });
      setChoices((c) => ({ ...c, [item.key]: response.ok ? "vault" : response.status === 409 ? "stale" : "failed" }));
    } catch {
      setChoices((c) => ({ ...c, [item.key]: "failed" }));
    }
  }

  // Report items are keyed by position: a ZIP may name two entries alike (security review 3.10, L3).
  const items: ReportItem[] = state.kind === "done" ? state.items.map((i, n) => ({ ...i, key: String(n) })) : [];
  const count = (o: ImportItem["outcome"]) => items.filter((i) => i.outcome === o).length;
  const reason = (i: ImportItem) =>
    isImportReason(i.reason) ? t(`reason.${i.reason}`) : i.reason ? t("reason.other", { detail: i.reason }) : "";
  const file = (path: string) => path.slice(path.lastIndexOf("/") + 1);

  return (
    <div className="flex flex-col gap-3" data-testid="vault-import">
      <p className="text-small text-text-secondary">{t("hint")}</p>
      <form
        className="flex flex-wrap items-center gap-3"
        onSubmit={(e) => {
          e.preventDefault();
          void upload(e.currentTarget);
        }}
      >
        <label htmlFor={inputId} className="text-small text-text-secondary">
          {t("fileLabel")}
        </label>
        <input id={inputId} name="vault" type="file" accept=".zip,application/zip" required className="text-small text-text-secondary" />
        <button type="submit" className={button} disabled={state.kind === "busy"}>
          {state.kind === "busy" ? t("busy") : t("submit")}
        </button>
      </form>

      <div role="status" aria-live="polite" data-testid="vault-import-status" data-state={state.kind}>
        {state.kind === "refused" ? <p className="text-small text-text-primary">{t(`error.${state.error}`)}</p> : null}
        {state.kind === "done" ? (
          <p className="text-small text-text-primary" data-testid="vault-import-summary">
            {t("summary", {
              applied: count("applied") + count("deleted"),
              conflicts: count("conflict"),
              unchanged: count("unchanged"),
              skipped: count("ignored") + count("invalid"),
            })}
          </p>
        ) : null}
      </div>

      {state.kind === "done" ? (
        <>
          {items.some((i) => i.outcome === "applied" || i.outcome === "deleted") ? (
            <div>
              <h3 className="text-body font-medium text-text-primary">{t("appliedTitle")}</h3>
              <ul className="mt-1 list-disc pl-6 text-small text-text-secondary" data-testid="vault-import-applied">
                {items
                  .filter((i) => i.outcome === "applied" || i.outcome === "deleted")
                  .map((i) => (
                    <li key={i.key} data-outcome={i.outcome}>
                      <a className="underline hover:text-text-primary" href={`/${locale}/artist/${i.artist}`}>
                        {file(i.path)}
                      </a>{" "}
                      — {t(i.outcome === "deleted" ? "outcome.deleted" : "outcome.applied")}
                    </li>
                  ))}
              </ul>
            </div>
          ) : null}

          {items.some((i) => i.outcome === "conflict") ? (
            <div>
              <h3 className="text-body font-medium text-text-primary">{t("conflictTitle")}</h3>
              <p className="mt-1 text-small text-text-secondary">{t("conflictHint")}</p>
              <ul className="mt-2 space-y-4" data-testid="vault-import-conflicts">
                {items
                  .filter((i) => i.outcome === "conflict")
                  .map((i) => {
                    const choice = choices[i.key];
                    const titleId = `conflict-${i.key}`;
                    return (
                      <li key={i.key} className="rounded-card border border-glass-border p-3" data-testid="vault-import-conflict">
                        <h4 id={titleId} className="text-small font-medium text-text-primary">
                          <a className="underline" href={`/${locale}/artist/${i.artist}`}>
                            {file(i.path)}
                          </a>
                        </h4>
                        <div className="mt-2 grid gap-3 md:grid-cols-2">
                          <figure>
                            <figcaption className="text-caption text-text-muted">{t("vaultVersion")}</figcaption>
                            <pre
                              className="mt-1 whitespace-pre-wrap break-words text-small text-text-secondary"
                              data-testid="conflict-vault"
                            >
                              {i.vaultText || t("empty")}
                            </pre>
                          </figure>
                          <figure>
                            <figcaption className="text-caption text-text-muted">{t("currentVersion")}</figcaption>
                            <pre
                              className="mt-1 whitespace-pre-wrap break-words text-small text-text-secondary"
                              data-testid="conflict-current"
                            >
                              {i.currentText || t("empty")}
                            </pre>
                          </figure>
                        </div>
                        {choice ? (
                          <p className="mt-2 text-small text-text-primary" data-testid="conflict-choice" data-choice={choice}>
                            {t(`choice.${choice}`)}
                          </p>
                        ) : (
                          <div className="mt-2 flex flex-wrap gap-2">
                            <button type="button" className={button} aria-describedby={titleId} onClick={() => void keepVault(i)}>
                              {t("keepVault")}
                            </button>
                            <button
                              type="button"
                              className={button}
                              aria-describedby={titleId}
                              onClick={() => setChoices((c) => ({ ...c, [i.key]: "kept" }))}
                            >
                              {t("keepCurrent")}
                            </button>
                          </div>
                        )}
                      </li>
                    );
                  })}
              </ul>
            </div>
          ) : null}

          {items.some((i) => i.outcome === "ignored" || i.outcome === "invalid") ? (
            <details>
              <summary className="cursor-pointer text-small text-text-secondary">{t("skippedTitle")}</summary>
              <ul className="mt-1 list-disc pl-6 text-small text-text-secondary" data-testid="vault-import-skipped">
                {items
                  .filter((i) => i.outcome === "ignored" || i.outcome === "invalid")
                  .map((i) => (
                    <li key={i.key} data-reason={i.reason ?? ""}>
                      <span className="break-all">{i.path}</span> — {reason(i)}
                    </li>
                  ))}
              </ul>
            </details>
          ) : null}
        </>
      ) : null}
    </div>
  );
}
