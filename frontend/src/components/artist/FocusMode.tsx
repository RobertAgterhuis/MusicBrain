"use client";

// Mobile focus mode (FR-101): one hop at a time. The visitor steps through the centre's neighbours with a swipe, the arrow buttons or the
// arrow keys, and travels with the primary action. Everything shown is prepared on the server (names, labels, hrefs), so this component is
// presentational and deterministic. Motion is a short slide that prefers-reduced-motion removes (FR-102).
import { useEffect, useId, useRef, useState } from "react";
import { useTranslations } from "next-intl";
import { Link } from "@/i18n/navigation";
import { SKY_FOCUS } from "@/lib/panel";

export interface FocusItem {
  mbid: string;
  name: string;
  /** Relation group label, e.g. "Members". */
  label: string;
  /** Period text or empty. */
  period: string;
  colour: string;
  href: string;
}

const SWIPE_PX = 48;

export function FocusMode({ items, centreName }: { items: FocusItem[]; centreName: string }) {
  const t = useTranslations("focus");
  const titleId = useId();
  const [index, setIndex] = useState(0);
  const start = useRef<{ x: number; y: number } | null>(null);
  const count = items.length;
  const item = items[index];
  const go = (delta: number) => setIndex((i) => (count === 0 ? 0 : (i + delta + count) % count));
  const shownId = items[index]?.mbid.toLowerCase() ?? null;
  // Design 07: the sky above rings the artist on the card.
  useEffect(() => {
    window.dispatchEvent(new CustomEvent(SKY_FOCUS, { detail: { id: shownId } }));
  }, [shownId]);

  if (!item) return <p className="text-body text-text-secondary">{t("empty")}</p>;

  return (
    <section
      aria-labelledby={titleId}
      aria-roledescription={t("roledescription")}
      className="flex flex-col gap-4"
      onKeyDown={(e) => {
        if (e.key === "ArrowRight") {
          e.preventDefault();
          go(1);
        } else if (e.key === "ArrowLeft") {
          e.preventDefault();
          go(-1);
        }
      }}
    >
      <h2 id={titleId} className="sr-only">
        {t("title", { artist: centreName })}
      </h2>
      <div
        className="touch-pan-y select-none rounded-panel glass p-5"
        onPointerDown={(e) => {
          start.current = { x: e.clientX, y: e.clientY };
        }}
        onPointerUp={(e) => {
          const s = start.current;
          start.current = null;
          if (!s) return;
          const dx = e.clientX - s.x;
          if (Math.abs(dx) >= SWIPE_PX && Math.abs(dx) > Math.abs(e.clientY - s.y)) go(dx < 0 ? 1 : -1);
        }}
        onPointerCancel={() => {
          start.current = null;
        }}
      >
        <p className="eyebrow text-text-muted tabular" aria-live="polite" aria-atomic="true">
          {t("position", { current: index + 1, total: count })} · {item.label}
          <span className="sr-only">: {item.name}</span>
        </p>
        <p
          key={item.mbid}
          className="mt-2 font-display text-[32px] leading-tight text-text-primary motion-safe:animate-[focus-in_180ms_ease-out]"
          style={{ textShadow: `0 0 24px ${item.colour}66` }}
        >
          <span aria-hidden="true" className="mr-2 inline-block size-2.5 rounded-full align-middle" style={{ background: item.colour }} />
          {item.name}
        </p>
        {item.period ? <p className="mt-1 text-small text-text-secondary tabular">{item.period}</p> : null}
        <p className="mt-3 text-caption text-text-muted">{t("swipeHint")}</p>
      </div>
      <div className="flex items-center justify-between gap-3">
        <button type="button" onClick={() => go(-1)} aria-label={t("previous")} className="rounded-pill glass px-4 py-2 text-text-primary">
          ←
        </button>
        <Link href={item.href} className="flex-1 rounded-pill bg-accent-starlight px-4 py-2 text-center font-medium text-sky-950">
          {t("travel", { artist: item.name })}
        </Link>
        <button type="button" onClick={() => go(1)} aria-label={t("next")} className="rounded-pill glass px-4 py-2 text-text-primary">
          →
        </button>
      </div>
    </section>
  );
}
