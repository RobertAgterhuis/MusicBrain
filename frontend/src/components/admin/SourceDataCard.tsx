"use client";
// Slice 4.3 (D-53: notify, the administrator clicks): per source what is installed and what is published, a "New data available" badge, the
// disk an update needs against what the worker last measured, "Update now" behind a confirmation that names the download, the time it took
// last time and that the app stays usable, the running chain, the daily check and "Check now". The estimate is the API's (rule
// disk-check-v2): choosing other sources reloads the page with ?sources=, so no rule is copied into the browser.
import { useActionState, useOptimistic, useRef, useState, useTransition } from "react";
import { usePathname, useRouter, useSearchParams } from "next/navigation";
import { useLocale, useTranslations } from "next-intl";
import { checkForUpdates, requestDataUpdate, type OpsState } from "@/app/[locale]/admin/actions";
import { ChainProgress } from "@/components/admin/ChainProgress";
import { DiskLine } from "@/components/admin/DiskLine";
import {
  DATA_SOURCES,
  durationParts,
  formatBytes,
  nextCheck,
  refusedAmong,
  type DataSourceName,
  type DataStatus,
  type SourceStatus,
} from "@/lib/admin-ops";
import { localeTag } from "@/lib/format";

const LABEL: Record<DataSourceName, string> = { musicbrainz: "MusicBrainz", wikimedia: "Wikimedia", discogs: "Discogs" };

/** `now` is the server's render time (ISO): the browser's clock would make the server's and the browser's first render differ. */
export function SourceDataCard({ status, now }: { status: DataStatus; now: string }) {
  const t = useTranslations("admin.dataStatus");
  const locale = useLocale();
  const router = useRouter();
  const pathname = usePathname();
  const search = useSearchParams();
  const confirm = useRef<HTMLDialogElement>(null);
  const [update, updateAction, updating] = useActionState<OpsState, FormData>(requestDataUpdate, { status: "idle" });
  const [check, checkAction, checking] = useActionState<OpsState>(checkForUpdates, { status: "idle" });
  const when = new Intl.DateTimeFormat(localeTag(locale), { dateStyle: "medium", timeStyle: "short", timeZone: "UTC" });
  const day = new Intl.DateTimeFormat(localeTag(locale), { dateStyle: "medium", timeZone: "UTC" });
  const estimate = status.estimate;
  const chosen = estimate.sources.filter((s): s is DataSourceName => (DATA_SOURCES as readonly string[]).includes(s));
  // The boxes follow the click at once; the estimate follows when the server has rendered the new choice (Update waits for it).
  const [picked, pick] = useOptimistic(chosen);
  const [recalculating, startTransition] = useTransition();
  const duration = durationParts(estimate.lastDurationSeconds);
  // Rule large-delete-override-v2: a lift counts for the refused release only, so the box and the confirmation name it.
  const refused = refusedAmong(status.guardFailures, chosen);
  const refusedText = refused.map((r) => `${LABEL[r.source as DataSourceName] ?? r.source} ${r.version}`).join(", ");
  const [lift, setLift] = useState(false);
  const busy = status.chainRunning;
  const next = nextCheck(status.nextCheckAt, new Date(now));

  function choose(source: DataSourceName, on: boolean) {
    const next = DATA_SOURCES.filter((s) => (s === source ? on : picked.includes(s)));
    const params = new URLSearchParams(search.toString());
    params.set("sources", next.length === 0 ? "none" : next.join(","));
    startTransition(() => {
      pick(next);
      router.replace(`${pathname}?${params.toString()}`, { scroll: false });
    });
  }

  return (
    <div className="mt-4 rounded-panel glass p-5" data-testid="source-data">
      <ul className="grid gap-3 md:grid-cols-3">
        {status.sources.map((s) => (
          <SourceRow key={s.source} source={s} format={(at) => day.format(new Date(at))} />
        ))}
      </ul>

      <DiskLine disk={status.disk} testId="source-data-disk" />

      <p className="mt-3 text-caption text-text-secondary" data-testid="update-check-times">
        {status.lastCheckAt ? t("lastCheck", { when: when.format(new Date(status.lastCheckAt)) }) : t("neverChecked")}
        {next ? ` · ${next.due ? t("nextCheckDue") : t("nextCheck", { when: when.format(next.at) })}` : null}
      </p>

      {status.chain ? <ChainProgress chain={status.chain} testId="source-data-chain" /> : null}

      <form
        action={(form) => {
          confirm.current?.close();
          updateAction(form);
        }}
        className="mt-5 border-t border-glass-border pt-4"
        aria-labelledby="update-title"
      >
        <h3 id="update-title" className="text-small text-text-primary">
          {t("update.title")}
        </h3>
        <fieldset className="mt-2 flex flex-wrap gap-x-5 gap-y-2">
          <legend className="sr-only">{t("update.choose")}</legend>
          {DATA_SOURCES.map((source) => (
            <label key={source} className="flex items-center gap-2 text-small text-text-secondary">
              <input
                type="checkbox"
                name="source"
                value={source}
                checked={picked.includes(source)}
                onChange={(e) => choose(source, e.target.checked)}
                data-testid={`choose-${source}`}
              />
              {LABEL[source]}
            </label>
          ))}
        </fieldset>

        <p
          className="mt-3 text-small text-text-secondary"
          data-testid="update-estimate"
          data-fits={estimate.fits == null ? "unknown" : String(estimate.fits)}
        >
          {chosen.length === 0
            ? t("update.nothingChosen")
            : estimate.downloadBytes == null
              ? t("update.sizeUnknown")
              : estimate.fits == null
                ? t("update.needs", { download: formatBytes(locale, estimate.downloadBytes), need: needText(locale, estimate) })
                : t(estimate.fits ? "update.fits" : "update.tooBig", {
                    download: formatBytes(locale, estimate.downloadBytes),
                    need: formatBytes(locale, estimate.requiredBytes),
                    free: formatBytes(locale, estimate.freeBytes),
                    disk: t(`disk.${diskKey(estimate.disk)}`),
                  })}
        </p>

        {refused.length > 0 ? (
          <label className="mt-3 flex max-w-3xl items-start gap-2 text-small text-text-secondary" data-testid="allow-large-delete">
            <input type="checkbox" name="allowLargeDelete" className="mt-1" checked={lift} onChange={(e) => setLift(e.target.checked)} />
            <span>{t("update.override", { sources: refusedText })}</span>
          </label>
        ) : null}

        <div className="mt-4 flex flex-wrap items-center gap-3">
          <button
            type="button"
            disabled={busy || updating || recalculating || chosen.length === 0 || estimate.fits === false}
            onClick={() => confirm.current?.showModal()}
            className="rounded-pill bg-accent-starlight px-5 py-2 text-small font-medium text-sky-950 disabled:opacity-50"
            data-testid="update-now"
          >
            {t("update.now")}
          </button>
          {busy ? <span className="text-caption text-text-secondary">{t("busy")}</span> : null}
        </div>

        <dialog
          ref={confirm}
          aria-labelledby="update-confirm-title"
          className="m-auto max-w-lg rounded-panel border border-glass-border bg-sky-900 p-6 text-text-primary backdrop:bg-sky-950/70"
          data-testid="update-confirm"
        >
          <h3 id="update-confirm-title" className="font-display text-[24px] leading-tight">
            {t("confirm.title", { sources: chosen.map((s) => LABEL[s]).join(", ") })}
          </h3>
          <ul className="mt-3 flex list-disc flex-col gap-1.5 pl-5 text-small text-text-secondary">
            <li data-testid="confirm-download">
              {estimate.downloadBytes == null
                ? t("confirm.downloadUnknown")
                : t("confirm.download", { size: formatBytes(locale, estimate.downloadBytes) })}
            </li>
            <li data-testid="confirm-duration">
              {!duration
                ? t("confirm.durationUnknown")
                : duration.under
                  ? t("confirm.durationUnder")
                  : t("confirm.duration", { hours: duration.hours, minutes: duration.minutes })}
            </li>
            <li>{t("confirm.usable")}</li>
            <li>{t("confirm.maintenance")}</li>
            {refused.length > 0 ? <OverrideNotice lift={lift} releases={refusedText} /> : null}
          </ul>
          <div className="mt-5 flex justify-end gap-3">
            <button
              type="button"
              onClick={() => confirm.current?.close()}
              className="rounded-pill border border-glass-border px-4 py-1.5 text-small text-text-primary"
            >
              {t("confirm.cancel")}
            </button>
            <button
              type="submit"
              className="rounded-pill bg-accent-starlight px-4 py-1.5 text-small font-medium text-sky-950"
              data-testid="update-start"
            >
              {t("confirm.start")}
            </button>
          </div>
        </dialog>

        <p role="status" className="mt-2 text-caption text-text-secondary" data-status={update.status} data-testid="update-status">
          {update.status === "idle"
            ? null
            : update.status === "diskShort"
              ? t("status.diskShort", { need: formatBytes(locale, update.requiredBytes), free: formatBytes(locale, update.freeBytes) })
              : t(`status.${update.status}`)}
        </p>
      </form>

      <form action={checkAction} className="mt-4 flex flex-wrap items-center gap-3 border-t border-glass-border pt-4">
        <button
          type="submit"
          disabled={busy || checking}
          className="rounded-pill border border-glass-border px-4 py-1.5 text-small text-text-primary hover:border-accent-starlight disabled:opacity-50"
          data-testid="check-now"
        >
          {t("checkNow")}
        </button>
        <span className="text-caption text-text-muted">{t("checkIntro")}</span>
        <p role="status" className="w-full text-caption text-text-secondary" data-status={check.status} data-testid="check-status">
          {check.status === "idle" ? null : t(`status.${check.status === "started" ? "checkStarted" : check.status}`)}
        </p>
      </form>
    </div>
  );
}

/** The confirmation's line about the delete guard: which release the lift is for, or that the guard stays on. */
export function OverrideNotice({ lift, releases }: { lift: boolean; releases: string }) {
  const t = useTranslations("admin.dataStatus.confirm");
  return (
    <li data-testid="confirm-override" data-lifted={String(lift)}>
      {t(lift ? "override" : "overrideOff", { releases })}
    </li>
  );
}

function SourceRow({ source: s, format }: { source: SourceStatus; format: (at: string) => string }) {
  const t = useTranslations("admin.dataStatus");
  const locale = useLocale();
  const name = LABEL[s.source as DataSourceName] ?? s.source;
  const advice = adviceKey(s.advice);
  return (
    <li className="rounded-card border border-glass-border p-3" data-testid={`source-${s.source}`} data-advice={s.advice}>
      <div className="flex items-center justify-between gap-2">
        <span className="text-small text-text-primary">{name}</span>
        <span
          className={
            advice === "update_available"
              ? "rounded-chip bg-accent-starlight px-2 py-0.5 text-caption font-medium text-sky-950"
              : "rounded-chip border border-glass-border px-2 py-0.5 text-caption text-text-secondary"
          }
          data-testid={`badge-${s.source}`}
        >
          {t(`advice.${advice}`)}
        </span>
      </div>
      <dl className="mt-2 grid grid-cols-[auto_1fr] gap-x-3 gap-y-1 text-caption">
        <dt className="text-text-muted">{t(s.source === "wikimedia" ? "fetched" : "installed")}</dt>
        <dd className="text-text-secondary">{s.installedReleasedAt ? format(s.installedReleasedAt) : t("none")}</dd>
        {s.source === "wikimedia" ? null : (
          <>
            <dt className="text-text-muted">{t("available")}</dt>
            <dd className="text-text-secondary">
              {s.availableReleasedAt ? format(s.availableReleasedAt) : t("unknown")}
              {s.availableBytes == null ? null : ` · ${formatBytes(locale, s.availableBytes)}`}
            </dd>
          </>
        )}
      </dl>
      {s.checkError ? (
        <p className="mt-2 text-caption text-text-secondary" data-testid={`check-error-${s.source}`}>
          {t("checkError", { code: s.checkError, when: s.checkedAt ? format(s.checkedAt) : "?" })}
        </p>
      ) : null}
      {s.lastImportError ? (
        <p className="mt-2 text-caption text-state-danger" data-testid={`import-error-${s.source}`}>
          {t(s.lastImportError === "delete_guard" ? "deleteGuard" : "importError", { code: s.lastImportError })}
        </p>
      ) : null}
    </li>
  );
}

function needText(locale: string, estimate: DataStatus["estimate"]): string {
  const files = Number(estimate.filesBytes ?? 0);
  const growth = Number(estimate.databaseGrowthBytes ?? 0);
  return formatBytes(locale, files + growth);
}

function adviceKey(advice: string): "update_available" | "up_to_date" | "not_installed" | "unknown" {
  return advice === "update_available" || advice === "up_to_date" || advice === "not_installed" ? advice : "unknown";
}

function diskKey(disk: string | null | undefined): "data" | "database" | "shared" {
  return disk === "data" || disk === "database" ? disk : "shared";
}
