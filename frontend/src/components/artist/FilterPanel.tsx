"use client";
// Neighbour filters (FR-021): relation type, genre family, country and era, all in the URL (FR-070) so a filtered view is shareable and
// server-rendered. Every change navigates at once; the options come from the API's facets (values that give a result), plus whatever is
// already chosen. Native checkboxes and selects in fieldsets: keyboard and screen-reader operable without extra code.
import { useMemo, useOptimistic, useTransition } from "react";
import { useLocale, useTranslations } from "next-intl";
import { useRouter } from "@/i18n/navigation";
import type { GenreFamily } from "@/lib/genre";
import { era } from "@/lib/filters";
import { localeTag } from "@/lib/format";
import {
  activeFilterCount,
  artistHref,
  MAX_COUNTRIES,
  MAX_YEAR,
  MIN_YEAR,
  RELATION_TYPES,
  type ArtistFilters,
  type Lens,
  type RelationType,
} from "@/state/url-state";

const DECADES = Array.from({ length: 13 }, (_, i) => 1900 + i * 10);
const MAX_COUNTRY_OPTIONS = 12;

export interface Facet {
  dimension: string;
  value: string;
  count: number;
}

export interface FilterPanelProps {
  mbid: string;
  lens: Lens;
  trail: string[];
  at: number | null;
  filters: ArtistFilters;
  /** The relation types the API applied (lens default or chosen). */
  appliedTypes: string[];
  facets: Facet[];
}

export function FilterPanel({ mbid, lens, trail, at, filters: fromUrl, appliedTypes, facets }: FilterPanelProps) {
  const t = useTranslations("filters");
  const tg = useTranslations("genre");
  const tt = useTranslations("relations.type");
  const locale = useLocale();
  const router = useRouter();
  const [pending, startTransition] = useTransition();
  const regions = useMemo(() => new Intl.DisplayNames([localeTag(locale)], { type: "region" }), [locale]);

  // The choice shows at once; the URL (and the server render) follows. React drops the optimistic value when the navigation settles.
  const [filters, setFilters] = useOptimistic(fromUrl);
  const go = (next: Partial<ArtistFilters>) =>
    startTransition(() => {
      const merged = { ...filters, ...next };
      setFilters(merged);
      router.replace(artistHref(mbid, { lens, trail, at, ...merged }), { scroll: false });
    });

  const toggle = <T extends string>(list: readonly T[] | null, value: T): T[] =>
    list?.includes(value) ? list.filter((v) => v !== value) : [...(list ?? []), value];

  const genres = withChosen(
    facets.filter((f) => f.dimension === "genre"),
    filters.genre,
  );
  const countries = withChosen(facets.filter((f) => f.dimension === "country").slice(0, MAX_COUNTRY_OPTIONS), filters.country);
  const applied = new Set<string>(filters.types ?? appliedTypes);
  const active = activeFilterCount(filters);

  return (
    <details className="rounded-card glass px-4 py-3" data-testid="filters" aria-busy={pending} open={active > 0 || undefined}>
      <summary className="cursor-pointer text-small text-text-secondary hover:text-text-primary">
        {active > 0 ? t("titleActive", { count: active }) : t("title")}
      </summary>
      <div className="mt-3 grid gap-4 md:grid-cols-2 xl:grid-cols-4">
        <fieldset>
          <legend className="eyebrow text-text-muted">{t("types")}</legend>
          <ul className="mt-2 flex flex-col gap-1 text-small">
            {RELATION_TYPES.map((type) => (
              <li key={type}>
                <label className="flex items-center gap-2 text-text-secondary">
                  <input
                    type="checkbox"
                    checked={applied.has(type)}
                    // The last type cannot be switched off: a neighbourhood needs at least one.
                    disabled={applied.size === 1 && applied.has(type)}
                    onChange={() => go({ types: toggle([...applied] as RelationType[], type) })}
                  />
                  {tt.has(type) ? tt(type) : type}
                </label>
              </li>
            ))}
          </ul>
        </fieldset>
        <fieldset>
          <legend className="eyebrow text-text-muted">{t("genre")}</legend>
          {genres.length === 0 ? <p className="mt-2 text-caption text-text-muted">{t("noOptions")}</p> : null}
          <ul className="mt-2 flex flex-col gap-1 text-small">
            {genres.map((f) => (
              <li key={f.value}>
                <label className="flex items-center gap-2 text-text-secondary">
                  <input
                    type="checkbox"
                    checked={filters.genre?.includes(f.value as GenreFamily) ?? false}
                    onChange={() => go({ genre: toggle(filters.genre, f.value as GenreFamily) })}
                  />
                  {tg.has(f.value as "rock") ? tg(f.value as "rock") : f.value}
                  <span className="text-caption text-text-muted tabular">{f.count}</span>
                </label>
              </li>
            ))}
          </ul>
        </fieldset>
        <fieldset>
          <legend className="eyebrow text-text-muted">{t("country")}</legend>
          {countries.length === 0 ? <p className="mt-2 text-caption text-text-muted">{t("noOptions")}</p> : null}
          <ul className="mt-2 flex flex-col gap-1 text-small">
            {countries.map((f) => {
              const checked = filters.country?.includes(f.value) ?? false;
              return (
                <li key={f.value}>
                  <label className="flex items-center gap-2 text-text-secondary">
                    <input
                      type="checkbox"
                      checked={checked}
                      disabled={!checked && (filters.country?.length ?? 0) >= MAX_COUNTRIES}
                      onChange={() => go({ country: toggle(filters.country, f.value) })}
                    />
                    {regions.of(f.value) ?? f.value}
                    <span className="text-caption text-text-muted tabular">{f.count}</span>
                  </label>
                </li>
              );
            })}
          </ul>
        </fieldset>
        <fieldset>
          <legend className="eyebrow text-text-muted">{t("era")}</legend>
          <p className="mt-1 text-caption text-text-muted">{t("eraHint")}</p>
          <div className="mt-2 flex flex-wrap items-center gap-2 text-small">
            <label className="sr-only" htmlFor="era-from">
              {t("eraFrom")}
            </label>
            <select
              id="era-from"
              className="rounded-chip border border-glass-border bg-sky-950 px-2 py-1 text-text-secondary"
              value={filters.era && filters.era.from !== MIN_YEAR ? filters.era.from : ""}
              onChange={(e) => go({ era: era(e.target.value === "" ? null : Number(e.target.value), filters.era?.to ?? null, "from") })}
            >
              <option value="">{t("anyStart")}</option>
              {DECADES.map((d) => (
                <option key={d} value={d}>
                  {t("decade", { decade: d })}
                </option>
              ))}
            </select>
            <span aria-hidden="true">–</span>
            <label className="sr-only" htmlFor="era-to">
              {t("eraTo")}
            </label>
            <select
              id="era-to"
              className="rounded-chip border border-glass-border bg-sky-950 px-2 py-1 text-text-secondary"
              value={filters.era && filters.era.to !== MAX_YEAR ? filters.era.to : ""}
              onChange={(e) => go({ era: era(filters.era?.from ?? null, e.target.value === "" ? null : Number(e.target.value), "to") })}
            >
              <option value="">{t("anyEnd")}</option>
              {DECADES.map((d) => (
                <option key={d} value={d + 9}>
                  {t("decade", { decade: d })}
                </option>
              ))}
            </select>
          </div>
        </fieldset>
      </div>
      {active > 0 ? (
        <button
          type="button"
          onClick={() => go({ types: null, genre: null, country: null, era: null })}
          className="mt-4 rounded-pill border border-glass-border px-3 py-1 text-caption text-text-secondary hover:text-text-primary"
        >
          {t("clear")}
        </button>
      ) : null}
    </details>
  );
}

/** Facet options plus the chosen values the facets no longer list (count 0), so a choice can always be undone. */
function withChosen(options: Facet[], chosen: readonly string[] | null): Facet[] {
  const missing = (chosen ?? []).filter((c) => !options.some((o) => o.value === c));
  return [...options, ...missing.map((value) => ({ dimension: "", value, count: 0 }))];
}
