"use client";

import { useTranslations } from "next-intl";
import { useCallback, useEffect, useId, useMemo, useRef, useState } from "react";
import { useRouter } from "@/i18n/navigation";
import { focusHelpHeading } from "@/lib/help/focus";
import { MAX_QUERY_LENGTH, prepare, search, type SearchEntry, type SearchHit } from "@/lib/help/search";

type IndexState = { state: "idle" } | { state: "loading" } | { state: "ready"; index: ReturnType<typeof prepare> } | { state: "error" };

/**
 * Search all guides (D-55, kit rule 09): an ARIA 1.2 combobox over the static per-locale index (`/{locale}/help/search-index`, fetched on
 * first use). ↑↓ choose, Enter opens the guide at the topic, Esc closes. Results: guide pill, Topic › Subtopic, snippet.
 */
export function HelpSearch({ locale }: { locale: string }) {
  const t = useTranslations("help.search");
  const router = useRouter();
  const id = useId();
  const [query, setQuery] = useState("");
  const [open, setOpen] = useState(false);
  const [active, setActive] = useState(0);
  const [index, setIndex] = useState<IndexState>({ state: "idle" });
  const box = useRef<HTMLDivElement>(null);

  const load = useCallback(() => {
    if (index.state !== "idle") return;
    setIndex({ state: "loading" });
    fetch(`/${locale}/help/search-index`)
      .then((r) => (r.ok ? (r.json() as Promise<SearchEntry[]>) : Promise.reject(new Error(String(r.status)))))
      .then((entries) => setIndex({ state: "ready", index: prepare(entries) }))
      .catch(() => setIndex({ state: "error" }));
  }, [index.state, locale]);

  const hits: SearchHit[] = useMemo(() => (index.state === "ready" ? search(index.index, query) : []), [index, query]);

  useEffect(() => {
    const onPointer = (e: PointerEvent) => {
      if (box.current && !box.current.contains(e.target as Node)) setOpen(false);
    };
    document.addEventListener("pointerdown", onPointer);
    return () => document.removeEventListener("pointerdown", onPointer);
  }, []);

  const go = (hit: SearchHit) => {
    setOpen(false);
    router.push(`/help/${hit.entry.guide}#${hit.entry.anchor}`);
    // Land on the topic, not stay in the search box: focus its heading once the guide is on screen.
    void focusHelpHeading(() => document, hit.entry.guide, hit.entry.anchor);
  };

  const showList = open && query.trim().length > 0;
  const listId = `${id}-results`;
  const optionId = (i: number) => `${id}-option-${i}`;

  return (
    <div ref={box} className="relative" data-testid="help-search">
      <label htmlFor={`${id}-input`} className="eyebrow text-text-muted">
        {t("label")}
      </label>
      <input
        id={`${id}-input`}
        type="search"
        role="combobox"
        aria-expanded={showList}
        aria-controls={listId}
        aria-autocomplete="list"
        aria-activedescendant={showList && hits.length ? optionId(active) : undefined}
        aria-describedby={`${id}-hint`}
        autoComplete="off"
        maxLength={MAX_QUERY_LENGTH}
        value={query}
        placeholder={t("placeholder")}
        onFocus={load}
        onChange={(e) => {
          load();
          setQuery(e.target.value);
          setActive(0);
          setOpen(true);
        }}
        onKeyDown={(e) => {
          if (e.key === "ArrowDown" && hits.length) {
            e.preventDefault();
            setOpen(true);
            setActive((a) => (a + 1) % hits.length);
          } else if (e.key === "ArrowUp" && hits.length) {
            e.preventDefault();
            setActive((a) => (a - 1 + hits.length) % hits.length);
          } else if (e.key === "Enter" && showList && hits[active]) {
            e.preventDefault();
            go(hits[active]!);
          } else if (e.key === "Escape") {
            if (showList) e.preventDefault();
            setOpen(false);
          }
        }}
        className="mt-2 w-full rounded-pill border border-glass-border bg-sky-900 px-4 py-2 text-body text-text-primary placeholder:text-text-muted"
        data-testid="help-search-input"
      />
      <p id={`${id}-hint`} className="sr-only">
        {t("hint")}
      </p>
      <p role="status" className="sr-only">
        {showList
          ? index.state === "ready"
            ? t("results", { count: hits.length })
            : index.state === "error"
              ? t("error")
              : t("loading")
          : ""}
      </p>
      <ul
        id={listId}
        role="listbox"
        aria-label={t("label")}
        hidden={!showList}
        className="absolute inset-x-0 top-full z-30 mt-2 max-h-[60vh] overflow-y-auto rounded-card glass-strong p-1"
        data-testid="help-search-results"
      >
        {index.state === "ready" && hits.length === 0 ? (
          <li role="option" aria-selected="false" aria-disabled="true" className="px-3 py-2 text-small text-text-muted">
            {t("results", { count: 0 })}
          </li>
        ) : null}
        {index.state === "loading" ? (
          <li role="option" aria-selected="false" aria-disabled="true" className="px-3 py-2 text-small text-text-muted">
            {t("loading")}
          </li>
        ) : null}
        {index.state === "error" ? (
          <li role="option" aria-selected="false" aria-disabled="true" className="px-3 py-2 text-small text-text-muted">
            {t("error")}
          </li>
        ) : null}
        {hits.map((hit, i) => (
          <li
            key={`${hit.entry.guide}#${hit.entry.anchor}`}
            id={optionId(i)}
            role="option"
            aria-selected={i === active}
            onPointerDown={(e) => e.preventDefault()}
            onClick={() => go(hit)}
            onPointerMove={() => setActive(i)}
            className={`cursor-pointer rounded-[10px] px-3 py-2 ${i === active ? "bg-sky-700" : ""}`}
            data-testid="help-search-hit"
          >
            <span className="mr-2 inline-block rounded-pill border border-glass-border px-2 py-0.5 text-caption text-text-secondary">
              {hit.entry.guideTitle}
            </span>
            <span className="text-small font-semibold text-text-primary">
              {hit.entry.topic}
              {hit.entry.subtopic ? ` › ${hit.entry.subtopic}` : ""}
            </span>
            {hit.snippet ? <span className="mt-0.5 block text-caption text-text-secondary">{hit.snippet}</span> : null}
          </li>
        ))}
      </ul>
    </div>
  );
}
