"use client";
// Slices 4.3 and 4.4: the newest job chain on the admin screen — each job's kind, source, state and step, with a bar for byte progress — and,
// while it is unfinished, a refresh of the server-rendered page every five seconds (no client-side fetching; the API stays the one source).
import { useEffect } from "react";
import { useRouter } from "next/navigation";
import { useTranslations } from "next-intl";
import { currentJob, isUnfinished, jobFraction, type JobChain } from "@/lib/admin-ops";

export const REFRESH_MS = 5000;

export function AutoRefresh({ active }: { active: boolean }) {
  const router = useRouter();
  useEffect(() => {
    if (!active) return;
    const id = window.setInterval(() => router.refresh(), REFRESH_MS);
    return () => window.clearInterval(id);
  }, [active, router]);
  return null;
}

const SOURCE_LABEL: Record<string, string> = { musicbrainz: "MusicBrainz", wikimedia: "Wikimedia", discogs: "Discogs" };

export function ChainProgress({ chain, testId }: { chain: JobChain; testId: string }) {
  const t = useTranslations("admin.dataStatus.chain");
  const now = currentJob(chain);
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
          return (
            <li
              key={job.id}
              className="flex flex-wrap items-center gap-x-3 gap-y-1 text-caption text-text-secondary"
              data-job-state={job.state}
            >
              <span className="min-w-[11rem] text-text-primary">
                {t(`kind.${kindKey(job.kind)}`)}
                {job.source ? ` · ${SOURCE_LABEL[job.source] ?? job.source}` : ""}
              </span>
              <span className={job.state === "failed" ? "text-state-danger" : undefined}>
                {t(`state.${stateKey(job.state)}`)}
                {job.errorCode ? ` (${job.errorCode})` : ""}
              </span>
              {job === now && job.step ? <code className="text-text-muted">{job.step}</code> : null}
              {job === now && job.state === "running" ? (
                <progress
                  className="h-1.5 w-40 accent-[var(--color-accent-starlight)]"
                  aria-label={t("progress")}
                  max={1}
                  value={fraction ?? undefined}
                />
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

function kindKey(kind: string): "download" | "import" | "maintenance" | "updateCheck" | "other" {
  if (kind === "update-check") return "updateCheck";
  return kind === "download" || kind === "import" || kind === "maintenance" ? kind : "other";
}

function stateKey(state: string): "queued" | "running" | "succeeded" | "failed" | "cancelled" {
  return state === "running" || state === "succeeded" || state === "failed" || state === "cancelled" ? state : "queued";
}
