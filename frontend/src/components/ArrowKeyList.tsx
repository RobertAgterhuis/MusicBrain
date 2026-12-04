"use client";

// Keyboard enhancement for the server-rendered list view (FR-100): ↑/↓/Home/End move between the row links; Tab still works and
// Enter follows the link natively. Without JavaScript the list is plain links.
export function ArrowKeyList({ children, className }: { children: React.ReactNode; className?: string }) {
  function onKeyDown(e: React.KeyboardEvent<HTMLDivElement>) {
    if (!["ArrowDown", "ArrowUp", "Home", "End"].includes(e.key)) return;
    const links = Array.from(e.currentTarget.querySelectorAll<HTMLAnchorElement>("a[data-row-link]"));
    if (links.length === 0) return;
    const i = links.indexOf(document.activeElement as HTMLAnchorElement);
    const next =
      e.key === "Home"
        ? 0
        : e.key === "End"
          ? links.length - 1
          : e.key === "ArrowDown"
            ? Math.min(links.length - 1, i + 1)
            : Math.max(0, i < 0 ? 0 : i - 1);
    links[next]?.focus();
    e.preventDefault();
  }
  return (
    <div className={className} onKeyDown={onKeyDown}>
      {children}
    </div>
  );
}
