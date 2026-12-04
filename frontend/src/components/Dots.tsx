import { confidenceDisplay } from "@/lib/format";

/** Confidence as a 5-dot meter (design system §6). Decorative: callers add the word for screen readers. */
export function Dots({ value }: { value: number }) {
  const { dots } = confidenceDisplay(value);
  return (
    <span aria-hidden="true" className="tracking-[0.15em] text-accent-starlight">
      {"●".repeat(dots)}
      <span className="text-text-muted">{"●".repeat(5 - dots)}</span>
    </span>
  );
}
