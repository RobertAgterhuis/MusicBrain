"use client";
// Time slider (FR-030): the year lives in the URL (?at=1984, FR-070), so a scrubbed state is shareable and the server renders it. Dragging
// updates the label at once and navigates after a short pause; arrow keys and Home/End work as on any native range input. "All years"
// removes the year. Relations whose known dates exclude the year disappear; undated ones stay, marked (time-filter-v1).
import { useEffect, useRef, useState, useTransition } from "react";
import { useTranslations } from "next-intl";
import { useRouter } from "@/i18n/navigation";
import { artistHref, NO_FILTERS, type ArtistFilters, type Lens } from "@/state/url-state";

const SETTLE_MS = 250;

export interface TimeSliderProps {
  mbid: string;
  lens: Lens;
  trail: string[];
  at: number | null;
  first: number;
  last: number;
  /** Shown under the slider for the selected year, e.g. "1984 — Ian Gillan joins". */
  caption?: string | null;
  /** FR-021 filters, kept while scrubbing. */
  filters?: ArtistFilters;
}

export function TimeSlider({ mbid, lens, trail, at, first, last, caption, filters = NO_FILTERS }: TimeSliderProps) {
  const t = useTranslations("time");
  const router = useRouter();
  const [pending, startTransition] = useTransition();
  const [year, setYear] = useState(at ?? last);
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

  const onChange = (value: number) => {
    setYear(value);
    if (timer.current) clearTimeout(timer.current);
    timer.current = setTimeout(() => go(value), SETTLE_MS);
  };

  return (
    <div
      className="flex flex-wrap items-center gap-x-4 gap-y-2 rounded-card glass px-4 py-3"
      data-testid="time-slider"
      data-at={at ?? ""}
      aria-busy={pending}
    >
      <label htmlFor="time-slider-input" className="eyebrow text-text-muted">
        {t("label")}
      </label>
      <output
        htmlFor="time-slider-input"
        className="min-w-[4ch] font-display text-[28px] leading-none text-text-primary tabular"
        aria-live="polite"
      >
        {at === null && year === last ? t("allYearsShort") : year}
      </output>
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
        className="min-w-[180px] flex-1 accent-[var(--color-accent-starlight,#f5c56b)]"
      />
      <span className="text-caption text-text-muted tabular" aria-hidden="true">
        {first} – {last}
      </span>
      <button
        type="button"
        onClick={() => go(null)}
        disabled={at === null}
        className="rounded-pill border border-glass-border px-3 py-1 text-caption text-text-secondary hover:text-text-primary disabled:opacity-40"
      >
        {t("allYears")}
      </button>
      <p className="basis-full text-caption text-text-muted">{caption ?? t("hint")}</p>
    </div>
  );
}
