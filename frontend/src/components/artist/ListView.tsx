"use client";
// Design 06 (D-47, FR-100, FR-070): the list view as a modal dialog over the dimmed sky — "you are at" card with a mini map, SHOW chips
// and the key legend on the left, the connections table on the right. Opened by the header's List view button or the L key, kept in the
// URL as `?view=list` (shareable; a shared URL opens it at once), closed by Esc, L or "Back to the sky", after which focus returns to the
// trigger. The native <dialog> in modal mode makes the page behind it inert and keeps focus inside. Without JavaScript the same table
// stays in the page flow at #connections, and a `?view=list` URL renders the dialog open with links to travel or go back.
import { useCallback, useEffect, useId, useRef, useState } from "react";
import { useTranslations } from "next-intl";
import { PERSONAL_LINKS_CHANGED } from "@/components/marks/PersonalLinks";
import { ConnectionsTable, GroupIcon, type ConnectionsModel, type PersonalGroupModel } from "@/components/artist/ConnectionsTable";
import {
  LIST_VIEW_OPEN,
  miniMapPoints,
  shownGroups,
  toggleGroup,
  togglesListView,
  withListView,
  type ListViewOpenDetail,
} from "@/lib/list-view";
import { Link } from "@/i18n/navigation";
import { useAccount } from "@/lib/use-account";
import { artistHref, trailAfterTravel, type Lens } from "@/state/url-state";

type Listed = { id: string; other: { mbid: string; name: string }; label: string };

const MAP_SIZE = 200;
const PERSONAL_KEY = "personal";
const AURORA = "var(--color-personal-aurora)";

export interface ListViewProps {
  mbid: string;
  name: string;
  /** "Group · Springfield, Missouri, US". */
  kindLine: string;
  genre: { label: string; colour: string };
  lens: Lens;
  lensLabel: string;
  trail: string[];
  /** The time-slider year, or null for all years. */
  year: number | null;
  model: ConnectionsModel;
  /** Rendered open on the server (`?view=list`). */
  initialOpen: boolean;
  /** The page without `view` (the no-JavaScript way back to the sky). */
  closeHref: string;
}

export function ListView(props: ListViewProps) {
  const { mbid, initialOpen } = props;
  const t = useTranslations("listView");
  const ids = useId();
  const dialog = useRef<HTMLDialogElement>(null);
  const returnFocus = useRef<HTMLElement | null>(null);
  const [open, setOpen] = useState(initialOpen);
  // Server-rendered state of the `open` attribute; never changed afterwards, so React leaves the attribute to showModal()/close().
  const [ssrOpen] = useState(initialOpen);

  const show = useCallback((from: HTMLElement | null) => {
    returnFocus.current = from;
    setOpen(true);
    window.history.replaceState(window.history.state, "", window.location.pathname + withListView(window.location.search, true));
  }, []);

  const hide = useCallback(() => {
    dialog.current?.close();
    setOpen(false);
    window.history.replaceState(window.history.state, "", window.location.pathname + withListView(window.location.search, false));
    // Back to the trigger; opened from a shared URL there was none, so the visible List view button takes it.
    const target =
      returnFocus.current && returnFocus.current.isConnected && returnFocus.current.offsetParent !== null
        ? returnFocus.current
        : Array.from(document.querySelectorAll<HTMLElement>("[data-list-view-trigger]")).find((el) => el.offsetParent !== null);
    returnFocus.current = null;
    target?.focus();
  }, []);

  // Modal from the first paint after hydration (a server-rendered `open` dialog is not modal), then focus the first row.
  useEffect(() => {
    const d = dialog.current;
    if (!d || !open) return;
    if (!d.matches(":modal")) {
      if (d.open) d.close();
      d.showModal();
    }
    const first = d.querySelector<HTMLElement>("a[data-row-link]") ?? d.querySelector<HTMLElement>("[data-list-view-close]");
    first?.focus();
  }, [open]);

  useEffect(() => {
    const onOpen = (e: Event) => show((e as CustomEvent<ListViewOpenDetail>).detail?.returnFocus ?? null);
    const onKey = (e: KeyboardEvent) => {
      const { key, ctrlKey, metaKey, altKey, repeat } = e;
      if (e.defaultPrevented || !togglesListView({ key, ctrlKey, metaKey, altKey, repeat, target: e.target as HTMLElement | null })) return;
      e.preventDefault();
      if (dialog.current?.open) hide();
      else {
        // An open header popover (<details>) would stay open behind the modal.
        document.querySelectorAll("details[open]").forEach((d) => d.removeAttribute("open"));
        show(document.activeElement instanceof HTMLElement ? document.activeElement : null);
      }
    };
    window.addEventListener(LIST_VIEW_OPEN, onOpen);
    window.addEventListener("keydown", onKey);
    return () => {
      window.removeEventListener(LIST_VIEW_OPEN, onOpen);
      window.removeEventListener("keydown", onKey);
    };
  }, [show, hide]);

  return (
    <dialog
      ref={dialog}
      open={ssrOpen}
      aria-modal="true"
      aria-labelledby={`${ids}-label`}
      onCancel={(e) => {
        e.preventDefault();
        hide();
      }}
      // The browser may close a modal without a cancelable cancel event (close watchers); keep state, URL and focus in step.
      // Ignored while the dialog is open again: the hydration effect closes and re-opens it modally, and that close event arrives later.
      onClose={() => {
        if (open && !dialog.current?.open) hide();
      }}
      className="list-view fixed inset-0 z-50 m-0 h-dvh max-h-none w-full max-w-none overflow-y-auto border-0 bg-sky-950/70 p-0 text-text-primary backdrop-blur-[3px]"
      data-testid="list-view"
      data-open={open ? "true" : "false"}
    >
      <span id={`${ids}-label`} className="sr-only">
        {t("dialog", { name: props.name })}
      </span>
      {open ? <ListViewBody {...props} mbid={mbid} onClose={hide} /> : null}
    </dialog>
  );
}

function ListViewBody({
  mbid,
  name,
  kindLine,
  genre,
  lens,
  lensLabel,
  trail,
  year,
  model,
  closeHref,
  onClose,
}: ListViewProps & { onClose: () => void }) {
  const t = useTranslations("listView");
  const tr = useTranslations("relations");
  const account = useAccount();
  const signedIn = account?.signedIn === true;
  const [links, setLinks] = useState<Listed[]>([]);
  const allKeys = [...model.groups.map((g) => g.key), PERSONAL_KEY];
  const [shown, setShown] = useState<string[]>(allKeys);
  const [focused, setFocused] = useState<string | null>(null);

  useEffect(() => {
    if (!signedIn) return;
    let live = true;
    const load = () =>
      fetch(`/api/me/links?artist=${mbid}`, { cache: "no-store" })
        .then((r) => (r.ok ? (r.json() as Promise<Listed[]>) : []))
        .then((list) => {
          if (live) setLinks(list);
        })
        .catch(() => undefined);
    void load();
    window.addEventListener(PERSONAL_LINKS_CHANGED, load);
    return () => {
      live = false;
      window.removeEventListener(PERSONAL_LINKS_CHANGED, load);
    };
  }, [signedIn, mbid]);

  const known = new Map(model.groups.flatMap((g) => g.rows.map((r) => [r.mbid, r] as const)));
  const personal: PersonalGroupModel | null =
    signedIn && links.length > 0
      ? {
          label: t("yourLinks"),
          note: t("onlyYou"),
          source: t("onlyYouSource"),
          yours: t("yours"),
          rows: links.map((l) => {
            const other = l.other.mbid.toLowerCase();
            const row = known.get(other);
            return {
              id: l.id,
              mbid: other,
              name: l.other.name,
              kind: row?.kind ?? null,
              label: l.label,
              href: artistHref(other, { lens, trail: trailAfterTravel(trail, mbid, other) }),
              colour: row?.colour ?? AURORA,
            };
          }),
        }
      : null;

  const chips = [
    ...model.groups.map((g) => ({ key: g.key, type: g.type, label: g.label, count: g.rows.length })),
    ...(personal ? [{ key: PERSONAL_KEY, type: "personal", label: personal.label, count: personal.rows.length }] : []),
  ];
  const chipKeys = chips.map((c) => c.key);
  // Only chips that exist count; a choice that names none of them (the links went away) shows everything again.
  const effective = shownGroups(chips, shown).map((c) => c.key);
  const groups = model.groups.filter((g) => effective.includes(g.key));
  const showPersonal = personal && effective.includes(PERSONAL_KEY) ? personal : null;
  const shownRows = groups.reduce((n, g) => n + g.rows.length, 0);

  const points = miniMapPoints(
    [
      ...model.groups.flatMap((g) => g.rows.map((r) => ({ mbid: r.mbid, type: g.type, colour: r.colour }))),
      ...(personal?.rows.map((r) => ({ mbid: r.mbid, type: "personal", colour: AURORA })) ?? []),
    ],
    MAP_SIZE,
  );
  const highlight = focused ? points.find((p) => p.mbid === focused) : undefined;
  const focusedName = focused ? (known.get(focused)?.name ?? personal?.rows.find((r) => r.mbid === focused)?.name) : undefined;

  return (
    <div className="mx-auto grid min-h-full max-w-[1640px] gap-5 p-4 md:p-8 lg:grid-cols-[340px_minmax(0,1fr)] lg:px-[100px] lg:py-20">
      <section
        aria-label={t("eyebrow")}
        className="flex flex-col rounded-panel glass-strong p-6 lg:max-h-[calc(100dvh-160px)]"
        data-testid="list-view-here"
      >
        <p className="eyebrow text-text-secondary">{t("eyebrow")}</p>
        <p className="mt-2 font-display text-[44px] leading-[1.02]">{name}</p>
        <p className="mt-2 text-small text-text-secondary">{kindLine}</p>
        <p className="text-small text-text-secondary">
          <span style={{ color: genre.colour }}>{genre.label}</span> ·{" "}
          {t.rich("lensLine", { lens: lensLabel, b: (chunks) => <span className="font-medium text-text-primary">{chunks}</span> })}
        </p>

        <figure className="mt-5 max-md:hidden" data-testid="list-view-minimap">
          <div className="relative overflow-hidden rounded-card border border-glass-border bg-[radial-gradient(ellipse_at_50%_45%,rgb(60_44_110/0.55),rgb(9_10_24/0.95)_70%)]">
            <svg aria-hidden="true" viewBox={`0 0 ${MAP_SIZE} ${MAP_SIZE}`} className="mx-auto block h-[190px] w-full">
              <defs>
                <radialGradient id="lv-sun">
                  <stop offset="0" stopColor="#FFE2B8" />
                  <stop offset="0.25" stopColor={genre.colour} stopOpacity="0.9" />
                  <stop offset="1" stopColor={genre.colour} stopOpacity="0" />
                </radialGradient>
              </defs>
              {points.map((p) => (
                <line
                  key={`l-${p.mbid}`}
                  x1={MAP_SIZE / 2}
                  y1={MAP_SIZE / 2}
                  x2={p.x}
                  y2={p.y}
                  stroke={p.mbid === focused ? "var(--color-accent-starlight)" : p.colour}
                  strokeOpacity={p.mbid === focused ? 0.9 : 0.25}
                  strokeWidth={p.mbid === focused ? 1.4 : 0.7}
                />
              ))}
              <circle cx={MAP_SIZE / 2} cy={MAP_SIZE / 2} r="26" fill="url(#lv-sun)" />
              {points.map((p) => (
                <g key={p.mbid}>
                  <circle cx={p.x} cy={p.y} r="7" fill={p.colour} fillOpacity="0.18" />
                  <circle cx={p.x} cy={p.y} r={p.mbid === focused ? 4 : 3.2} fill={p.colour} />
                </g>
              ))}
              {highlight ? (
                <>
                  <circle cx={highlight.x} cy={highlight.y} r="8" fill="none" stroke="var(--color-accent-starlight)" strokeWidth="1.3" />
                  <text
                    x={highlight.x + (highlight.x > MAP_SIZE * 0.6 ? -12 : 12)}
                    y={highlight.y + 4}
                    textAnchor={highlight.x > MAP_SIZE * 0.6 ? "end" : "start"}
                    fontSize="10"
                    fill="var(--color-text-primary)"
                  >
                    {focusedName}
                  </text>
                </>
              ) : null}
            </svg>
            <figcaption className="px-3 pb-2 text-caption text-text-muted">{t("miniMap")}</figcaption>
          </div>
        </figure>

        <p id="list-view-show" className="eyebrow mt-6 text-text-secondary">
          {t("show")}
        </p>
        <div role="group" aria-labelledby="list-view-show" className="mt-3 flex flex-wrap gap-2" data-testid="list-view-chips">
          {chips.map((c) => {
            const on = effective.includes(c.key);
            const isPersonal = c.key === PERSONAL_KEY;
            return (
              <button
                key={c.key}
                type="button"
                aria-pressed={on}
                onClick={() => setShown(toggleGroup(effective, c.key, chipKeys))}
                className={`inline-flex min-h-8 items-center gap-1.5 rounded-pill border px-3 py-1 text-small transition-colors ${
                  isPersonal
                    ? on
                      ? "border-personal-aurora/70 bg-personal-aurora/10 text-personal-aurora"
                      : "border-glass-border text-text-muted"
                    : on
                      ? "border-accent-starlight/60 bg-accent-starlight/10 text-accent-starlight"
                      : "border-glass-border text-text-muted"
                }`}
                data-chip={c.key}
              >
                <GroupIcon type={c.type} />
                {c.label}
                <span aria-hidden="true" className="tabular opacity-80">
                  {c.count}
                </span>
                <span className="sr-only"> {t("chipCount", { count: c.count })}</span>
              </button>
            );
          })}
        </div>

        <dl className="mt-auto hidden gap-y-2 pt-8 text-caption text-text-muted md:grid" aria-label={t("keysLegend")}>
          <div className="flex flex-wrap items-center gap-1.5">
            <dt className="flex items-center gap-1.5">
              <kbd className="list-view-kbd">↑</kbd>
              <kbd className="list-view-kbd">↓</kbd>
            </dt>
            <dd>{t("keysMove")} ·</dd>
            <dt className="flex items-center gap-1.5">
              <kbd className="list-view-kbd">Home</kbd>
              <kbd className="list-view-kbd">End</kbd>
            </dt>
          </div>
          <div className="flex items-center gap-1.5">
            <dt>
              <kbd className="list-view-kbd">Enter</kbd>
            </dt>
            <dd>{t("keysTravel")}</dd>
          </div>
          <div className="flex items-center gap-1.5">
            <dt className="flex items-center gap-1.5">
              <kbd className="list-view-kbd">L</kbd> {t("keysOr")} <kbd className="list-view-kbd">Esc</kbd>
            </dt>
            <dd>{t("keysBack")}</dd>
          </div>
        </dl>
      </section>

      <section
        aria-labelledby="list-view-title"
        className="flex min-w-0 flex-col rounded-panel glass-strong lg:max-h-[calc(100dvh-160px)]"
        data-testid="list-view-connections"
      >
        <div className="flex flex-wrap items-start justify-between gap-4 border-b border-glass-border px-6 pb-5 pt-6 md:px-7">
          <div>
            <h2 id="list-view-title" className="font-display text-[34px] leading-tight">
              {tr("title")}
            </h2>
            <p className="mt-1 text-small text-text-secondary tabular" data-testid="list-view-count">
              {t("subtitle", {
                shown: shownRows,
                total: model.rowCount,
                years: year === null ? t("allYears") : t("inYear", { year: String(year) }),
              })}
            </p>
          </div>
          <Link
            href={closeHref}
            prefetch={false}
            onClick={(e) => {
              if (e.metaKey || e.ctrlKey || e.shiftKey || e.button !== 0) return;
              e.preventDefault();
              onClose();
            }}
            className="inline-flex min-h-11 items-center gap-2 rounded-pill glass px-4 py-2 text-small text-text-primary hover:border-accent-starlight"
            data-list-view-close=""
            data-testid="list-view-close"
          >
            <svg
              aria-hidden="true"
              width="14"
              height="14"
              viewBox="0 0 16 16"
              fill="none"
              stroke="var(--color-accent-starlight)"
              strokeWidth="1.4"
            >
              <path d="M8 1.5l1.6 4.1 4.4.3-3.4 2.8 1.1 4.3L8 10.6 4.3 13l1.1-4.3L2 5.9l4.4-.3z" />
            </svg>
            {t("back")}
            <kbd aria-hidden="true" className="list-view-kbd">
              L
            </kbd>
          </Link>
        </div>
        <div
          className="min-h-0 flex-1 overflow-auto px-3 pb-6 md:px-4"
          onFocus={(e) => {
            const row = (e.target as HTMLElement).closest<HTMLElement>("[data-mbid]");
            if (row?.dataset.mbid) setFocused(row.dataset.mbid);
          }}
        >
          {groups.length === 0 && !showPersonal ? (
            <p className="px-3 pt-6 text-body text-text-secondary">{t("empty")}</p>
          ) : (
            <ConnectionsTable model={model} variant="overlay" groups={groups} personal={showPersonal} />
          )}
        </div>
      </section>
    </div>
  );
}
