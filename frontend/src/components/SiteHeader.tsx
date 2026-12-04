import { getTranslations } from "next-intl/server";
import { Link } from "@/i18n/navigation";

/** Top bar: logo, an optional centre slot (search, lens) and the language switch, which keeps the current page (`href`). */
export async function SiteHeader({ href, locale, children }: { href: string; locale: string; children?: React.ReactNode }) {
  const t = await getTranslations("nav");
  return (
    <header className="relative z-20 flex h-16 items-center gap-6 px-6 lg:px-8">
      <Link href="/" className="flex shrink-0 items-center gap-2 text-text-primary" aria-label={t("home")}>
        <svg aria-hidden="true" width="18" height="18" viewBox="0 0 24 24" className="text-accent-starlight">
          <path fill="currentColor" d="M12 0c.6 6.4 5 11 12 12-7 1-11.4 5.6-12 12-.6-6.4-5-11-12-12 7-1 11.4-5.6 12-12Z" />
        </svg>
        <span className="font-display text-[22px] leading-none">Sonstellation</span>
      </Link>
      <div className="flex min-w-0 flex-1 items-center justify-center gap-4">{children}</div>
      <nav aria-label={t("language")} className="flex shrink-0 items-center rounded-pill border border-glass-border px-1 py-1 text-small">
        {(["en", "nl"] as const).map((l) => (
          <Link
            key={l}
            href={href}
            locale={l}
            hrefLang={l === "en" ? "en-GB" : "nl-NL"}
            aria-current={l === locale ? "true" : undefined}
            className={`rounded-pill px-3 py-1 ${l === locale ? "bg-sky-700 text-text-primary" : "text-text-secondary hover:text-text-primary"}`}
          >
            {l.toUpperCase()}
          </Link>
        ))}
      </nav>
    </header>
  );
}
