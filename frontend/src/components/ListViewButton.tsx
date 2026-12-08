"use client";
// Slice 4.0h (design 06, FR-100): the header's way into the list view. A link to the `?view=list` URL (works without JavaScript); with
// JavaScript it opens the dialog in place and hands it the element to focus again when it closes.
import { useTranslations } from "next-intl";
import { Link } from "@/i18n/navigation";
import { LIST_VIEW_OPEN, type ListViewOpenDetail } from "@/lib/list-view";

export function ListViewButton({ href, variant }: { href: string; variant: "icon" | "item" }) {
  const t = useTranslations("header");
  function onClick(e: React.MouseEvent<HTMLAnchorElement>) {
    if (e.metaKey || e.ctrlKey || e.shiftKey || e.altKey || e.button !== 0) return;
    e.preventDefault();
    // In the phone menu the item goes away with the menu: focus returns to the menu button instead.
    const menu = e.currentTarget.closest("details");
    const summary = menu?.querySelector<HTMLElement>("summary") ?? null;
    if (menu) menu.open = false;
    const detail: ListViewOpenDetail = { returnFocus: summary ?? e.currentTarget };
    window.dispatchEvent(new CustomEvent(LIST_VIEW_OPEN, { detail }));
  }
  const icon = (
    <svg aria-hidden="true" width="18" height="18" viewBox="0 0 20 20" fill="none" stroke="currentColor" strokeWidth="1.6">
      <path d="M7 5h10M7 10h10M7 15h10" />
      <circle cx="3.5" cy="5" r="1" fill="currentColor" stroke="none" />
      <circle cx="3.5" cy="10" r="1" fill="currentColor" stroke="none" />
      <circle cx="3.5" cy="15" r="1" fill="currentColor" stroke="none" />
    </svg>
  );
  if (variant === "item") {
    return (
      <Link
        href={href}
        prefetch={false}
        onClick={onClick}
        data-list-view-trigger=""
        data-testid="list-view-open-menu"
        className="flex min-h-11 items-center gap-3 rounded-card px-3 text-body text-text-primary hover:bg-glass-fill"
      >
        {icon}
        {t("listView")}
      </Link>
    );
  }
  return (
    <Link
      href={href}
      prefetch={false}
      onClick={onClick}
      title={t("listViewHint")}
      aria-label={t("listView")}
      aria-keyshortcuts="L"
      data-list-view-trigger=""
      data-testid="list-view-open"
      className="grid h-10 w-10 shrink-0 place-items-center rounded-full glass text-text-secondary hover:text-text-primary"
    >
      {icon}
    </Link>
  );
}
