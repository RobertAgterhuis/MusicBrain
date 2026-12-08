"use client";

// Artist typeahead (FR-001): ARIA 1.2 combobox with a listbox popup, debounced, cancellable, keyboard first
// (↑/↓ choose, Enter travels, Esc closes then clears). Calls the same-origin BFF route /api/search (CSP connect-src 'self').
import { useId, useMemo, useRef, useState, type ReactNode } from "react";
import { useLocale, useTranslations } from "next-intl";
import type { components } from "@sonstellation/api-client";
import { useRouter } from "@/i18n/navigation";
import { formatPeriodYears, localeTag } from "@/lib/format";
import { genreColour, genreFamily } from "@/lib/genre";
import { artistHref } from "@/state/url-state";

type Hit = components["schemas"]["SearchHitDto"];
type Status = "idle" | "loading" | "done" | "error";

const DEBOUNCE_MS = 180;

export interface SearchBoxProps {
  variant?: "hero" | "bar" | "picker";
  /** Where choosing a hit goes; default: the artist page. The path pickers (FR-050) put the hit into the path URL instead. */
  hrefFor?: (mbid: string) => string;
  /** Accessible name and placeholder; default: the site search wording. */
  label?: string;
  placeholder?: string;
  /** Text shown before the user types (e.g. the artist already picked). */
  initialText?: string;
  /** Instead of navigating: hand the chosen artist to the caller and show its name in the box (FR-093 link form). */
  onChoose?: (hit: { mbid: string; name: string }) => void;
  /** Shown inside the bar on the right (design 01: the landing's Surprise me button). */
  trailing?: ReactNode;
}

export function SearchBox({
  variant = "hero",
  hrefFor = artistHref,
  label,
  placeholder,
  initialText = "",
  onChoose,
  trailing,
}: SearchBoxProps) {
  const t = useTranslations("search");
  const tk = useTranslations("kind");
  const tg = useTranslations("genre");
  const tp = useTranslations("period");
  const locale = useLocale();
  const router = useRouter();
  const id = useId();
  const listId = `${id}-list`;
  const [text, setText] = useState(initialText);
  const [hits, setHits] = useState<Hit[]>([]);
  const [open, setOpen] = useState(false);
  const [active, setActive] = useState(-1);
  const [status, setStatus] = useState<Status>("idle");
  const timer = useRef<ReturnType<typeof setTimeout> | null>(null);
  const inflight = useRef<AbortController | null>(null);

  const regionNames = useMemo(() => new Intl.DisplayNames([localeTag(locale)], { type: "region" }), [locale]);
  const country = (code: string | null) => {
    if (!code) return null;
    try {
      return regionNames.of(code) ?? code;
    } catch {
      return code;
    }
  };

  function search(value: string) {
    if (timer.current) clearTimeout(timer.current);
    inflight.current?.abort();
    const q = value.trim();
    if (!q) {
      setHits([]);
      setOpen(false);
      setActive(-1);
      setStatus("idle");
      return;
    }
    setStatus("loading");
    timer.current = setTimeout(async () => {
      const ctrl = new AbortController();
      inflight.current = ctrl;
      try {
        const res = await fetch(`/api/search?${new URLSearchParams({ q, limit: "8" })}`, { signal: ctrl.signal });
        if (!res.ok) throw new Error(String(res.status));
        const body = (await res.json()) as components["schemas"]["SearchResponse"];
        setHits(body.hits);
        setActive(body.hits.length > 0 ? 0 : -1);
        setOpen(true);
        setStatus("done");
      } catch {
        if (!ctrl.signal.aborted) {
          setHits([]);
          setOpen(false);
          setStatus("error");
        }
      }
    }, DEBOUNCE_MS);
  }

  function choose(hit: Hit | undefined) {
    if (!hit) return;
    setOpen(false);
    if (onChoose) {
      setText(hit.name);
      onChoose({ mbid: hit.mbid.toLowerCase(), name: hit.name });
      return;
    }
    router.push(hrefFor(hit.mbid.toLowerCase()));
  }

  function onKeyDown(e: React.KeyboardEvent<HTMLInputElement>) {
    switch (e.key) {
      case "ArrowDown":
        e.preventDefault();
        if (!open && hits.length > 0) setOpen(true);
        setActive((a) => (hits.length === 0 ? -1 : (a + 1) % hits.length));
        break;
      case "ArrowUp":
        e.preventDefault();
        if (!open && hits.length > 0) setOpen(true);
        setActive((a) => (hits.length === 0 ? -1 : (a - 1 + hits.length) % hits.length));
        break;
      case "Enter":
        if (open && active >= 0) {
          e.preventDefault();
          choose(hits[active]);
        }
        break;
      case "Escape":
        e.preventDefault();
        if (open) setOpen(false);
        else {
          setText("");
          search("");
        }
        break;
    }
  }

  const expanded = open && hits.length > 0;
  const hero = variant === "hero";

  return (
    <div className={`relative w-full text-left ${hero ? "max-w-[640px]" : variant === "picker" ? "max-w-[320px]" : "max-w-[560px]"}`}>
      <label htmlFor={`${id}-input`} className="sr-only">
        {label ?? t("label")}
      </label>
      <div
        className={`flex items-center gap-3 rounded-pill border bg-sky-800/80 ${
          hero
            ? `h-16 border-accent-starlight/70 pl-6 shadow-[0_0_32px_rgba(245,198,107,0.18)] ${trailing ? "pr-2" : "pr-6"}`
            : "h-11 border-glass-border px-4"
        } focus-within:border-accent-starlight focus-within:shadow-[0_0_0_2px_var(--color-accent-starlight),0_0_16px_var(--color-accent-starlight-soft)]`}
      >
        <svg
          aria-hidden="true"
          width="18"
          height="18"
          viewBox="0 0 24 24"
          fill="none"
          stroke="currentColor"
          strokeWidth="2"
          className="shrink-0 text-text-secondary"
        >
          <circle cx="11" cy="11" r="7" />
          <path d="m20 20-3.5-3.5" />
        </svg>
        <input
          id={`${id}-input`}
          type="text"
          role="combobox"
          aria-autocomplete="list"
          aria-expanded={expanded}
          aria-controls={listId}
          aria-activedescendant={expanded && active >= 0 ? `${id}-opt-${active}` : undefined}
          aria-describedby={`${id}-hint`}
          autoComplete="off"
          spellCheck={false}
          maxLength={100}
          placeholder={placeholder ?? t("placeholder")}
          value={text}
          onChange={(e) => {
            setText(e.target.value);
            search(e.target.value);
          }}
          onKeyDown={onKeyDown}
          onFocus={() => hits.length > 0 && setOpen(true)}
          onBlur={() => setOpen(false)}
          className={`min-w-0 flex-1 bg-transparent text-text-primary placeholder:text-text-muted focus:shadow-none ${hero ? "text-lg" : "text-small"}`}
          style={{ outline: "none" }}
        />
        {status === "loading" ? (
          <span className="text-caption text-text-muted" aria-hidden="true">
            {t("loading")}
          </span>
        ) : null}
        {trailing}
      </div>
      <p id={`${id}-hint`} className="sr-only">
        {t("hint")}
      </p>
      <div role="status" aria-live="polite" className="sr-only">
        {status === "done" ? t("results", { count: hits.length }) : status === "error" ? t("error") : ""}
      </div>
      {status === "error" ? (
        <p className="mt-2 px-4 text-small text-state-danger" aria-hidden="true">
          {t("error")}
        </p>
      ) : null}
      <div
        className={`absolute left-0 right-0 z-30 mt-2 overflow-hidden rounded-panel border border-glass-border bg-sky-900/95 shadow-[0_8px_32px_rgba(0,0,0,0.45)] backdrop-blur ${
          expanded ? "" : "hidden"
        }`}
      >
        <ul id={listId} role="listbox" aria-label={label ?? t("label")} className="max-h-[420px] overflow-auto py-2">
          {hits.map((hit, i) => {
            const family = genreFamily(hit.genreFamily);
            const years = formatPeriodYears(hit.lifeSpan, { present: tp("present"), unknown: tp("unknown") });
            const meta = [tk.has(hit.kind as "person") ? tk(hit.kind as "person") : tk("other"), country(hit.country), years]
              .filter(Boolean)
              .join(" · ");
            return (
              <li
                key={hit.mbid}
                id={`${id}-opt-${i}`}
                role="option"
                aria-selected={i === active}
                onMouseDown={(e) => e.preventDefault()}
                onMouseEnter={() => setActive(i)}
                onClick={() => choose(hit)}
                className={`mx-2 flex cursor-pointer items-center gap-4 rounded-card px-4 py-3 ${i === active ? "bg-accent-starlight-soft" : ""}`}
              >
                <span
                  aria-hidden="true"
                  className="size-2.5 shrink-0 rounded-full"
                  style={{ background: genreColour(hit.genreFamily), boxShadow: `0 0 10px ${genreColour(hit.genreFamily)}` }}
                />
                <span className="min-w-0 flex-1">
                  <span className="block truncate font-medium text-text-primary">
                    {hit.name}
                    {hit.disambiguation ? <span className="font-normal text-text-secondary"> ({hit.disambiguation})</span> : null}
                  </span>
                  <span className="block text-small text-text-secondary tabular">{meta}</span>
                </span>
                {hit.genreFamily ? (
                  <span
                    className="shrink-0 rounded-chip border px-2 py-0.5 text-caption"
                    style={{ borderColor: `${genreColour(hit.genreFamily)}66`, color: genreColour(hit.genreFamily) }}
                  >
                    {tg(family)}
                  </span>
                ) : null}
              </li>
            );
          })}
        </ul>
        <div className="flex justify-between border-t border-glass-border px-6 py-2 text-caption text-text-muted" aria-hidden="true">
          <span>{t("hint")}</span>
          <span>{t("facts")}</span>
        </div>
      </div>
    </div>
  );
}
