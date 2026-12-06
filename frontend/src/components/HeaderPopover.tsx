"use client";
// Slice 4.0i (design 07): the phone header's icon buttons (lens, menu) as disclosure popovers on <details>/<summary>, so they open without
// JavaScript too. With JavaScript: Escape or a click outside closes and returns focus to the button; ↑/↓ move between the items. The
// `whenOpen` part is mounted only while open, so nothing in it is in the page twice (the account menu also sits in the desktop bar).
import { useEffect, useRef, useState, type ReactNode } from "react";

export function HeaderPopover({
  label,
  icon,
  children,
  whenOpen,
  testId,
}: {
  /** Accessible name of the button (icon only). */
  label: string;
  icon: ReactNode;
  children: ReactNode;
  /** Rendered after `children`, and only while the popover is open. */
  whenOpen?: ReactNode;
  testId: string;
}) {
  const ref = useRef<HTMLDetailsElement>(null);
  const [open, setOpen] = useState(false);

  useEffect(() => {
    if (!open) return;
    const onPointer = (e: PointerEvent) => {
      if (ref.current && !ref.current.contains(e.target as Node)) ref.current.open = false;
    };
    document.addEventListener("pointerdown", onPointer);
    return () => document.removeEventListener("pointerdown", onPointer);
  }, [open]);

  function onKeyDown(e: React.KeyboardEvent<HTMLDetailsElement>) {
    const d = ref.current;
    if (!d?.open) return;
    if (e.key === "Escape") {
      e.preventDefault();
      e.stopPropagation();
      d.open = false;
      d.querySelector<HTMLElement>("summary")?.focus();
      return;
    }
    if (e.key !== "ArrowDown" && e.key !== "ArrowUp") return;
    const items = Array.from(d.querySelectorAll<HTMLElement>("[data-popover-body] a[href], [data-popover-body] button:not([disabled])"));
    if (items.length === 0) return;
    e.preventDefault();
    const i = items.indexOf(document.activeElement as HTMLElement);
    const next = e.key === "ArrowDown" ? (i + 1) % items.length : i <= 0 ? items.length - 1 : i - 1;
    items[next]?.focus();
  }

  return (
    <details
      ref={ref}
      className="relative shrink-0 md:hidden"
      onToggle={(e) => setOpen(e.currentTarget.open)}
      onKeyDown={onKeyDown}
      data-testid={testId}
    >
      <summary className="grid h-11 w-11 cursor-pointer list-none place-items-center rounded-full glass text-text-primary [&::-webkit-details-marker]:hidden">
        {icon}
        <span className="sr-only">{label}</span>
      </summary>
      <div
        data-popover-body=""
        className="absolute right-0 top-[calc(100%+8px)] z-40 flex w-max min-w-[220px] max-w-[calc(100vw-2rem)] flex-col gap-1 rounded-card glass-strong bg-sky-950/95 p-2"
      >
        {children}
        {open ? whenOpen : null}
      </div>
    </details>
  );
}
