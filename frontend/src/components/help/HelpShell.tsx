import { getTranslations } from "next-intl/server";
import type { Locale } from "@/i18n/routing";
import { Link } from "@/i18n/navigation";
import { SiteHeader } from "@/components/SiteHeader";
import { SourceLink } from "@/components/SourceLink";
import { HelpSearch } from "@/components/help/HelpSearch";
import { PrintButton } from "@/components/help/PrintButton";
import { GROUPS, GUIDES } from "@/lib/help/guides";
import "./help.css";

export interface ShellSection {
  id: string;
  title: string;
  subs: { id: string; title: string }[];
}

/**
 * The help frame (D-55, kit rule 09 adapted to Next.js): the site header, a contents column (search, every guide by group, this guide's
 * sections) and the guide. Print: one light column with a numbered contents (help.css). Below `lg` the column folds into a disclosure.
 */
export async function HelpShell({
  locale,
  slug,
  title,
  summary,
  sections,
  children,
}: {
  locale: string;
  /** The current guide; null on the help index. */
  slug: string | null;
  title: string;
  summary: string;
  sections: ShellSection[];
  children: React.ReactNode;
}) {
  const t = await getTranslations({ locale: locale as Locale, namespace: "help" });
  const href = slug ? `/help/${slug}` : "/help";

  const guidesNav = (
    <nav aria-label={t("guidesNav")} className="flex flex-col gap-5">
      {GROUPS.map((group) => (
        <div key={group}>
          <p className="eyebrow text-text-muted">{t(`groups.${group}`)}</p>
          <ul className="mt-2 flex flex-col gap-0.5">
            {GUIDES.filter((g) => g.group === group).map((g) => (
              <li key={g.slug}>
                <Link
                  href={`/help/${g.slug}`}
                  aria-current={g.slug === slug ? "page" : undefined}
                  className={`block rounded-[10px] px-3 py-1.5 text-small ${
                    g.slug === slug ? "bg-sky-700 text-text-primary" : "text-text-secondary hover:bg-glass-fill hover:text-text-primary"
                  }`}
                >
                  {t(`guide.${g.slug}`)}
                </Link>
              </li>
            ))}
          </ul>
        </div>
      ))}
    </nav>
  );

  const onThisPage = sections.length ? (
    <nav aria-label={t("onThisPage")}>
      <p className="eyebrow text-text-muted">{t("onThisPage")}</p>
      <ol className="mt-2 flex flex-col gap-0.5 text-small">
        {sections.map((s, i) => (
          <li key={s.id}>
            <a href={`#${s.id}`} className="block rounded-[10px] px-3 py-1 text-text-secondary hover:text-text-primary">
              <span className="tabular text-text-muted">{i + 1}.</span> {s.title}
            </a>
            {s.subs.length ? (
              <ul className="mb-1 ml-6 flex flex-col">
                {s.subs.map((sub) => (
                  <li key={sub.id}>
                    <a
                      href={`#${sub.id}`}
                      className="block rounded-[10px] px-3 py-0.5 text-caption text-text-muted hover:text-text-primary"
                    >
                      {sub.title}
                    </a>
                  </li>
                ))}
              </ul>
            ) : null}
          </li>
        ))}
      </ol>
    </nav>
  ) : null;

  return (
    <div className="help-root min-h-screen bg-sky-950">
      <div className="help-no-print">
        <SiteHeader href={href} locale={locale} />
      </div>
      <div className="mx-auto grid max-w-[1280px] gap-8 px-4 pb-20 pt-4 md:px-6 lg:grid-cols-[290px_minmax(0,1fr)] lg:px-8">
        <aside className="help-no-print flex flex-col gap-6 lg:sticky lg:top-4 lg:max-h-[calc(100vh-2rem)] lg:self-start lg:overflow-y-auto lg:pr-2">
          <HelpSearch locale={locale} />
          <details className="rounded-card glass px-4 py-3 lg:hidden" data-testid="help-contents-mobile">
            <summary className="cursor-pointer text-small font-semibold text-text-primary">{t("openContents")}</summary>
            <div className="mt-4 flex flex-col gap-6">
              {onThisPage}
              {guidesNav}
            </div>
          </details>
          <div className="flex flex-col gap-6 max-lg:hidden">
            {onThisPage}
            {guidesNav}
          </div>
        </aside>
        <main id="main" className="help-main min-w-0 max-w-[820px]" data-testid="help-main" data-guide={slug ?? "index"}>
          <p className="help-print-only hidden text-small">{t("printNote")}</p>
          <p className="eyebrow text-text-muted">{t("eyebrow")}</p>
          <div className="mt-2 flex flex-wrap items-start justify-between gap-4">
            <h1 className="font-display text-[clamp(36px,5vw,56px)] leading-tight text-text-primary">{title}</h1>
            <PrintButton label={t("print")} />
          </div>
          {summary ? <p className="mt-3 text-[18px] leading-relaxed text-text-secondary">{summary}</p> : null}
          {sections.length ? (
            <nav aria-label={t("contents")} className="help-print-only hidden">
              <p className="mt-6 font-semibold">{t("contents")}</p>
              <ol className="mt-2 list-decimal pl-6">
                {sections.map((s) => (
                  <li key={s.id}>{s.title}</li>
                ))}
              </ol>
            </nav>
          ) : null}
          {children}
          <footer className="mt-12 border-t border-glass-border pt-4 text-caption text-text-muted">
            <SourceLink className="underline hover:text-text-secondary" />
          </footer>
        </main>
      </div>
    </div>
  );
}
