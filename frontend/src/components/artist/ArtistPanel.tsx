"use client";

// Design screen 03 (D-47): the artist's side panel over the right of the sky, with tabs. Every tab's content is server-rendered (indexable,
// works before hydration as the first tab); switching keeps the choice in `?tab=` without a server round trip. WAI-ARIA tabs pattern:
// arrows/Home/End move between tabs, the panel follows. Between `md` and `lg` the panel is an ordinary block under the sky; on phones
// (design 07) it is a bottom sheet that shows only its tabs until a tab or the handle opens it.
import { useEffect, useId, useRef, useState, type ReactNode } from "react";
import { useTranslations } from "next-intl";
import { PANEL_TABS, PANEL_TOGGLED, type PanelTab } from "@/lib/panel";

export interface ArtistPanelProps {
  initial: PanelTab;
  header: ReactNode;
  tabs: Partial<Record<PanelTab, ReactNode>>;
}

export function ArtistPanel({ initial, header, tabs }: ArtistPanelProps) {
  const t = useTranslations("panel");
  const base = useId();
  const available = PANEL_TABS.filter((id) => tabs[id] !== undefined);
  const [active, setActive] = useState<PanelTab>(available.includes(initial) ? initial : (available[0] ?? "about"));
  const [open, setOpen] = useState(true);
  const [sheet, setSheet] = useState(false);
  const tabRefs = useRef(new Map<PanelTab, HTMLButtonElement>());

  useEffect(() => {
    window.dispatchEvent(new CustomEvent(PANEL_TOGGLED, { detail: { open } }));
  }, [open]);

  function choose(id: PanelTab, focus = false) {
    setActive(id);
    setSheet(true);
    const url = new URL(window.location.href);
    url.searchParams.set("tab", id);
    window.history.replaceState(window.history.state, "", url);
    if (focus) tabRefs.current.get(id)?.focus();
  }

  function onKeyDown(e: React.KeyboardEvent<HTMLDivElement>) {
    const i = available.indexOf(active);
    const next =
      e.key === "ArrowRight"
        ? available[(i + 1) % available.length]
        : e.key === "ArrowLeft"
          ? available[(i - 1 + available.length) % available.length]
          : e.key === "Home"
            ? available[0]
            : e.key === "End"
              ? available.at(-1)
              : undefined;
    if (!next) return;
    e.preventDefault();
    choose(next, true);
  }

  if (!open) {
    return (
      <button
        type="button"
        onClick={() => setOpen(true)}
        className="z-10 rounded-pill glass px-4 py-2 text-small text-text-primary hover:border-accent-starlight lg:absolute lg:right-6 lg:top-6"
        data-testid="panel-open"
      >
        {t("open")}
      </button>
    );
  }

  return (
    <aside
      aria-label={t("label")}
      className={`artist-panel relative z-10 flex flex-col overflow-hidden rounded-panel glass-strong md:max-lg:mx-6 md:max-lg:mt-6 lg:absolute lg:bottom-6 lg:right-6 lg:top-6 lg:w-[480px] max-md:fixed max-md:inset-x-0 max-md:bottom-0 max-md:z-30 max-md:rounded-b-none max-md:rounded-t-[28px] max-md:bg-sky-950/95 ${
        sheet ? "max-md:max-h-[85svh]" : ""
      }`}
      data-testid="artist-panel"
      data-tab={active}
      data-sheet={sheet ? "open" : "closed"}
      onKeyDown={(e) => {
        if (e.key === "Escape" && sheet) setSheet(false);
      }}
    >
      <button
        type="button"
        onClick={() => setSheet((v) => !v)}
        aria-expanded={sheet}
        aria-label={sheet ? t("sheetClose") : t("sheetOpen")}
        className="mx-auto mt-2 grid h-6 w-16 place-items-center md:hidden"
        data-testid="sheet-handle"
      >
        <span aria-hidden="true" className="h-1.5 w-10 rounded-full bg-text-muted/60" />
      </button>
      <div className={`relative px-6 pb-2 pt-5 ${sheet ? "" : "max-md:hidden"}`}>
        {header}
        <button
          type="button"
          onClick={() => setOpen(false)}
          aria-label={t("close")}
          title={t("close")}
          className="absolute right-4 top-4 hidden h-9 w-9 place-items-center rounded-full text-text-secondary hover:bg-glass-fill hover:text-text-primary lg:grid"
          data-testid="panel-close"
        >
          <svg aria-hidden="true" width="16" height="16" viewBox="0 0 16 16" fill="none" stroke="currentColor" strokeWidth="1.6">
            <path d="M3 3l10 10M13 3L3 13" />
          </svg>
        </button>
      </div>
      <div
        role="tablist"
        aria-label={t("tabs")}
        onKeyDown={onKeyDown}
        className="flex gap-1 overflow-x-auto border-b border-glass-border px-4"
      >
        {available.map((id) => (
          <button
            key={id}
            ref={(el) => {
              if (el) tabRefs.current.set(id, el);
              else tabRefs.current.delete(id);
            }}
            type="button"
            role="tab"
            id={`${base}-tab-${id}`}
            aria-selected={active === id}
            aria-controls={`${base}-panel-${id}`}
            tabIndex={active === id ? 0 : -1}
            onClick={() => choose(id)}
            className={`-mb-px whitespace-nowrap border-b-2 px-3 py-3 text-small transition-colors ${
              active === id ? "border-accent-starlight text-text-primary" : "border-transparent text-text-secondary hover:text-text-primary"
            }`}
            data-testid={`panel-tab-${id}`}
          >
            {t(`tab.${id}`)}
          </button>
        ))}
      </div>
      {available.map((id) => (
        <div
          key={id}
          role="tabpanel"
          id={`${base}-panel-${id}`}
          aria-labelledby={`${base}-tab-${id}`}
          hidden={active !== id}
          tabIndex={0}
          className={`panel-body flex min-h-0 flex-1 flex-col gap-6 overflow-y-auto px-6 py-5 focus-visible:outline-none ${sheet ? "" : "max-md:hidden"}`}
          data-testid={`panel-${id}`}
        >
          {tabs[id]}
        </div>
      ))}
    </aside>
  );
}
