"use client";
// Time panel (FR-030, FR-031; design 05, D-47): the year lives in the URL (?at=1984, FR-070), so a scrubbed state is shareable and the
// server renders it. Dragging updates the label at once and navigates after a short pause; arrow keys and Home/End work as on any native
// range input. "Play through time" steps one year at a time; the dots above the track mark years in which someone joins or leaves (the
// caption says who, in text). "All years" removes the year. Relations whose known dates exclude the year disappear; undated ones stay,
// marked (time-filter-v1). With a year chosen, the line-up strip (server-rendered) opens under the axis.
import { useEffect, useRef, useState, useTransition, type ReactNode } from "react";
import { useTranslations } from "next-intl";
import { useRouter } from "@/i18n/navigation";
import { nextPlayYear, type LineupEvent } from "@/lib/lineup";
import { artistHref, NO_FILTERS, type ArtistFilters, type Lens } from "@/state/url-state";

const SETTLE_MS = 250;
/** One year per step while playing; long enough for the server render and the sky to follow. */
const PLAY_STEP_MS = 1200;

export interface TimeSliderProps {
  mbid: string;
  lens: Lens;
  trail: string[];
  at: number | null;
  first: number;
  last: number;
  /** Shown next to the year, e.g. "Ian Gillan joins". */
  caption?: string | null;
  /** FR-021 filters, kept while scrubbing. */
  filters?: ArtistFilters;
  /** Years with line-up changes (groups only): the dots on the axis. */
  events?: LineupEvent[];
  /** The line-up strip, shown under the axis while a year is chosen. */
  lineup?: ReactNode;
}

export function TimeSlider({ mbid, lens, trail, at, first, last, caption, filters = NO_FILTERS, events = [], lineup }: TimeSliderProps) {
  const t = useTranslations("time");
  const router = useRouter();
  const [pending, startTransition] = useTransition();
  const [year, setYear] = useState(at ?? last);
  const [playing, setPlaying] = useState(false);
  const timer = useRef<ReturnType<typeof setTimeout> | null>(null);

  // The URL is the source of truth: follow it when it changes (back/forward, a shared link). Adjusted during render, not in an effect,
  // so the input never shows a stale year for a frame (and keeps focus: no remount).
  const [syncedAt, setSyncedAt] = useState(at);
  if (syncedAt !== at) {
    setSyncedAt(at);
    setYear(at ?? last);
  }
  useEffect(() => () => (timer.current ? clearTimeout(timer.current) : undefined), []);

  const go = (next: number | null) => {
    if (timer.current) clearTimeout(timer.current);
    if (next === at) return;
    startTransition(() => router.replace(artistHref(mbid, { lens, trail, ...filters, at: next }), { scroll: false }));
  };

  // Playing: once the previous year has rendered, wait a beat and take the next one; stop at the last year.
  useEffect(() => {
    if (!playing || pending) return;
    const id = setTimeout(() => {
      const next = nextPlayYear(at, first, last);
      if (next === null) {
        setPlaying(false);
        return;
      }
      setYear(next);
      startTransition(() => router.replace(artistHref(mbid, { lens, trail, ...filters, at: next }), { scroll: false }));
    }, PLAY_STEP_MS);
    return () => clearTimeout(id);
  }, [playing, pending, at, first, last, mbid, lens, trail, filters, router]);

  const onChange = (value: number) => {
    setPlaying(false);
    setYear(value);
    if (timer.current) clearTimeout(timer.current);
    timer.current = setTimeout(() => go(value), SETTLE_MS);
  };

  const pos = (y: number) => `${((y - first) / Math.max(1, last - first)) * 100}%`;
  const shown = at === null && year === last ? t("allYearsShort") : year;

  return (
    <div
      className="rounded-panel glass-strong bg-sky-950/85 px-5 py-4"
      data-testid="time-slider"
      data-at={at ?? ""}
      data-playing={playing}
      aria-busy={pending}
    >
      <div className="flex flex-wrap items-center gap-x-4 gap-y-2">
        <label htmlFor="time-slider-input" className="eyebrow text-text-muted">
          {t("label")}
        </label>
        <button
          type="button"
          onClick={() => setPlaying((p) => !p)}
          aria-pressed={playing}
          className="inline-flex items-center gap-2 rounded-pill bg-accent-starlight px-4 py-1.5 text-small font-semibold text-sky-950 hover:brightness-110"
          data-testid="time-play"
        >
          <svg aria-hidden="true" width="12" height="12" viewBox="0 0 12 12" fill="currentColor">
            {playing ? <path d="M2 1h3v10H2zM7 1h3v10H7z" /> : <path d="M2 1l9 5-9 5z" />}
          </svg>
          {playing ? t("pause") : t("play")}
        </button>
        <output
          htmlFor="time-slider-input"
          className="min-w-[4ch] font-display text-[40px] leading-none text-text-primary tabular"
          aria-live="polite"
        >
          {shown}
        </output>
        <p className="min-w-0 flex-1 text-small text-text-secondary" data-testid="time-caption">
          {caption ?? t("hint")}
        </p>
        <button
          type="button"
          onClick={() => {
            setPlaying(false);
            go(null);
          }}
          disabled={at === null}
          className="rounded-pill border border-glass-border px-3 py-1 text-caption text-text-secondary hover:text-text-primary disabled:opacity-40"
        >
          {t("allYears")}
        </button>
      </div>

      <div className="relative mt-3 pt-5">
        {events.length > 0 ? (
          // The dots repeat what the caption and the line-up table say; they are a pointer shortcut, out of the tab order.
          <div aria-hidden="true" className="absolute inset-x-[8px] top-0 h-4" data-testid="time-events">
            {events.map((e) => (
              <button
                key={e.year}
                type="button"
                tabIndex={-1}
                title={String(e.year)}
                onClick={() => {
                  setPlaying(false);
                  setYear(e.year);
                  go(e.year);
                }}
                style={{ left: pos(e.year) }}
                className={`absolute top-1 -translate-x-1/2 rounded-full ${e.year === at ? "h-3.5 w-3.5 -mt-0.5" : "h-2.5 w-2.5"} ${
                  e.joins > 0 && e.leaves > 0 ? "bg-accent-starlight" : e.joins > 0 ? "bg-[#6EE7B7]" : "bg-[#F27A93]"
                }`}
                data-year={e.year}
              />
            ))}
          </div>
        ) : null}
        <input
          id="time-slider-input"
          type="range"
          min={first}
          max={last}
          step={1}
          value={year}
          onChange={(e) => onChange(Number(e.target.value))}
          onPointerUp={() => go(year)}
          onKeyUp={(e) => {
            if (e.key.startsWith("Arrow") || e.key === "Home" || e.key === "End" || e.key.startsWith("Page")) go(year);
          }}
          aria-valuetext={at === null && year === last ? t("allYears") : String(year)}
          className="w-full accent-[var(--color-accent-starlight,#f5c56b)]"
        />
        <div className="flex justify-between text-caption text-text-muted tabular" aria-hidden="true">
          <span>{first}</span>
          <span>{last}</span>
        </div>
      </div>
      {at !== null && lineup ? <div className="mt-2 max-h-[200px] overflow-y-auto">{lineup}</div> : null}
    </div>
  );
}
