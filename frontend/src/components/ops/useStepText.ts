"use client";
// What a job is doing, in the page's language (setup import step, admin "Source data" and "Database" cards): the worker's step id as a
// sentence, or the raw id when this version does not know it. The mapping itself is lib/job-steps (pure, unit-tested).
import { useCallback } from "react";
import { useTranslations } from "next-intl";
import { jobPhase, stepLabel, type JobPhase } from "@/lib/job-steps";

type JobLike = { kind: string; source?: string | null; state: string; step?: string | null };

export function useStepText(): (job: JobLike) => string | null {
  const t = useTranslations("jobs.steps");
  return useCallback(
    (job) => {
      if (!job.step) return null;
      const label = stepLabel(job.kind, job.step);
      return label ? t(label.key, { name: label.name }) : job.step;
    },
    [t],
  );
}

/** "Downloading", "Checking" or "Unpacking" for a running download job; null otherwise. */
export function usePhaseText(): (job: JobLike) => string | null {
  const t = useTranslations("jobs.phases");
  return useCallback(
    (job) => {
      const phase: JobPhase | null = jobPhase(job);
      return phase ? t(phase) : null;
    },
    [t],
  );
}
