"use client";
// Slices 4.3 and 4.4: the newest job chain on the admin screen — each job's kind, source, state and what it is doing now in words, with a
// bar for byte progress and a moving band for a step without a percentage. The page refreshes itself while a chain is unfinished
// (AutoRefresh, once per page).
import { useLocale, useTranslations } from "next-intl";
import { usePhaseText, useStepText } from "@/components/ops/useStepText";
import { currentJob, isUnfinished, jobFraction, type JobChain } from "@/lib/admin-ops";
import { formatBytes, formatInteger } from "@/lib/format";
import { countedUnit, progressMeasure, unpacks } from "@/lib/job-steps";

const SOURCE_LABEL: Record<string, string> = { musicbrainz: "MusicBrainz", wikimedia: "Wikimedia", discogs: "Discogs" };

export function ChainProgress({ chain, testId }: { chain: JobChain; testId: string }) {
  const t = useTranslations("admin.dataStatus.chain");
  const tCounted = useTranslations("jobs.counted");
  const locale = useLocale();
  const stepText = useStepText();
  const phaseText = usePhaseText();
  const now = currentJob(chain);
  // Things, not bytes: tables for maintenance ("3 of 12"), artists and pages for the Wikimedia fetch ("2,500 of 10,000 artists").
  const counted = (job: JobChain["jobs"][number]) => {
    const values = { done: formatInteger(locale, Number(job.bytesDone)), total: formatInteger(locale, Number(job.bytesTotal)) };
    const unit = countedUnit(job);
    return unit ? tCounted(unit, values) : t("bytes", values);
  };
  return (
    <div className="mt-3" data-testid={testId} data-state={chain.state}>
      <p className="text-small text-text-secondary" role="status">
        {isUnfinished(chain.state)
          ? t("running", { by: chain.requestedBy })
          : t(`ended.${endState(chain.state)}`, { by: chain.requestedBy })}
      </p>
      <ol className="mt-2 flex flex-col gap-1.5">
        {chain.jobs.map((job) => {
          const fraction = jobFraction(job);
          const running = job === now && job.state === "running";
          const step = job === now ? stepText(job) : null;
          // One download job downloads, checks and (MusicBrainz) unpacks, and its bar starts again for each: the phase says which.
          const phase = phaseText(job);
          return (
            <li
              key={job.id}
              className="flex flex-wrap items-center gap-x-3 gap-y-1 text-caption text-text-secondary"
              data-job-state={job.state}
            >
              <span className="min-w-[11rem] text-text-primary">
                {t(`kind.${kindKey(job)}`)}
                {job.source ? ` · ${SOURCE_LABEL[job.source] ?? job.source}` : ""}
              </span>
              <span className={job.state === "failed" ? "text-state-danger" : undefined}>
                {phase ? phase.toLocaleLowerCase(locale) : t(`state.${stateKey(job.state)}`)}
                {job.errorCode ? ` (${job.errorCode})` : ""}
              </span>
              {step ? (
                <span className="text-text-muted" data-testid="job-step" data-step={job.step}>
                  {step}
                </span>
              ) : null}
              {running && fraction !== null ? (
                <>
                  <progress
                    className="h-1.5 w-40 accent-[var(--color-accent-starlight)]"
                    aria-label={t("progress")}
                    max={1}
                    value={fraction}
                  />
                  <span className="tabular">
                    {progressMeasure(job) === "bytes"
                      ? t("bytes", {
                          done: formatBytes(locale, job.bytesDone, { unitOf: job.bytesTotal }),
                          total: formatBytes(locale, job.bytesTotal),
                        })
                      : counted(job)}
                  </span>
                </>
              ) : null}
              {running && fraction === null ? (
                <>
                  <div role="progressbar" aria-label={t("progress")} className="busy-bar h-1.5 w-40" data-testid="job-busy" />
                  <span>{t("noPercentage")}</span>
                </>
              ) : null}
            </li>
          );
        })}
      </ol>
    </div>
  );
}

function endState(state: string): "succeeded" | "failed" | "cancelled" {
  return state === "failed" || state === "cancelled" ? state : "succeeded";
}

function kindKey(job: {
  kind: string;
  source?: string | null;
}): "download" | "downloadUnpack" | "import" | "maintenance" | "updateCheck" | "other" {
  if (job.kind === "update-check") return "updateCheck";
  if (unpacks(job)) return "downloadUnpack";
  return job.kind === "download" || job.kind === "import" || job.kind === "maintenance" ? job.kind : "other";
}

function stateKey(state: string): "queued" | "running" | "succeeded" | "failed" | "cancelled" {
  return state === "running" || state === "succeeded" || state === "failed" || state === "cancelled" ? state : "queued";
}
