import { getTranslations } from "next-intl/server";
import { Link } from "@/i18n/navigation";
import { artistHref, LENSES, NO_FILTERS, trailBefore, type ArtistFilters, type Lens } from "@/state/url-state";

/** Breadcrumbs (FR-015): the trail from the URL plus the current artist; each crumb travels back and cuts the trail there. */
export async function Breadcrumbs({ crumbs, current, lens }: { crumbs: { mbid: string; name: string }[]; current: string; lens: Lens }) {
  const t = await getTranslations("sky");
  if (crumbs.length === 0) return null;
  const trail = crumbs.map((c) => c.mbid);
  return (
    <nav aria-label={t("breadcrumbs")} className="pointer-events-auto">
      <ol className="flex flex-wrap items-center gap-2 text-small">
        {crumbs.map((c, i) => (
          <li key={c.mbid} className="flex items-center gap-2">
            <Link
              href={artistHref(c.mbid, { lens, trail: trailBefore(trail, i) })}
              className="rounded-pill glass px-3 py-1.5 text-text-primary hover:border-accent-starlight"
            >
              {c.name}
            </Link>
            <span aria-hidden="true" className="text-text-muted">
              ›
            </span>
          </li>
        ))}
        <li>
          <span aria-current="page" className="rounded-pill bg-accent-starlight px-3 py-1.5 font-medium text-sky-950">
            {current}
            <span className="sr-only"> ({t("current")})</span>
          </span>
        </li>
      </ol>
    </nav>
  );
}

/** Lens toggle (FR-070 URL state): links, so every lens is a shareable URL. Only the visual switch in Phase 1. */
export async function LensSwitch({
  mbid,
  lens,
  trail,
  at = null,
  filters = NO_FILTERS,
  layout = "bar",
}: {
  mbid: string;
  lens: Lens;
  trail: string[];
  at?: number | null;
  filters?: ArtistFilters;
  /** `menu`: stacked, 44 px targets, for the phone header's lens popover (design 07). */
  layout?: "bar" | "menu";
}) {
  const t = await getTranslations("lens");
  const menu = layout === "menu";
  return (
    <nav
      aria-label={t("label")}
      className={menu ? "flex flex-col gap-1" : "flex shrink-0 items-center rounded-pill border border-glass-border p-1 text-small"}
    >
      {LENSES.map((l) => (
        <Link
          key={l}
          // The year and the neighbour filters carry over; the relation types belong to a lens and are reset.
          href={artistHref(mbid, { lens: l, trail, at, ...filters, types: null })}
          aria-current={l === lens ? "page" : undefined}
          className={`${menu ? "flex min-h-11 items-center rounded-card px-3 text-body" : "rounded-pill px-4 py-1.5"} ${l === lens ? "bg-accent-starlight font-medium text-sky-950" : "text-text-secondary hover:text-text-primary"}`}
        >
          {t(l)}
        </Link>
      ))}
    </nav>
  );
}

/** Edge legend (FR-011): every style is also a shape, never colour alone (WCAG 1.4.1). */
export async function EdgeLegend() {
  const t = await getTranslations("relations.type");
  const items: { key: "member_of" | "side_project" | "collaboration" | "similar_to" | "influenced_by" | "credit"; svg: React.ReactNode }[] =
    [
      { key: "member_of", svg: <line x1="2" y1="6" x2="26" y2="6" stroke="currentColor" strokeWidth="1.6" /> },
      {
        key: "side_project",
        svg: <path d="M2 6h18M20 6l6-4M20 6l6 4" stroke="currentColor" strokeWidth="1.3" fill="none" />,
      },
      { key: "collaboration", svg: <line x1="2" y1="6" x2="26" y2="6" stroke="currentColor" strokeWidth="1.3" strokeDasharray="5 3" /> },
      {
        key: "similar_to",
        svg: <line x1="2" y1="6" x2="26" y2="6" stroke="#5CE1E6" strokeWidth="5" strokeOpacity="0.35" strokeLinecap="round" />,
      },
      { key: "influenced_by", svg: <path d="M26 6H4M4 6l5-3M4 6l5 3" stroke="currentColor" strokeWidth="1" fill="none" /> },
      { key: "credit", svg: <line x1="2" y1="6" x2="26" y2="6" stroke="currentColor" strokeWidth="0.7" strokeOpacity="0.6" /> },
    ];
  return (
    <ul className="pointer-events-auto grid grid-cols-2 gap-x-5 gap-y-1 rounded-card glass px-4 py-3 text-caption text-text-secondary">
      {items.map((i) => (
        <li key={i.key} className="flex items-center gap-2">
          <svg aria-hidden="true" width="28" height="12" viewBox="0 0 28 12" className="text-text-secondary">
            {i.svg}
          </svg>
          {t(i.key)}
        </li>
      ))}
    </ul>
  );
}
