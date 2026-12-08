"use client";

// D-49 first-run setup screen (ADR 0018 "Slice 4.2"; no design screen exists — same visual language as the landing: night sky, glass
// panels, starlight accents). One step at a time with a step list; the server's state decides where a reload lands. Progress is polled every
// two seconds through the BFF; step changes and every 10 % are announced politely (WCAG 2.2 status messages).
import { useCallback, useEffect, useId, useRef, useState } from "react";
import { useFormatter, useTranslations } from "next-intl";
import type { SetupJob, SetupProgress } from "@/lib/setup-server";
import {
  addSample,
  adminJobError,
  chainDone,
  chainFailed,
  currentJob,
  estimateFor,
  finishGroups,
  formatDuration,
  initialStep,
  isActive,
  num,
  pendingSources,
  pollWhileVisible,
  SOURCES,
  speedOf,
  STEPS,
  tenth,
  type Sample,
  type Source,
  type Step,
} from "@/lib/setup-view";
import type { AdditionSource } from "@/lib/additions";
import { formatBytes, formatInteger } from "@/lib/format";
import { countedUnit, progressMeasure, unpacks } from "@/lib/job-steps";
import { usePhaseText, useStepText } from "@/components/ops/useStepText";

const POLL_MS = 2000;
const PROBE_MAX_AGE_MS = 10 * 60 * 1000;

const card = "glass-strong mt-6 rounded-panel p-5 md:p-7";
const primary =
  "rounded-pill bg-accent-starlight px-5 py-2 text-small font-medium text-sky-950 disabled:cursor-not-allowed disabled:opacity-50";
const secondary = "rounded-pill border border-glass-border px-5 py-2 text-small text-text-primary disabled:opacity-50";
const input =
  "mt-1 w-full rounded-card border border-glass-border bg-sky-800/80 px-3 py-2 text-small text-text-primary aria-[invalid=true]:border-state-danger";
const h2 = "font-display text-[28px] leading-tight text-text-primary";

type Call = { status: number; body: unknown };

/** next-intl's typed keys cannot follow codes that come from the API: these look such a key up, and say whether it exists. */
type Dynamic = { (key: string, values?: Record<string, string | number>): string; has(key: string): boolean };
const dynamic = (t: unknown) => t as Dynamic;

async function call(method: "GET" | "POST" | "PUT", op: string, body?: unknown, signal?: AbortSignal): Promise<Call> {
  const response = await fetch(`/api/setup/${op}`, {
    method,
    headers: body === undefined ? {} : { "Content-Type": "application/json" },
    body: body === undefined ? undefined : JSON.stringify(body),
    cache: "no-store",
    signal,
  });
  const text = await response.text();
  let parsed: unknown = null;
  try {
    parsed = text ? JSON.parse(text) : null;
  } catch {
    parsed = null;
  }
  return { status: response.status, body: parsed };
}

function fieldErrors(body: unknown): Record<string, string[]> {
  if (typeof body === "object" && body !== null && "errors" in body) {
    const errors = (body as { errors: unknown }).errors;
    if (typeof errors === "object" && errors !== null) return errors as Record<string, string[]>;
  }
  return {};
}

export function SetupWizard({ initial, locale }: { initial: SetupProgress; locale: string }) {
  const t = useTranslations("setup");
  const [progress, setProgress] = useState<SetupProgress>(initial);
  const [step, setStep] = useState<Step>(() => initialStep(initial));
  const [closed, setClosed] = useState(false);
  const [announcement, setAnnouncement] = useState("");
  const [samples, setSamples] = useState<Sample[]>([]);
  const heading = useRef<HTMLHeadingElement>(null);
  const firstRender = useRef(true);
  const lastAnnounced = useRef<{ job: string | null; tenth: number | null }>({ job: null, tenth: null });

  const jobLabel = useJobLabel();

  // Speed samples and the polite announcements of the current job (on a new job, and on every 10 %), taken with every answer.
  const observe = useCallback(
    (next: SetupProgress) => {
      const job = currentJob(next.chain);
      if (!job) return;
      const bytes = num(job.bytesDone);
      if (bytes !== null) setSamples((s) => addSample(s, { jobId: job.id, bytes, at: Date.now() }));
      const reached = tenth(job);
      const seen = lastAnnounced.current;
      if (seen.job !== job.id) {
        lastAnnounced.current = { job: job.id, tenth: reached };
        setAnnouncement(t("import.announceJob", { job: jobLabel(job, true) }));
      } else if (reached !== null && reached !== seen.tenth) {
        lastAnnounced.current = { job: job.id, tenth: reached };
        // With the phase: a download job's percentage starts again when it goes on to check and unpack.
        setAnnouncement(t("import.announcePercent", { job: jobLabel(job, true), percent: reached * 10 }));
      }
    },
    [jobLabel, t],
  );

  const refresh = useCallback(
    async (signal?: AbortSignal) => {
      try {
        const result = await call("GET", "progress", undefined, signal);
        if (signal?.aborted) return;
        if (result.status === 404) {
          setClosed(true);
          return;
        }
        if (result.status === 200 && result.body) {
          const next = result.body as SetupProgress;
          setProgress(next);
          observe(next);
        }
      } catch {
        // A missed poll is retried two seconds later; an aborted one (the screen went away) is not.
      }
    },
    [observe],
  );
  /** For the steps: ask again now, after a change of their own. */
  const refreshNow = useCallback(() => refresh(), [refresh]);

  // C-L6: one request at a time, none while the tab is hidden, the one under way aborted when the screen goes away.
  useEffect(() => {
    if (closed) return;
    return pollWhileVisible(document, refresh, POLL_MS);
  }, [refresh, closed]);

  // Focus follows the step for keyboard and screen-reader users (not on the first render: the page title comes first).
  useEffect(() => {
    if (firstRender.current) {
      firstRender.current = false;
      return;
    }
    heading.current?.focus();
  }, [step]);

  const go = (next: Step) => setStep(next);
  const index = STEPS.indexOf(step);

  return (
    <div data-testid="setup-wizard" data-step={step}>
      <nav aria-label={t("stepsLabel")} className="mt-8">
        <p className="text-caption text-text-muted">{t("stepOf", { current: index + 1, total: STEPS.length })}</p>
        <ol className="mt-2 flex flex-wrap gap-2">
          {STEPS.map((s, i) => (
            <li
              key={s}
              aria-current={s === step ? "step" : undefined}
              className={`rounded-pill border px-3 py-1 text-caption ${
                s === step
                  ? "border-accent-starlight text-accent-starlight"
                  : i < index
                    ? "border-glass-border text-text-secondary"
                    : "border-glass-border text-text-muted"
              }`}
            >
              {t(`steps.${s}`)}
            </li>
          ))}
        </ol>
      </nav>
      <p role="status" aria-live="polite" className="sr-only" data-testid="setup-announcement">
        {announcement}
      </p>
      {closed ? (
        <Finished locale={locale} headingRef={heading} background={pendingSources(progress.chain)} />
      ) : step === "welcome" ? (
        <Welcome headingRef={heading} onNext={() => go("disk")} />
      ) : step === "disk" ? (
        <Disk
          progress={progress}
          locale={locale}
          headingRef={heading}
          refresh={refreshNow}
          onBack={() => go("welcome")}
          onNext={() => go("sources")}
        />
      ) : step === "sources" ? (
        <Sources
          progress={progress}
          locale={locale}
          headingRef={heading}
          refresh={refreshNow}
          onBack={() => go("disk")}
          onStarted={() => go("import")}
        />
      ) : step === "import" ? (
        <Import
          progress={progress}
          locale={locale}
          samples={samples}
          headingRef={heading}
          onRetry={() => go("sources")}
          onNext={() => go("keys")}
        />
      ) : step === "keys" ? (
        <Keys progress={progress} headingRef={heading} refresh={refreshNow} onBack={() => go("import")} onNext={() => go("admin")} />
      ) : step === "admin" ? (
        <Admin progress={progress} headingRef={heading} refresh={refreshNow} onBack={() => go("keys")} onNext={() => go("done")} />
      ) : (
        <Done
          progress={progress}
          locale={locale}
          samples={samples}
          headingRef={heading}
          refresh={refreshNow}
          onBack={() => go("admin")}
          onFinished={() => setClosed(true)}
        />
      )}
    </div>
  );
}

type HeadingRef = React.RefObject<HTMLHeadingElement | null>;

function StepHeading({ headingRef, children }: { headingRef: HeadingRef; children: React.ReactNode }) {
  return (
    <h2 ref={headingRef} tabIndex={-1} className={`${h2} outline-none`} data-testid="setup-step-title">
      {children}
    </h2>
  );
}

/**
 * A job's name, and with `withPhase` what a running download job is doing now ("Download and unpack MusicBrainz · Unpacking"): one job
 * downloads, checks and unpacks, and its bar starts again for each.
 */
export function useJobLabel() {
  const t = useTranslations("setup.import");
  const phaseText = usePhaseText();
  return useCallback(
    (job: SetupJob, withPhase = false) => {
      const source = job.source ? dynamic(t)(`sourceNames.${job.source}`) : "";
      const name =
        job.kind === "download"
          ? t(unpacks(job) ? "jobs.downloadUnpack" : "jobs.download", { source })
          : job.kind === "import"
            ? t("jobs.import", { source })
            : t("jobs.maintenance");
      const phase = withPhase ? phaseText(job) : null;
      return phase ? t("phase", { job: name, phase }) : name;
    },
    [t, phaseText],
  );
}

function Welcome({ headingRef, onNext }: { headingRef: HeadingRef; onNext: () => void }) {
  const t = useTranslations("setup.welcome");
  const items = ["measure", "choose", "import", "keys", "admin"] as const;
  return (
    <section className={card} aria-labelledby="setup-welcome">
      <StepHeading headingRef={headingRef}>
        <span id="setup-welcome">{t("title")}</span>
      </StepHeading>
      <p className="mt-3 text-body text-text-secondary">{t("intro")}</p>
      <h3 className="mt-5 text-small font-medium text-text-primary">{t("what")}</h3>
      <ol className="mt-2 list-decimal space-y-1 pl-5 text-small text-text-secondary">
        {items.map((item) => (
          <li key={item}>{t(`items.${item}`)}</li>
        ))}
      </ol>
      <p className="mt-4 text-caption text-text-muted">{t("local")}</p>
      <div className="mt-6">
        <button type="button" className={primary} onClick={onNext} data-testid="setup-begin">
          {t("start")}
        </button>
      </div>
    </section>
  );
}

function Disk({
  progress,
  locale,
  headingRef,
  refresh,
  onBack,
  onNext,
}: {
  progress: SetupProgress;
  locale: string;
  headingRef: HeadingRef;
  refresh: () => Promise<void>;
  onBack: () => void;
  onNext: () => void;
}) {
  const t = useTranslations("setup");
  const format = useFormatter();
  const asked = useRef(false);
  const measuring = isActive(progress.probeJob);
  const probe = progress.probe;

  const measure = useCallback(async () => {
    asked.current = true;
    await call("POST", "probe", {});
    await refresh();
  }, [refresh]);

  // Measure on arrival when there is no recent measurement (the worker keeps a probe for ten minutes).
  useEffect(() => {
    if (asked.current || measuring) return;
    const age = probe ? Date.now() - new Date(probe.checkedAt).getTime() : Infinity;
    if (age > PROBE_MAX_AGE_MS || progress.probeJob?.state === "failed") void measure();
  }, [measuring, probe, progress.probeJob?.state, measure]);

  const size = (n: number | string | null | undefined) => formatBytes(locale, num(n) ?? 0);
  return (
    <section className={card} aria-labelledby="setup-disk" aria-busy={measuring}>
      <StepHeading headingRef={headingRef}>
        <span id="setup-disk">{t("disk.title")}</span>
      </StepHeading>
      <p className="mt-3 text-body text-text-secondary">{t("disk.intro")}</p>
      {measuring ? (
        <p className="mt-4 text-small text-text-secondary" data-testid="setup-measuring">
          {t("disk.measuring")}
        </p>
      ) : progress.probeJob?.state === "failed" ? (
        <p className="mt-4 text-small text-state-danger">{t("disk.measureFailed", { code: progress.probeJob.errorCode ?? "?" })}</p>
      ) : null}
      {probe ? (
        <div className="mt-4" data-testid="setup-probe">
          <table className="w-full text-left text-small">
            <caption className="text-left text-caption text-text-muted">{t("disk.sourcesCaption")}</caption>
            <thead>
              <tr className="text-caption text-text-muted">
                <th scope="col" className="py-1 pr-3 font-normal">
                  {t("disk.colSource")}
                </th>
                <th scope="col" className="py-1 pr-3 font-normal">
                  {t("disk.colRelease")}
                </th>
                <th scope="col" className="py-1 font-normal">
                  {t("disk.colSize")}
                </th>
              </tr>
            </thead>
            <tbody>
              {probe.sources.map((s) => (
                <tr key={s.source} className="border-t border-glass-border text-text-secondary">
                  <th scope="row" className="py-2 pr-3 font-normal text-text-primary">
                    {dynamic(t)(`import.sourceNames.${s.source}`)}
                  </th>
                  <td className="py-2 pr-3 tabular">{s.version ?? "—"}</td>
                  <td className="py-2 tabular">
                    {s.errorCode ? (
                      <span className="text-state-danger">{t("disk.unavailable", { code: s.errorCode })}</span>
                    ) : s.source === "wikimedia" ? (
                      t("disk.estimated", { size: size(s.bytes) })
                    ) : (
                      size(s.bytes)
                    )}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
          <ul className="mt-4 space-y-1 text-small text-text-secondary">
            <li data-testid="setup-free-data">{t("disk.freeData", { size: size(probe.dataFreeBytes) })}</li>
            {probe.databaseFreeBytes !== null && !probe.sharedDisk ? (
              <li>{t("disk.freeDatabase", { size: size(probe.databaseFreeBytes) })}</li>
            ) : null}
            {probe.sharedDisk ? <li>{t("disk.sharedDisk")}</li> : null}
          </ul>
          <p className="mt-2 text-caption text-text-muted">
            {t("disk.measuredAt", { when: format.relativeTime(new Date(probe.checkedAt), new Date()) })}
          </p>
        </div>
      ) : null}
      <aside className="mt-5 rounded-card border border-glass-border p-4" aria-labelledby="setup-docker">
        <h3 id="setup-docker" className="text-small font-medium text-text-primary">
          {t("disk.dockerTitle")}
        </h3>
        <p className="mt-1 text-small text-text-secondary">{t("disk.docker")}</p>
      </aside>
      <div className="mt-6 flex flex-wrap gap-3">
        <button type="button" className={secondary} onClick={onBack}>
          {t("back")}
        </button>
        <button type="button" className={secondary} onClick={() => void measure()} disabled={measuring} data-testid="setup-measure">
          {t("disk.again")}
        </button>
        <button type="button" className={primary} onClick={onNext} disabled={!probe || measuring} data-testid="setup-disk-next">
          {t("next")}
        </button>
      </div>
    </section>
  );
}

function Sources({
  progress,
  locale,
  headingRef,
  refresh,
  onBack,
  onStarted,
}: {
  progress: SetupProgress;
  locale: string;
  headingRef: HeadingRef;
  refresh: () => Promise<void>;
  onBack: () => void;
  onStarted: () => void;
}) {
  const t = useTranslations("setup");
  const id = useId();
  const [selected, setSelected] = useState<Source[]>(["musicbrainz", "wikimedia", "discogs"]);
  const [contact, setContact] = useState("");
  const [contactError, setContactError] = useState<string | null>(null);
  const [message, setMessage] = useState<string | null>(null);
  const [pending, setPending] = useState(false);

  const estimate = estimateFor(progress, selected);
  const musicBrainz = progress.probe?.sources.find((s) => s.source === "musicbrainz");
  const blocked = !estimate || !estimate.allowed || !musicBrainz || musicBrainz.errorCode !== null;
  const wantsWikimedia = selected.includes("wikimedia");
  const size = (n: number | string) => formatBytes(locale, num(n) ?? 0);

  const toggle = (source: Source, on: boolean) => setSelected((s) => SOURCES.filter((x) => (x === source ? on : s.includes(x))));

  const start = async () => {
    setPending(true);
    setMessage(null);
    setContactError(null);
    try {
      if (wantsWikimedia && (contact.trim() !== "" || !progress.wikimediaContactSet)) {
        const saved = await call("PUT", "wikimedia-contact", { contact: contact.trim() });
        if (saved.status !== 204) {
          setContactError(t("sources.contactInvalid"));
          return;
        }
      }
      const result = await call("POST", "start", { sources: selected });
      if (result.status === 202) {
        await refresh();
        onStarted();
        return;
      }
      const codes = fieldErrors(result.body).sources ?? [];
      if (codes.includes("wikimedia_contact_missing")) setContactError(t("sources.contactMissing"));
      else setMessage(result.status === 409 ? t("sources.busy") : t("failed"));
    } catch {
      setMessage(t("unreachable"));
    } finally {
      setPending(false);
    }
  };

  const describe = (source: Source) => `${id}-${source}-text${source === "musicbrainz" ? "" : ` ${id}-${source}-loss`}`;
  return (
    <section className={card} aria-labelledby="setup-sources">
      <StepHeading headingRef={headingRef}>
        <span id="setup-sources">{t("sources.title")}</span>
      </StepHeading>
      <p className="mt-3 text-body text-text-secondary">{t("sources.intro")}</p>
      <fieldset className="mt-5">
        <legend className="text-small font-medium text-text-primary">{t("sources.legend")}</legend>
        <ul className="mt-2 space-y-3">
          {SOURCES.map((source) => (
            <li key={source} className="rounded-card border border-glass-border p-3">
              <label className="flex items-start gap-3 text-small text-text-primary">
                <input
                  type="checkbox"
                  className="mt-1"
                  checked={selected.includes(source)}
                  // MusicBrainz is required: it stays checked, but it is not disabled so keyboard and screen-reader users still reach it.
                  onChange={(e) => source !== "musicbrainz" && toggle(source, e.target.checked)}
                  aria-describedby={describe(source)}
                  data-testid={`setup-source-${source}`}
                />
                <span>
                  {t(`sources.${source}`)}
                  {source === "musicbrainz" ? (
                    <span className="ml-2 text-caption text-accent-starlight">{t("sources.required")}</span>
                  ) : null}
                  <span id={`${id}-${source}-text`} className="mt-1 block text-caption text-text-secondary">
                    {t(`sources.${source}Text`)}
                  </span>
                  {source !== "musicbrainz" ? (
                    <span id={`${id}-${source}-loss`} className="mt-1 block text-caption text-text-muted">
                      {t(`sources.${source}Loss`)}
                    </span>
                  ) : null}
                </span>
              </label>
            </li>
          ))}
        </ul>
      </fieldset>
      {wantsWikimedia ? (
        <label className="mt-5 block text-small text-text-secondary">
          {t("sources.contact")}
          <input
            type="text"
            inputMode="email"
            autoComplete="email"
            spellCheck={false}
            maxLength={200}
            value={contact}
            onChange={(e) => setContact(e.target.value)}
            placeholder={progress.wikimediaContactSet ? "••••••" : "you@example.org"}
            className={input}
            aria-invalid={contactError !== null}
            aria-describedby={`${id}-contact-hint${contactError ? ` ${id}-contact-error` : ""}`}
            data-testid="setup-contact"
          />
          <span id={`${id}-contact-hint`} className="mt-1 block text-caption text-text-muted">
            {t("sources.contactHint")}
          </span>
          {contactError ? (
            <span id={`${id}-contact-error`} className="mt-1 block text-caption text-state-danger">
              {contactError}
            </span>
          ) : null}
        </label>
      ) : null}
      <div className="mt-5 text-small" data-testid="setup-estimate">
        {estimate ? (
          <>
            <p className="text-text-secondary">
              {t("sources.need", {
                required: size(estimate.requiredBytes),
                free: size(estimate.freeBytes),
                disk: dynamic(t)(`sources.disks.${estimate.disk}`),
              })}
            </p>
            <p className={estimate.allowed ? "mt-1 text-state-success" : "mt-1 text-state-danger"}>
              {estimate.allowed ? t("sources.enough") : t("sources.notEnough")}
            </p>
          </>
        ) : (
          <p className="text-text-secondary">{t("sources.noEstimate")}</p>
        )}
        {musicBrainz?.errorCode ? <p className="mt-1 text-state-danger">{t("sources.musicBrainzUnavailable")}</p> : null}
      </div>
      <p role="status" className="mt-3 text-small text-state-danger">
        {message}
      </p>
      <div className="mt-4 flex flex-wrap gap-3">
        <button type="button" className={secondary} onClick={onBack}>
          {t("back")}
        </button>
        <button type="button" className={primary} onClick={() => void start()} disabled={blocked || pending} data-testid="setup-start">
          {t("sources.start")}
        </button>
      </div>
    </section>
  );
}

function Import({
  progress,
  locale,
  samples,
  headingRef,
  onRetry,
  onNext,
}: {
  progress: SetupProgress;
  locale: string;
  samples: readonly Sample[];
  headingRef: HeadingRef;
  onRetry: () => void;
  onNext: () => void;
}) {
  const t = useTranslations("setup");
  const label = useJobLabel();
  const failed = chainFailed(progress.chain);
  const done = chainDone(progress.chain);
  const reason = (code: string | null | undefined) => {
    const key = code ?? "other";
    return dynamic(t).has(`import.errors.${key}`) ? dynamic(t)(`import.errors.${key}`) : t("import.errors.other", { code: key });
  };
  return (
    <section className={card} aria-labelledby="setup-import">
      <StepHeading headingRef={headingRef}>
        <span id="setup-import">{t("import.title")}</span>
      </StepHeading>
      <p className="mt-3 text-body text-text-secondary">{t("import.intro")}</p>
      {progress.chain.length === 0 ? <p className="mt-4 text-small text-text-secondary">{t("import.none")}</p> : null}
      <ol className="mt-5 space-y-3" data-testid="setup-chain">
        {progress.chain.map((job) => (
          <JobRow key={job.id} job={job} label={label(job, true)} locale={locale} speed={speedOf(samples, job.id)} />
        ))}
      </ol>
      {progress.log.length > 0 ? (
        <details className="mt-5" open>
          <summary className="cursor-pointer text-small text-text-primary">{t("import.log")}</summary>
          <ul
            className="mt-2 max-h-48 overflow-auto rounded-card bg-sky-950/70 p-3 font-mono text-caption text-text-secondary"
            data-testid="setup-log"
          >
            {progress.log.slice(-8).map((line) => (
              <li key={String(line.sequence)} className={line.level === "error" ? "text-state-danger" : undefined}>
                {line.message}
              </li>
            ))}
          </ul>
        </details>
      ) : null}
      {failed ? (
        <div className="mt-4" role="alert">
          <p className="text-small text-state-danger">{t("import.failed", { reason: reason(failed.errorCode) })}</p>
        </div>
      ) : done ? (
        <p className="mt-4 text-small text-state-success" data-testid="setup-import-done">
          {t("import.allDone")}
        </p>
      ) : null}
      <div className="mt-6 flex flex-wrap gap-3">
        {failed ? (
          <button type="button" className={secondary} onClick={onRetry} data-testid="setup-retry">
            {t("import.retry")}
          </button>
        ) : null}
        <button type="button" className={primary} onClick={onNext} disabled={progress.chain.length === 0} data-testid="setup-import-next">
          {done ? t("next") : t("import.continue")}
        </button>
      </div>
    </section>
  );
}

/** One job of the import chain: name (with the phase of a download job), state, bar or moving band, sizes and the step in words. */
export function JobRow({ job, label, locale, speed }: { job: SetupJob; label: string; locale: string; speed: number | null }) {
  const t = useTranslations("setup.import");
  const tCounted = useTranslations("jobs.counted");
  const stepText = useStepText();
  const done = num(job.bytesDone) ?? 0;
  const total = num(job.bytesTotal);
  const rows = num(job.rows) ?? 0;
  const percent = total && total > 0 ? Math.min(100, Math.round((done / total) * 100)) : null;
  // Maintenance counts tables and indexes in the same pair of numbers: no bytes, no speed, no time left.
  const bytes = progressMeasure(job) === "bytes";
  // The Wikimedia fetch counts artists and pages, and says so ("2,500 of 10,000 artists").
  const unit = job.state === "running" ? countedUnit(job) : null;
  const eta = bytes && speed && total && job.state === "running" ? (total - done) / speed : null;
  const step = job.state === "running" ? stepText(job) : null;
  const bar =
    "mt-2 h-1.5 w-full appearance-none overflow-hidden rounded-pill bg-sky-800 [&::-moz-progress-bar]:bg-accent-starlight [&::-webkit-progress-bar]:bg-sky-800 [&::-webkit-progress-value]:bg-accent-starlight";
  const stateColour =
    job.state === "succeeded"
      ? "text-state-success"
      : job.state === "failed" || job.state === "cancelled"
        ? "text-state-danger"
        : "text-accent-starlight";
  return (
    <li className="rounded-card border border-glass-border p-3" data-testid="setup-job" data-kind={job.kind} data-state={job.state}>
      <div className="flex flex-wrap items-baseline justify-between gap-2">
        <span className="text-small text-text-primary">{label}</span>
        <span className={`text-caption ${stateColour}`}>{dynamic(t)(`states.${job.state}`)}</span>
      </div>
      {job.state === "running" || (job.state === "succeeded" && (total || rows > 0)) ? (
        <>
          {percent !== null ? (
            <progress className={bar} max={100} value={percent} aria-label={label} data-testid="setup-job-bar">
              {percent} %
            </progress>
          ) : job.state === "running" ? (
            // No total: a set-based import stage, or a step that is one query. A moving band (still and striped with reduced motion);
            // a bar frozen at the last percentage would read as a hanging job.
            <div role="progressbar" aria-label={label} className="busy-bar mt-2 h-1.5 w-full" data-testid="setup-job-busy" />
          ) : null}
          <p className="mt-1 text-caption tabular text-text-secondary">
            {total
              ? unit
                ? tCounted(unit, { done: formatInteger(locale, done), total: formatInteger(locale, total) })
                : t("progress", {
                    done: bytes ? formatBytes(locale, done, { unitOf: total }) : formatInteger(locale, done),
                    total: bytes ? formatBytes(locale, total) : formatInteger(locale, total),
                  })
              : null}
            {!total && job.state === "running" ? t("noPercentage") : null}
            {!total && job.state !== "running" && rows > 0 ? t("rows", { rows }) : null}
            {bytes && speed && job.state === "running" ? ` · ${t("speed", { speed: formatBytes(locale, speed) })}` : null}
            {eta !== null ? ` · ${t("eta", { eta: formatDuration(locale, eta) })}` : null}
          </p>
        </>
      ) : null}
      {step ? (
        <p className="mt-1 text-caption text-text-muted" data-testid="setup-job-step" data-step={job.step}>
          {t("step", { step })}
        </p>
      ) : null}
    </li>
  );
}

function Keys({
  progress,
  headingRef,
  refresh,
  onBack,
  onNext,
}: {
  progress: SetupProgress;
  headingRef: HeadingRef;
  refresh: () => Promise<void>;
  onBack: () => void;
  onNext: () => void;
}) {
  const t = useTranslations("setup");
  const id = useId();
  const [value, setValue] = useState("");
  const [message, setMessage] = useState<{ text: string; ok: boolean } | null>(null);
  const [pending, setPending] = useState(false);

  const save = async () => {
    setPending(true);
    try {
      const result = await call("PUT", "keys/anthropic", { value });
      if (result.status === 204) {
        setValue("");
        setMessage({ text: t("saved"), ok: true });
        await refresh();
      } else {
        setMessage({ text: result.status === 400 ? t("keys.tooLong") : t("failed"), ok: false });
      }
    } catch {
      setMessage({ text: t("unreachable"), ok: false });
    } finally {
      setPending(false);
    }
  };

  return (
    <section className={card} aria-labelledby="setup-keys">
      <StepHeading headingRef={headingRef}>
        <span id="setup-keys">{t("keys.title")}</span>
      </StepHeading>
      <p className="mt-3 text-body text-text-secondary">{t("keys.intro")}</p>
      <form
        className="mt-5"
        onSubmit={(e) => {
          e.preventDefault();
          void save();
        }}
      >
        <label className="block text-small text-text-secondary">
          {t("keys.anthropic")}
          <input
            type="password"
            autoComplete="off"
            spellCheck={false}
            value={value}
            onChange={(e) => setValue(e.target.value)}
            className={input}
            aria-describedby={`${id}-hint ${id}-missing ${id}-state`}
            data-testid="setup-anthropic"
          />
        </label>
        <p id={`${id}-hint`} className="mt-1 text-caption text-text-muted">
          {t("keys.anthropicHint")}
        </p>
        <p id={`${id}-missing`} className="mt-1 text-caption text-text-muted">
          {t("keys.anthropicMissing")}
        </p>
        <p id={`${id}-state`} className="mt-2 text-small text-text-secondary" data-testid="setup-key-state">
          {progress.anthropicKeySet ? t("keys.set") : t("keys.notSet")}
        </p>
        <div className="mt-3 flex flex-wrap items-center gap-3">
          <button type="submit" className={secondary} disabled={pending || value.trim() === ""}>
            {t("save")}
          </button>
          <p role="status" className={`text-small ${message?.ok ? "text-state-success" : "text-state-danger"}`}>
            {message?.text}
          </p>
        </div>
      </form>
      <p className="mt-5 text-small text-text-secondary">{t("keys.alternative")}</p>
      <div className="mt-6 flex flex-wrap gap-3">
        <button type="button" className={secondary} onClick={onBack}>
          {t("back")}
        </button>
        <button type="button" className={primary} onClick={onNext} data-testid="setup-keys-next">
          {progress.anthropicKeySet ? t("next") : t("skip")}
        </button>
      </div>
    </section>
  );
}

function Admin({
  progress,
  headingRef,
  refresh,
  onBack,
  onNext,
}: {
  progress: SetupProgress;
  headingRef: HeadingRef;
  refresh: () => Promise<void>;
  onBack: () => void;
  onNext: () => void;
}) {
  const t = useTranslations("setup");
  const id = useId();
  const [errors, setErrors] = useState<Record<string, string[]>>({});
  const [message, setMessage] = useState<string | null>(null);
  const [pending, setPending] = useState(false);
  // C-M1: the account on record decides, not the latest job (a retry can fail after the account was made).
  const created = progress.adminCreated;
  const creating = !created && isActive(progress.adminJob);
  const errorCode = adminJobError(progress);
  const jobError =
    errorCode === null
      ? null
      : dynamic(t).has(`admin.jobFailed.${errorCode}`)
        ? dynamic(t)(`admin.jobFailed.${errorCode}`)
        : t("admin.jobFailed.other", { code: errorCode });

  const submit = async (form: HTMLFormElement) => {
    const data = new FormData(form);
    setPending(true);
    setMessage(null);
    try {
      const result = await call("POST", "admin", {
        email: String(data.get("email") ?? ""),
        password: String(data.get("password") ?? ""),
        passwordConfirmation: String(data.get("passwordConfirmation") ?? ""),
      });
      if (result.status === 202) {
        setErrors({});
        form.reset();
        await refresh();
      } else if (result.status === 400) {
        setErrors(fieldErrors(result.body));
      } else {
        setMessage(t("failed"));
      }
    } catch {
      setMessage(t("unreachable"));
    } finally {
      setPending(false);
    }
  };

  const field = (name: "email" | "password" | "passwordConfirmation", type: string, label: string, autoComplete: string, hint?: string) => {
    const codes = errors[name] ?? [];
    const errorId = `${id}-${name}-error`;
    const hintId = hint ? `${id}-${name}-hint` : null;
    return (
      <label className="block text-small text-text-secondary">
        {label}
        <input
          name={name}
          type={type}
          autoComplete={autoComplete}
          spellCheck={false}
          required
          className={input}
          aria-invalid={codes.length > 0}
          aria-describedby={[hintId, codes.length > 0 ? errorId : null].filter(Boolean).join(" ") || undefined}
          data-testid={`setup-${name}`}
        />
        {hint ? (
          <span id={hintId ?? undefined} className="mt-1 block text-caption text-text-muted">
            {hint}
          </span>
        ) : null}
        {codes.length > 0 ? (
          <span id={errorId} className="mt-1 block text-caption text-state-danger">
            {codes.map((c) => (dynamic(t).has(`admin.errors.${c}`) ? dynamic(t)(`admin.errors.${c}`) : c)).join(" ")}
          </span>
        ) : null}
      </label>
    );
  };

  return (
    <section className={card} aria-labelledby="setup-admin" aria-busy={creating}>
      <StepHeading headingRef={headingRef}>
        <span id="setup-admin">{t("admin.title")}</span>
      </StepHeading>
      <p className="mt-3 text-body text-text-secondary">{t("admin.intro")}</p>
      {created ? (
        <p className="mt-5 text-small text-state-success" data-testid="setup-admin-created">
          {t("admin.created")}
        </p>
      ) : (
        <form
          className="mt-5 grid gap-4"
          noValidate
          onSubmit={(e) => {
            e.preventDefault();
            void submit(e.currentTarget);
          }}
        >
          {field("email", "email", t("admin.email"), "username")}
          {field("password", "password", t("admin.password"), "new-password", t("admin.passwordHint"))}
          {field("passwordConfirmation", "password", t("admin.confirmation"), "new-password")}
          <div className="flex flex-wrap items-center gap-3">
            <button type="submit" className={primary} disabled={pending || creating} data-testid="setup-admin-create">
              {creating ? t("admin.creating") : t("admin.create")}
            </button>
          </div>
        </form>
      )}
      <p role="status" className="mt-3 text-small text-state-danger" data-testid="setup-admin-message">
        {message ?? jobError}
      </p>
      <div className="mt-6 flex flex-wrap gap-3">
        <button type="button" className={secondary} onClick={onBack}>
          {t("back")}
        </button>
        <button type="button" className={primary} onClick={onNext} disabled={!created} data-testid="setup-admin-next">
          {t("next")}
        </button>
      </div>
    </section>
  );
}

/**
 * D-56: the Finish step shows the import visually, with the same rows as the Import step, in two groups: what has to be done before
 * setup can be finished (MusicBrainz, the administrator) and what goes on in the background afterwards (Wikimedia, Discogs, maintenance).
 */
export function FinishProgress({ progress, locale, samples }: { progress: SetupProgress; locale: string; samples: readonly Sample[] }) {
  const t = useTranslations("setup");
  const label = useJobLabel();
  const { needed, background } = finishGroups(progress.chain);
  const rows = (jobs: readonly SetupJob[]) =>
    jobs.map((job) => <JobRow key={job.id} job={job} label={label(job, true)} locale={locale} speed={speedOf(samples, job.id)} />);
  const adminDone = progress.adminCreated;
  return (
    <>
      <div className="mt-5" data-testid="finish-needed">
        <h3 className="text-small font-medium text-text-primary">{t("done.neededTitle")}</h3>
        <ol className="mt-3 space-y-3">
          {needed.length === 0 ? (
            <li className="rounded-card border border-glass-border p-3 text-small text-text-secondary">{t("import.none")}</li>
          ) : (
            rows(needed)
          )}
          <li
            className="flex flex-wrap items-baseline justify-between gap-2 rounded-card border border-glass-border p-3"
            data-testid="finish-admin"
            data-state={adminDone ? "done" : "todo"}
          >
            <span className="text-small text-text-primary">{t("done.adminRow")}</span>
            <span className={`text-caption ${adminDone ? "text-state-success" : "text-accent-starlight"}`}>
              {adminDone ? t("import.states.succeeded") : t("done.adminTodo")}
            </span>
          </li>
        </ol>
      </div>
      {background.length > 0 ? (
        <div className="mt-6" data-testid="finish-background">
          <h3 className="text-small font-medium text-text-primary">{t("done.backgroundTitle")}</h3>
          <p className="mt-1 text-small text-text-secondary">{t("done.backgroundText")}</p>
          <ol className="mt-3 space-y-3">{rows(background)}</ol>
        </div>
      ) : null}
    </>
  );
}

function Done({
  progress,
  locale,
  samples,
  headingRef,
  refresh,
  onBack,
  onFinished,
}: {
  progress: SetupProgress;
  locale: string;
  samples: readonly Sample[];
  headingRef: HeadingRef;
  refresh: () => Promise<void>;
  onBack: () => void;
  onFinished: () => void;
}) {
  const t = useTranslations("setup");
  const [message, setMessage] = useState<string | null>(null);
  const [pending, setPending] = useState(false);
  const background = pendingSources(progress.chain).length > 0;

  const finish = async () => {
    setPending(true);
    setMessage(null);
    try {
      const result = await call("POST", "finish", {});
      if (result.status === 204) onFinished();
      else if (result.status === 409) await refresh();
      else setMessage(t("failed"));
    } catch {
      setMessage(t("unreachable"));
    } finally {
      setPending(false);
    }
  };

  return (
    <section className={card} aria-labelledby="setup-done">
      <StepHeading headingRef={headingRef}>
        <span id="setup-done">{t("done.title")}</span>
      </StepHeading>
      <p className="mt-3 text-body text-text-secondary">{t("done.intro")}</p>
      <FinishProgress progress={progress} locale={locale} samples={samples} />
      {progress.missing.length > 0 ? (
        <div className="mt-5" data-testid="setup-missing">
          <h3 className="text-small font-medium text-text-primary">{t("done.missingTitle")}</h3>
          <ul className="mt-2 list-disc space-y-1 pl-5 text-small text-text-secondary">
            {progress.missing.map((m) => (
              <li key={m}>{dynamic(t).has(`done.missing.${m}`) ? dynamic(t)(`done.missing.${m}`) : m}</li>
            ))}
          </ul>
        </div>
      ) : (
        <p className="mt-5 text-small text-state-success" data-testid="setup-ready" data-background={background ? "true" : undefined}>
          {background ? t("done.readyBackground") : t("done.ready")}
        </p>
      )}
      <p role="status" className="mt-3 text-small text-state-danger">
        {message}
      </p>
      <div className="mt-6 flex flex-wrap gap-3">
        <button type="button" className={secondary} onClick={onBack}>
          {t("back")}
        </button>
        <button
          type="button"
          className={primary}
          onClick={() => void finish()}
          disabled={progress.missing.length > 0 || pending}
          data-testid="setup-finish"
          data-locale={locale}
        >
          {t("done.finish")}
        </button>
      </div>
    </section>
  );
}

/**
 * Setup is locked. D-56: when Wikimedia or Discogs are still imported, this says so once — what is still being added, that the app can
 * be used already, and where the progress is (this screen cannot show it any more: the setup endpoints are closed).
 */
export function Finished({
  locale,
  headingRef,
  background,
}: {
  locale: string;
  headingRef: HeadingRef;
  background: readonly AdditionSource[];
}) {
  const t = useTranslations("setup.done");
  const ta = useTranslations("additions");
  const format = useFormatter();
  useEffect(() => headingRef.current?.focus(), [headingRef]);
  return (
    <section className={card} aria-labelledby="setup-finished" data-testid="setup-finished">
      <StepHeading headingRef={headingRef}>
        <span id="setup-finished">{t("finished")}</span>
      </StepHeading>
      {background.length > 0 ? (
        <p className="mt-3 max-w-2xl text-body text-text-secondary" data-testid="setup-finished-background">
          {t("finishedBackground", { list: format.list(background.map((s) => ta(`what.${s}`))) })} {ta("usable")} {t("finishedProgress")}
        </p>
      ) : null}
      <div className="mt-6 flex flex-wrap gap-3">
        {/* Plain links: the sign-in route is a server redirect, and the map is a fresh page now that setup is locked. */}
        <a className={primary} href={`/api/auth/login?returnTo=${encodeURIComponent(`/${locale}/admin`)}`} data-testid="setup-sign-in">
          {t("signIn")}
        </a>
        <a className={secondary} href={`/${locale}`}>
          {t("explore")}
        </a>
      </div>
    </section>
  );
}
