"use client";

/** Print the guide (or save it as PDF): the print stylesheet makes it one light column with a numbered contents (D-55, kit rule 09). */
export function PrintButton({ label }: { label: string }) {
  return (
    <button
      type="button"
      onClick={() => window.print()}
      className="help-no-print inline-flex min-h-11 items-center gap-2 rounded-pill border border-glass-border px-4 py-2 text-small text-text-primary hover:border-accent-starlight"
      data-testid="help-print"
    >
      <svg aria-hidden="true" width="16" height="16" viewBox="0 0 16 16" fill="none" stroke="currentColor" strokeWidth="1.4">
        <path d="M4 6V1.5h8V6M4 12H2.5A1 1 0 0 1 1.5 11V7a1 1 0 0 1 1-1h11a1 1 0 0 1 1 1v4a1 1 0 0 1-1 1H12M4 9.5h8v5H4z" />
      </svg>
      {label}
    </button>
  );
}
