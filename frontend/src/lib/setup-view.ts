// Pure view logic of the setup screen (D-49): which step to show, the estimate for a selection, sizes, speeds and times in the visitor's
// language (D-06), and the progress announcements for assistive technology (WCAG 2.2: status messages, polite).
import { refreshWhileVisible } from "@/lib/admin-ops";
import { localeTag } from "@/lib/format";
import type { SetupEstimate, SetupJob, SetupProgress } from "@/lib/setup-server";

export const STEPS = ["welcome", "disk", "sources", "import", "keys", "admin", "done"] as const;
export type Step = (typeof STEPS)[number];
export type Source = "musicbrainz" | "wikimedia" | "discogs";
export const SOURCES: readonly Source[] = ["musicbrainz", "wikimedia", "discogs"];

const ACTIVE = new Set(["queued", "running"]);

export function isActive(job: { state: string } | null | undefined): boolean {
  return job !== null && job !== undefined && ACTIVE.has(job.state);
}

/** After a reload: where the operator left off, read from what the server knows. The account on record decides, not the latest job. */
export function initialStep(progress: SetupProgress): Step {
  if (progress.adminCreated) return "done";
  if (progress.adminJob && isActive(progress.adminJob)) return "admin";
  if (progress.chain.length > 0) return "import";
  if (progress.probe || isActive(progress.probeJob)) return "disk";
  return "welcome";
}

/** The error code of the latest first-admin job, while it failed and no account is on record ("?" without a code); else null. */
export function adminJobError(progress: SetupProgress): string | null {
  if (progress.adminCreated || progress.adminJob?.state !== "failed") return null;
  return progress.adminJob.errorCode ?? "?";
}

/**
 * Polls while the tab is visible: `load` every `ms`, never while the previous call is still under way (a slow server is not asked twice),
 * nothing while hidden, at once when shown again. The returned function stops it and aborts the call under way (the screen went away).
 */
export function pollWhileVisible(
  doc: EventTarget & { readonly hidden: boolean },
  load: (signal: AbortSignal) => Promise<void>,
  ms: number,
): () => void {
  let underWay: AbortController | null = null;
  const stop = refreshWhileVisible(
    doc,
    () => {
      if (underWay) return;
      const own = new AbortController();
      underWay = own;
      const done = () => {
        if (underWay === own) underWay = null;
      };
      load(own.signal).then(done, done);
    },
    ms,
  );
  return () => {
    stop();
    underWay?.abort();
    underWay = null;
  };
}

/** Rule setup-disk-estimate-v1's answer for exactly this selection, or null before the probe. */
export function estimateFor(progress: SetupProgress, selected: readonly Source[]): SetupEstimate | null {
  const key = [...selected].sort().join(",");
  return progress.estimates.find((e) => [...e.sources].sort().join(",") === key) ?? null;
}

/** The current job of the chain: the running one, else the first waiting one, else null. */
export function currentJob(chain: readonly SetupJob[]): SetupJob | null {
  return chain.find((j) => j.state === "running") ?? chain.find((j) => j.state === "queued") ?? null;
}

export function chainFailed(chain: readonly SetupJob[]): SetupJob | null {
  return chain.find((j) => j.state === "failed" || j.state === "cancelled") ?? null;
}

export function chainDone(chain: readonly SetupJob[]): boolean {
  return chain.length > 0 && chain.every((j) => j.state === "succeeded");
}

/** The API's int64 fields may arrive as JSON numbers or strings. */
export function num(value: number | string | null | undefined): number | null {
  if (value === null || value === undefined) return null;
  const n = Number(value);
  return Number.isFinite(n) ? n : null;
}

/** Decimal units as disk makers and Docker Desktop show them: 12.3 GB. */
export function formatBytes(locale: string, bytes: number): string {
  const units = ["byte", "kilobyte", "megabyte", "gigabyte", "terabyte"] as const;
  let value = Math.max(0, bytes);
  let unit = 0;
  while (value >= 1000 && unit < units.length - 1) {
    value /= 1000;
    unit += 1;
  }
  return new Intl.NumberFormat(localeTag(locale), {
    style: "unit",
    unit: units[unit],
    unitDisplay: "short",
    maximumFractionDigits: value < 10 && unit > 0 ? 1 : 0,
  }).format(value);
}

/** A remaining time, rounded: under a minute, in minutes, or in hours and minutes. */
export function formatDuration(locale: string, seconds: number): string {
  const tag = localeTag(locale);
  const unit = (value: number, name: "second" | "minute" | "hour") =>
    new Intl.NumberFormat(tag, { style: "unit", unit: name, unitDisplay: "long" }).format(value);
  if (seconds < 60) return unit(Math.max(1, Math.round(seconds)), "second");
  const minutes = Math.round(seconds / 60);
  if (minutes < 60) return unit(minutes, "minute");
  const hours = Math.floor(minutes / 60);
  const rest = minutes % 60;
  return rest === 0 ? unit(hours, "hour") : `${unit(hours, "hour")} ${unit(rest, "minute")}`;
}

export type Sample = { jobId: string; bytes: number; at: number };

/**
 * Bytes per second of one job, smoothed over the samples the screen took while polling (the worker reports bytes, not speed). Null until two
 * samples of the same job, at least a second apart, show progress.
 */
export function speedOf(samples: readonly Sample[], jobId: string): number | null {
  const own = samples.filter((s) => s.jobId === jobId);
  if (own.length < 2) return null;
  const first = own[0]!;
  const last = own[own.length - 1]!;
  const seconds = (last.at - first.at) / 1000;
  if (seconds < 1 || last.bytes <= first.bytes) return null;
  return (last.bytes - first.bytes) / seconds;
}

/** Keeps the last 30 seconds of samples. */
export function addSample(samples: readonly Sample[], sample: Sample): Sample[] {
  return [...samples.filter((s) => s.jobId === sample.jobId && sample.at - s.at <= 30_000), sample];
}

/** The tenth reached (0–10), for an announcement every 10 %; null without a known total. */
export function tenth(job: SetupJob): number | null {
  const total = num(job.bytesTotal);
  const done = num(job.bytesDone);
  if (!total || total <= 0 || done === null) return null;
  return Math.min(10, Math.floor((done / total) * 10));
}
