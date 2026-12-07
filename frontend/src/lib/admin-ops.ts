// Slices 4.3 and 4.4: pure helpers for the admin screen's "Source data" and "Database" cards (no React, no fetch; unit-tested).
import type { components } from "@sonstellation/api-client";
import { localeTag, toNumber } from "@/lib/format";

export type DataStatus = components["schemas"]["DataStatusResponse"];
export type SourceStatus = components["schemas"]["SourceStatusDto"];
export type DiskProbe = components["schemas"]["DiskProbeDto"];
export type UpdateEstimate = components["schemas"]["UpdateEstimateDto"];
export type DatabaseStatus = components["schemas"]["DatabaseStatusResponse"];
export type MaintenanceRun = components["schemas"]["MaintenanceRunDto"];
export type RefusedImport = components["schemas"]["RefusedImportDto"];
export type DiskSpaceProblem = components["schemas"]["DiskSpaceProblem"];
export type JobChain = components["schemas"]["JobChainDto"];
export type Job = components["schemas"]["JobDto"];

export const DATA_SOURCES = ["musicbrainz", "wikimedia", "discogs"] as const;
export type DataSourceName = (typeof DATA_SOURCES)[number];

export function isDataSource(value: string): value is DataSourceName {
  return (DATA_SOURCES as readonly string[]).includes(value);
}

/**
 * `?sources=` as the page received it: known names only, in the canonical order, no duplicates. Null when absent or unreadable (the API's
 * default: every source with an update); an empty list for `none`, the administrator's explicit "nothing chosen".
 */
export function parseSources(value: string | string[] | undefined): DataSourceName[] | null {
  const raw = Array.isArray(value) ? value.join(",") : (value ?? "");
  if (raw.trim() === "none") return [];
  const named = new Set(raw.split(",").map((s) => s.trim()));
  const sources = DATA_SOURCES.filter((s) => named.has(s));
  return sources.length === 0 ? null : sources;
}

/** The status as the card shows it: with nothing chosen, an empty estimate rather than the API's default. */
export function withChoice(status: DataStatus, chosen: readonly DataSourceName[] | null): DataStatus {
  if (chosen === null || chosen.length > 0) return status;
  return {
    ...status,
    estimate: {
      sources: [],
      downloadBytes: null,
      filesBytes: null,
      databaseGrowthBytes: null,
      fits: null,
      requiredBytes: null,
      freeBytes: null,
      disk: null,
      lastDurationSeconds: null,
    },
  };
}

/** Binary units (a disk's "GB" in Windows Explorer is GiB too), one decimal from MB up, in the page's language. */
export function formatBytes(locale: string, value: number | string | null | undefined): string {
  const bytes = toNumber(value, Number.NaN);
  if (!Number.isFinite(bytes)) return "—";
  const units = ["B", "KB", "MB", "GB", "TB"];
  let n = Math.max(0, bytes);
  let unit = 0;
  while (n >= 1024 && unit < units.length - 1) {
    n /= 1024;
    unit += 1;
  }
  const digits = unit < 2 ? 0 : 1;
  return `${new Intl.NumberFormat(localeTag(locale), { minimumFractionDigits: digits, maximumFractionDigits: digits }).format(n)} ${units[unit]}`;
}

/** Whole minutes, or hours and minutes; `under` when it took less than half a minute (an estimate, not a stopwatch). */
export function durationParts(seconds: number | string | null | undefined): { hours: number; minutes: number; under: boolean } | null {
  const s = toNumber(seconds, Number.NaN);
  if (!Number.isFinite(s) || s < 0) return null;
  const total = Math.round(s / 60);
  return { hours: Math.floor(total / 60), minutes: total % 60, under: total === 0 };
}

export function isUnfinished(state: string): boolean {
  return state === "queued" || state === "running";
}

/** The job that runs now, else the first still queued; null when the chain is done. */
export function currentJob(chain: JobChain | null | undefined): Job | null {
  if (!chain) return null;
  return chain.jobs.find((j) => j.state === "running") ?? chain.jobs.find((j) => j.state === "queued") ?? null;
}

/** A job's progress as a fraction for a <progress> bar, when it reports bytes; null otherwise (an indeterminate bar). */
export function jobFraction(job: Job): number | null {
  const total = toNumber(job.bytesTotal, 0);
  if (total <= 0) return null;
  return Math.min(1, Math.max(0, toNumber(job.bytesDone) / total));
}

/** The sources an update would take by default: every source with an update available, in the canonical order. */
/**
 * The daily check as the card words it: a time only when it lies ahead. A new installation's schedule starts at the epoch ("due at once")
 * and a stopped worker falls behind, so a time that has passed means "as soon as the worker runs", never a date in the past.
 */
export function nextCheck(nextCheckAt: string | null | undefined, now: Date): { due: true } | { due: false; at: Date } | null {
  if (!nextCheckAt) return null;
  const at = new Date(nextCheckAt);
  if (Number.isNaN(at.getTime())) return null;
  return at.getTime() > now.getTime() ? { due: false, at } : { due: true };
}

export function defaultChoice(sources: readonly SourceStatus[]): DataSourceName[] {
  return DATA_SOURCES.filter((name) => sources.some((s) => s.source === name && s.advice === "update_available"));
}

/** Free space as the card shows it for one disk: free of total when the total is known. */
export function freeOf(
  locale: string,
  free: number | string | null | undefined,
  total: number | string | null | undefined,
): { free: string; total: string | null } {
  return { free: formatBytes(locale, free), total: total == null ? null : formatBytes(locale, total) };
}

/** The refused imports among the chosen sources: a lift of the delete guard counts for exactly these releases (rule large-delete-override-v2). */
export function refusedAmong(guardFailures: readonly RefusedImport[], chosen: readonly string[]): RefusedImport[] {
  return guardFailures.filter((r) => chosen.includes(r.source));
}

/** The typed 422 of a data update (the contract's DiskSpaceProblem); null for any other error body. */
export function diskShortage(error: unknown): { requiredBytes: number; freeBytes: number; disk: string } | null {
  if (typeof error !== "object" || error === null || !("requiredBytes" in error) || !("freeBytes" in error) || !("disk" in error))
    return null;
  const problem = error as DiskSpaceProblem;
  return {
    requiredBytes: toNumber(problem.requiredBytes, Number.NaN),
    freeBytes: toNumber(problem.freeBytes, Number.NaN),
    disk: problem.disk,
  };
}

/**
 * Calls `tick` every `ms` while the tab is visible; a hidden tab asks nothing, and a tab shown again catches up at once and carries on.
 * Returns the function that stops it. One loop per page (review 4.3/4.4, L5).
 */
export function refreshWhileVisible(doc: EventTarget & { readonly hidden: boolean }, tick: () => void, ms: number): () => void {
  let timer: ReturnType<typeof setInterval> | null = null;
  const pause = () => {
    if (timer !== null) clearInterval(timer);
    timer = null;
  };
  const start = () => {
    pause();
    timer = setInterval(tick, ms);
  };
  const onChange = () => {
    if (doc.hidden) {
      pause();
      return;
    }
    tick();
    start();
  };
  if (!doc.hidden) start();
  doc.addEventListener("visibilitychange", onChange);
  return () => {
    pause();
    doc.removeEventListener("visibilitychange", onChange);
  };
}
