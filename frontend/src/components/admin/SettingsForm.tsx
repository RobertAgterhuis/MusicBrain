"use client";

// FR-110 settings form. Plain form + server action (works without JavaScript too); errors are tied to their fields for assistive tech.
import { useActionState, useId } from "react";
import { useTranslations } from "next-intl";
import { saveSettings, type SettingsState } from "@/app/[locale]/admin/actions";
import type { AdminSettings } from "@/lib/admin-server";
import type { PriceRow } from "@/lib/admin-prices";

/** Empty rows shown under the stored prices, for adding a model. */
const SPARE_ROWS = 2;

const FIELDS = [
  { name: "narrationModel", label: "narrationModel", type: "text" },
  { name: "queryModel", label: "queryModel", type: "text" },
  { name: "openAiCompatibleBaseUrl", label: "baseUrl", type: "url", hint: "baseUrlHint" },
  { name: "monthlyCapEur", label: "monthlyCap", type: "number", step: "0.01" },
  { name: "narrationsPerUserPerDay", label: "narrationsPerDay", type: "number", step: "1" },
  { name: "queriesPerUserPerDay", label: "queriesPerDay", type: "number", step: "1" },
] as const;

const input =
  "mt-1 w-full rounded-card border border-glass-border bg-sky-800/80 px-3 py-2 text-small text-text-primary aria-[invalid=true]:border-state-danger";

export function SettingsForm({ settings }: { settings: AdminSettings }) {
  const t = useTranslations("admin.settings");
  const id = useId();
  const [state, action, pending] = useActionState<SettingsState, FormData>(saveSettings, { status: "idle" });
  const invalid = new Set(state.fields ?? []);
  // After a refused save the submitted values; otherwise the stored ones (also after a conflict, when the page shows the newer version).
  const value = (name: string) => state.values?.[name] ?? (settings as Record<string, unknown>)[name]?.toString() ?? "";
  const message =
    state.status === "idle" ? null : state.status === "saved" && state.keyCleared ? `${t("saved")} ${t("keyCleared")}` : t(state.status);

  return (
    <form action={action} className="grid gap-4 md:grid-cols-2" aria-describedby={`${id}-status`} data-testid="settings-form">
      {/* The version the form was loaded with: a stale save answers 409 instead of overwriting someone else's change. */}
      <input type="hidden" name="version" value={settings.version} />
      <label className="text-small text-text-secondary">
        {t("provider")}
        <select
          name="provider"
          defaultValue={value("provider")}
          className={input}
          aria-invalid={invalid.has("provider")}
          aria-describedby={invalid.has("provider") ? `${id}-provider-error` : undefined}
        >
          {(["anthropic", "openai-compatible"] as const).map((p) => (
            <option key={p} value={p}>
              {t(`providers.${p}`)}
            </option>
          ))}
        </select>
        {invalid.has("provider") ? (
          <span id={`${id}-provider-error`} className="mt-1 block text-caption text-state-danger">
            {t("fieldErrors.provider")}
          </span>
        ) : null}
      </label>
      {FIELDS.map((f) => {
        const bad = invalid.has(f.name);
        const hint = "hint" in f ? `${id}-${f.name}-hint` : undefined;
        const error = bad ? `${id}-${f.name}-error` : undefined;
        return (
          <label key={f.name} className="text-small text-text-secondary">
            {t(f.label)}
            <input
              name={f.name}
              type={f.type}
              step={"step" in f ? f.step : undefined}
              min={f.type === "number" ? 0 : undefined}
              inputMode={f.type === "number" ? "decimal" : undefined}
              defaultValue={value(f.name)}
              className={input}
              aria-invalid={bad}
              aria-describedby={[hint, error].filter(Boolean).join(" ") || undefined}
              autoComplete="off"
              spellCheck={false}
            />
            {"hint" in f ? (
              <span id={hint} className="mt-1 block text-caption text-text-muted">
                {t(f.hint)}
              </span>
            ) : null}
            {bad ? (
              <span id={error} className="mt-1 block text-caption text-state-danger">
                {t(`fieldErrors.${f.name}`)}
              </span>
            ) : null}
          </label>
        );
      })}
      <WikimediaContactField value={value("wikimediaContact")} invalid={invalid.has("wikimediaContact")} id={`${id}-wikimedia`} />
      {/* FR-111 / ADR 0011 §6: without this confirmation nothing personal reaches a prompt; a new provider or base URL clears it. */}
      <label className="flex items-start gap-2 text-small text-text-secondary md:col-span-2">
        <input
          type="checkbox"
          name="providerDpaConfirmed"
          defaultChecked={state.values ? state.values.providerDpaConfirmed === "on" : settings.providerDpaConfirmed}
          className="mt-1"
          aria-describedby={`${id}-dpa-hint`}
          data-testid="settings-dpa"
        />
        <span>
          {t("dpaLabel")}
          <span id={`${id}-dpa-hint`} className="mt-1 block text-caption text-text-muted">
            {t("dpaHint")}
          </span>
        </span>
      </label>
      <PriceTable
        rows={
          state.prices ??
          settings.prices.map((p) => ({
            model: p.model,
            input: String(p.inputEurPerMillion),
            output: String(p.outputEurPerMillion),
          }))
        }
        invalid={invalid.has("prices")}
        errorId={`${id}-prices-error`}
      />
      <div className="flex flex-wrap items-center gap-4 md:col-span-2">
        <button
          type="submit"
          disabled={pending}
          className="rounded-pill bg-accent-starlight px-5 py-2 text-small font-medium text-sky-950 disabled:opacity-60"
        >
          {t("save")}
        </button>
        <p id={`${id}-status`} role="status" className="text-small text-text-secondary" data-testid="settings-status">
          {message}
        </p>
      </div>
    </form>
  );
}

/** Slice 4.2 (ADR 0008): Wikimedia's contact, also asked for during setup. Its words live in the setup namespace (one owner per namespace). */
function WikimediaContactField({ value, invalid, id }: { value: string; invalid: boolean; id: string }) {
  const t = useTranslations("setup.adminForm");
  return (
    <label className="text-small text-text-secondary md:col-span-2">
      {t("label")}
      <input
        name="wikimediaContact"
        type="text"
        inputMode="email"
        defaultValue={value}
        maxLength={200}
        className={input}
        aria-invalid={invalid}
        aria-describedby={invalid ? `${id}-hint ${id}-error` : `${id}-hint`}
        autoComplete="off"
        spellCheck={false}
        data-testid="settings-wikimedia-contact"
      />
      <span id={`${id}-hint`} className="mt-1 block text-caption text-text-muted">
        {t("hint")}
      </span>
      {invalid ? (
        <span id={`${id}-error`} className="mt-1 block text-caption text-state-danger">
          {t("error")}
        </span>
      ) : null}
    </label>
  );
}

/**
 * NFR-08 price table (euro per million tokens). A model without a price is never called, so the monthly cap always has a number to work
 * with. A row emptied completely is removed on save. Plain inputs with repeated names: the server action reads them as parallel lists.
 */
function PriceTable({ rows, invalid, errorId }: { rows: readonly PriceRow[]; invalid: boolean; errorId: string }) {
  const t = useTranslations("admin.settings.prices");
  const all = [...rows, ...Array.from({ length: SPARE_ROWS }, () => ({ model: "", input: "", output: "" }))];
  const cell =
    "w-full rounded-card border border-glass-border bg-sky-800/80 px-2 py-1.5 text-small text-text-primary tabular aria-[invalid=true]:border-state-danger";
  return (
    <fieldset className="md:col-span-2" aria-describedby={invalid ? `${errorId} ${errorId}-hint` : `${errorId}-hint`}>
      <legend className="text-small text-text-secondary">{t("title")}</legend>
      <p id={`${errorId}-hint`} className="mt-1 text-caption text-text-muted">
        {t("hint")}
      </p>
      <table className="mt-2 w-full max-w-2xl text-left" data-testid="price-table">
        <thead>
          <tr className="text-caption text-text-muted">
            <th scope="col" className="pb-1 pr-2 font-normal">
              {t("model")}
            </th>
            <th scope="col" className="pb-1 pr-2 font-normal">
              {t("input")}
            </th>
            <th scope="col" className="pb-1 font-normal">
              {t("output")}
            </th>
          </tr>
        </thead>
        <tbody>
          {all.map((r, i) => (
            <tr key={`${i}-${r.model}`}>
              <td className="pb-2 pr-2">
                <input
                  name="priceModel"
                  defaultValue={r.model}
                  aria-label={t("modelRow", { row: i + 1 })}
                  aria-invalid={invalid}
                  className={cell}
                  autoComplete="off"
                  spellCheck={false}
                />
              </td>
              <td className="pb-2 pr-2">
                <input
                  name="priceInput"
                  defaultValue={r.input}
                  inputMode="decimal"
                  aria-label={t("inputRow", { row: i + 1 })}
                  aria-invalid={invalid}
                  className={cell}
                  autoComplete="off"
                />
              </td>
              <td className="pb-2">
                <input
                  name="priceOutput"
                  defaultValue={r.output}
                  inputMode="decimal"
                  aria-label={t("outputRow", { row: i + 1 })}
                  aria-invalid={invalid}
                  className={cell}
                  autoComplete="off"
                />
              </td>
            </tr>
          ))}
        </tbody>
      </table>
      {invalid ? (
        <span id={errorId} className="mt-1 block text-caption text-state-danger">
          {t("error")}
        </span>
      ) : null}
    </fieldset>
  );
}
