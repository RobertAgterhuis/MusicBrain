import { getTranslations } from "next-intl/server";
import { Link } from "@/i18n/navigation";
import { AccountMenu } from "@/components/AccountMenu";

/** Top bar: logo, an optional centre slot (search, lens), the account menu (FR-090) and the language switch, which keeps the current page (`href`). */
export async function SiteHeader({
  href,
  locale,
  children,
  links,
}: {
  href: string;
  locale: string;
  children?: React.ReactNode;
  /** Page links on the right, before the account menu (design 01: How it works, Sources). */
  links?: React.ReactNode;
}) {
  const t = await getTranslations("nav");
  return (
    <header className="relative z-20 flex flex-wrap items-center gap-x-6 gap-y-3 px-4 py-3 md:h-16 md:flex-nowrap md:px-6 md:py-0 lg:px-8">
      <Link href="/" className="flex shrink-0 items-center gap-2 text-text-primary" aria-label={t("home")}>
        <svg aria-hidden="true" width="18" height="18" viewBox="0 0 24 24" className="text-accent-starlight">
          <path fill="currentColor" d="M12 0c.6 6.4 5 11 12 12-7 1-11.4 5.6-12 12-.6-6.4-5-11-12-12 7-1 11.4-5.6 12-12Z" />
        </svg>
        <span className="font-display text-[22px] leading-none">Sonstellation</span>
      </Link>
      {/* Below md the centre slot (search, lens) wraps onto its own full-width row under the logo and language switch (FR-101). */}
      <div className="flex min-w-0 flex-1 flex-wrap items-center justify-center gap-3 max-md:order-last max-md:basis-full md:flex-nowrap md:gap-4">
        {children}
      </div>
      <div className="ml-auto flex shrink-0 items-center gap-3">
        {links}
        <AccountMenu />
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
      </div>
    </header>
  );
}
