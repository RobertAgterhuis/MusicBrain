// Locale-aware display formatting (D-06: number and date notation follow the UI language). Pure functions, no business logic.
import type { components } from "@sonstellation/api-client";

type Period = components["schemas"]["PeriodDto"];

/** BCP 47 tag per UI locale (ADR 0012): British English and Dutch (Netherlands). */
export function localeTag(locale: string): string {
  return locale === "nl" ? "nl-NL" : "en-GB";
}

/** A partial date from the API ("1979", "1979-06", "1979-06-21") in the locale's notation. */
export function formatPartialDate(locale: string, value: string | null | undefined): string | null {
  if (!value) return null;
  const m = /^(\d{4})(?:-(\d{2}))?(?:-(\d{2}))?$/.exec(value);
  if (!m) return value;
  const [, y, mo, d] = m;
  if (!mo) return y ?? value;
  const date = new Date(Date.UTC(Number(y), Number(mo) - 1, d ? Number(d) : 1));
  const options: Intl.DateTimeFormatOptions = d
    ? { year: "numeric", month: "short", day: "numeric", timeZone: "UTC" }
    : { year: "numeric", month: "short", timeZone: "UTC" };
  return new Intl.DateTimeFormat(localeTag(locale), options).format(date);
}

/** Only the year of a partial date (timelines and compact meta lines). */
export function yearOf(value: string | null | undefined): string | null {
  const m = value ? /^(\d{4})/.exec(value) : null;
  return m?.[1] ?? null;
}

export interface PeriodWords {
  present: string;
  unknown: string;
}

/** "1979 – present", "1987 – 1994", "– 1994"; empty when nothing is known. Years only, so it reads the same in both languages. */
export function formatPeriodYears(period: Period, words: PeriodWords): string {
  const begin = yearOf(period.begin);
  const end = yearOf(period.end);
  if (!begin && !end) return "";
  const left = begin ?? words.unknown;
  const right = end ?? (period.ended ? words.unknown : words.present);
  return `${left} – ${right}`;
}

/** Full-precision period for detail views (hover card), in the locale's date notation. */
export function formatPeriodDetail(locale: string, period: Period, words: PeriodWords): string {
  const begin = formatPartialDate(locale, period.begin);
  const end = formatPartialDate(locale, period.end);
  if (!begin && !end) return "";
  return `${begin ?? words.unknown} – ${end ?? (period.ended ? words.unknown : words.present)}`;
}

export function formatInteger(locale: string, value: number): string {
  return new Intl.NumberFormat(localeTag(locale), { maximumFractionDigits: 0 }).format(value);
}

/** The API sends some numbers as `number | string` (OpenAPI 3.1 from .NET); normalise them at the boundary. */
export function toNumber(value: number | string | null | undefined, fallback = 0): number {
  const n = typeof value === "number" ? value : typeof value === "string" ? Number(value) : NaN;
  return Number.isFinite(n) ? n : fallback;
}

export type ConfidenceLevel = "high" | "medium" | "low";

/** Confidence as a 5-dot meter and a word (design system §6). Display mapping only; the value comes from the API. */
export function confidenceDisplay(value: number | string): { dots: number; level: ConfidenceLevel } {
  const v = Math.min(1, Math.max(0, toNumber(value)));
  const dots = Math.max(1, Math.round(v * 5));
  const level: ConfidenceLevel = v >= 0.85 ? "high" : v >= 0.6 ? "medium" : "low";
  return { dots, level };
}

const SOURCE_NAMES: Record<string, string> = {
  musicbrainz: "MusicBrainz",
  wikidata: "Wikidata",
  wikipedia: "Wikipedia",
  listenbrainz: "ListenBrainz",
  discogs: "Discogs",
};

/** Proper names of the sources (not translated). `derived` and unknown values are returned as null so the caller can translate. */
export function sourceName(source: string): string | null {
  return SOURCE_NAMES[source.toLowerCase()] ?? null;
}

const LICENCES: Record<string, { label: string; url: string }> = {
  "CC0-1.0": { label: "CC0", url: "https://creativecommons.org/publicdomain/zero/1.0/" },
  "CC-BY-SA-4.0": { label: "CC BY-SA 4.0", url: "https://creativecommons.org/licenses/by-sa/4.0/" },
  "CC-BY-NC-SA-3.0": { label: "CC BY-NC-SA 3.0", url: "https://creativecommons.org/licenses/by-nc-sa/3.0/" },
};

/** Short label and deed URL of an SPDX licence id from the API; null for licences without a public deed. */
export function licence(id: string): { label: string; url: string } | null {
  return LICENCES[id] ?? null;
}
