"use client";

import { useTranslations } from "next-intl";
import { useId, useMemo, useState } from "react";
import { normalise } from "@/lib/help/search";

export interface GlossaryItem {
  id: string;
  term: string;
  letter: string;
  /** Term and definition as plain text, for the filter. */
  text: string;
  body: React.ReactNode;
}

const ALPHABET = [..."ABCDEFGHIJKLMNOPQRSTUVWXYZ", "#"];

/** The glossary list with a letter index and a filter box (kit rule 09). Without JavaScript every term is shown. */
export function GlossaryView({ items }: { items: GlossaryItem[] }) {
  const t = useTranslations("help.glossary");
  const id = useId();
  const [query, setQuery] = useState("");
  const words = useMemo(() => normalise(query).split(" ").filter(Boolean), [query]);
  const shown = useMemo(() => {
    const prepared = items.map((i) => ({ item: i, text: ` ${normalise(i.text)}` }));
    return prepared.filter((p) => words.every((w) => p.text.includes(` ${w}`) || p.text.includes(w))).map((p) => p.item);
  }, [items, words]);
  const letters = new Set(shown.map((i) => i.letter));
  const byLetter = ALPHABET.map((l) => ({ letter: l, items: shown.filter((i) => i.letter === l) })).filter((g) => g.items.length);

  return (
    <div className="mt-8" data-testid="glossary">
      <div className="help-no-print flex flex-col gap-4">
        <div>
          <label htmlFor={`${id}-filter`} className="eyebrow text-text-muted">
            {t("filter")}
          </label>
          <input
            id={`${id}-filter`}
            type="search"
            value={query}
            onChange={(e) => setQuery(e.target.value)}
            placeholder={t("filterPlaceholder")}
            aria-describedby={`${id}-count`}
            className="mt-2 w-full max-w-md rounded-pill border border-glass-border bg-sky-900 px-4 py-2 text-body text-text-primary placeholder:text-text-muted"
            data-testid="glossary-filter"
          />
          <p id={`${id}-count`} role="status" className="mt-2 text-small text-text-muted" data-testid="glossary-count">
            {shown.length ? t("shown", { shown: shown.length, total: items.length }) : t("none")}
          </p>
        </div>
        <nav aria-label={t("letters")}>
          <ul className="flex flex-wrap gap-1">
            {ALPHABET.map((l) => (
              <li key={l}>
                {letters.has(l) ? (
                  <a
                    href={`#letter-${l === "#" ? "other" : l}`}
                    className="grid size-8 place-items-center rounded-[8px] border border-glass-border text-small text-text-primary hover:border-accent-starlight"
                  >
                    {l}
                  </a>
                ) : (
                  <span aria-hidden="true" className="grid size-8 place-items-center text-small text-text-muted/50">
                    {l}
                  </span>
                )}
              </li>
            ))}
          </ul>
        </nav>
      </div>
      {byLetter.map((g) => (
        <section key={g.letter} aria-labelledby={`letter-${g.letter === "#" ? "other" : g.letter}`} className="mt-8">
          <h2
            id={`letter-${g.letter === "#" ? "other" : g.letter}`}
            className="help-anchor border-b border-glass-border pb-1 font-display text-[28px] text-text-primary"
          >
            {g.letter}
          </h2>
          <dl className="mt-3 flex flex-col gap-5">
            {g.items.map((i) => (
              <div key={i.id} id={i.id} className="help-anchor" data-testid="glossary-term">
                <dt className="text-body font-semibold text-text-primary">{i.term}</dt>
                <dd className="mt-1 text-body text-text-secondary">{i.body}</dd>
              </div>
            ))}
          </dl>
        </section>
      ))}
    </div>
  );
}
