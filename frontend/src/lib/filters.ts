// FR-021: pure helpers of the filter panel (components/artist/FilterPanel.tsx).
import { MAX_YEAR, MIN_YEAR } from "@/state/url-state";

/**
 * An era from two optional ends: a missing end opens to the API's limit; both missing = no era. When the end just changed would cross the
 * other one, the other moves along to keep one decade (the changed end wins).
 */
export function era(from: number | null, to: number | null, changed: "from" | "to") {
  if (from === null && to === null) return null;
  const f = from ?? MIN_YEAR;
  const t = to ?? MAX_YEAR;
  if (f <= t) return { from: f, to: t };
  return changed === "from" ? { from: f, to: f + 9 } : { from: t - 9, to: t };
}
