"use client";
// Slice 4.4 (D-54): the database's size, the worker's disks, the last maintenance run and what it did (tables vacuumed, indexes rebuilt or
// skipped, leftovers of an interrupted rebuild dropped), and "Run maintenance now". Maintenance also runs by itself after every import.
import { useActionState } from "react";
import { useLocale, useTranslations } from "next-intl";
import { runMaintenance, type OpsState } from "@/app/[locale]/admin/actions";
import { DiskLine } from "@/components/admin/DiskLine";
import { durationParts, type DatabaseStatus } from "@/lib/admin-ops";
import { formatBytes, localeTag, toNumber } from "@/lib/format";

export function DatabaseCard({ status }: { status: DatabaseStatus }) {
  const t = useTranslations("admin.maintenance");
  const locale = useLocale();
  const [state, action, pending] = useActionState<OpsState>(runMaintenance, { status: "idle" });
  const when = new Intl.DateTimeFormat(localeTag(locale), { dateStyle: "medium", timeStyle: "short", timeZone: "UTC" });
  const last = status.lastMaintenance;
  const took = durationParts(last?.durationMilliseconds == null ? null : toNumber(last.durationMilliseconds) / 1000);
  return (
    <div className="mt-4 rounded-panel glass p-5" data-testid="database">
      <p className="text-body text-text-primary" data-testid="database-size">
        {t("size", { size: formatBytes(locale, status.databaseBytes) })}
      </p>
      <DiskLine disk={status.disk} testId="database-disk" />

      <div className="mt-4 border-t border-glass-border pt-4" data-testid="last-maintenance" data-state={last?.state ?? "none"}>
        <h3 className="text-small text-text-primary">{t("lastTitle")}</h3>
        {!last ? (
          <p className="mt-1 text-caption text-text-secondary">{t("never")}</p>
        ) : (
          <>
            <p className="mt-1 text-caption text-text-secondary">
              {t(`last.${last.state === "failed" || last.state === "cancelled" ? last.state : "succeeded"}`, {
                when: last.finishedAt ? when.format(new Date(last.finishedAt)) : "?",
                by: last.requestedBy,
                code: last.errorCode ?? "",
              })}
              {took ? ` · ${took.under ? t("tookUnder") : t("took", { hours: took.hours, minutes: took.minutes })}` : null}
            </p>
            {last.tablesVacuumed == null ? null : (
              <p className="mt-1 text-caption text-text-secondary" data-testid="maintenance-summary">
                {t("summary", {
                  tables: toNumber(last.tablesVacuumed),
                  indexes: toNumber(last.indexesEstimated),
                  rebuilt: last.rebuilt.length,
                  percent: toNumber(last.thresholdPercent),
                  min: formatBytes(locale, last.thresholdBytes),
                })}
              </p>
            )}
            {last.rebuilt.length > 0 ? (
              <ul className="mt-2 flex flex-col gap-1 text-caption text-text-secondary" data-testid="rebuilt">
                {last.rebuilt.map((r) => (
                  <li key={r.index}>
                    <code className="text-text-primary">{r.index}</code>{" "}
                    {t("rebuilt", { before: formatBytes(locale, r.bytesBefore), after: formatBytes(locale, r.bytesAfter) })}
                  </li>
                ))}
              </ul>
            ) : null}
            {last.skipped.length > 0 ? (
              <ul className="mt-2 flex flex-col gap-1 text-caption text-state-danger" data-testid="skipped">
                {last.skipped.map((r) => (
                  <li key={r.index}>
                    <code>{r.index}</code>{" "}
                    {t("skipped", {
                      size: formatBytes(locale, r.bytes),
                      reason: isSkipReason(r.reason) ? t(`skipReason.${r.reason}`) : r.reason,
                    })}
                  </li>
                ))}
              </ul>
            ) : null}
            {last.droppedLeftovers.length > 0 ? (
              <p className="mt-2 text-caption text-text-secondary">{t("leftovers", { count: last.droppedLeftovers.length })}</p>
            ) : null}
            {last.warnings.length > 0 ? (
              <ul className="mt-2 flex flex-col gap-1 text-caption text-state-danger" data-testid="maintenance-warnings">
                {last.warnings.map((w) => (
                  <li key={`${w.code}:${w.subject ?? ""}`} data-warning={w.code}>
                    {isWarning(w.code)
                      ? t.rich(`warning.${w.code}`, { index: () => <code>{w.subject ?? "?"}</code> })
                      : t("warning.other", { code: w.code })}
                  </li>
                ))}
              </ul>
            ) : null}
          </>
        )}
      </div>

      <form action={action} className="mt-4 flex flex-wrap items-center gap-3 border-t border-glass-border pt-4">
        <button
          type="submit"
          disabled={status.chainRunning || pending}
          className="rounded-pill border border-glass-border px-4 py-1.5 text-small text-text-primary hover:border-accent-starlight disabled:opacity-50"
          data-testid="run-maintenance"
        >
          {t("runNow")}
        </button>
        <span className="text-caption text-text-muted">{status.chainRunning ? t("busy") : t("runIntro")}</span>
        <p role="status" className="w-full text-caption text-text-secondary" data-status={state.status} data-testid="maintenance-status">
          {state.status === "idle"
            ? null
            : t(
                `status.${state.status === "started" ? "started" : state.status === "busy" ? "busy" : state.status === "signedOut" ? "signedOut" : "error"}`,
              )}
        </p>
      </form>
    </div>
  );
}

const SKIP_REASONS = ["disk_space", "database_disk_unknown", "rebuild_failed"] as const;
const WARNINGS = ["suspect_index_name", "database_disk_unknown", "rebuild_failed"] as const;

function isSkipReason(reason: string): reason is (typeof SKIP_REASONS)[number] {
  return (SKIP_REASONS as readonly string[]).includes(reason);
}

function isWarning(code: string): code is (typeof WARNINGS)[number] {
  return (WARNINGS as readonly string[]).includes(code);
}
