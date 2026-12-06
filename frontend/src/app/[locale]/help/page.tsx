// The help index (D-55): every guide as a card, grouped as in the contents column.
import type { Metadata } from "next";
import { hasLocale } from "next-intl";
import { getTranslations, setRequestLocale } from "next-intl/server";
import { notFound } from "next/navigation";
import { HelpShell } from "@/components/help/HelpShell";
import { Link } from "@/i18n/navigation";
import { routing } from "@/i18n/routing";
import { loadGuide, type HelpLocale } from "@/lib/help/content";
import { GROUPS, GUIDES } from "@/lib/help/guides";

type Params = Promise<{ locale: string }>;

export const dynamic = "force-static";

export function generateStaticParams() {
  return routing.locales.map((locale) => ({ locale }));
}

async function resolve(params: Params) {
  const { locale } = await params;
  if (!hasLocale(routing.locales, locale)) notFound();
  return locale as HelpLocale;
}

export async function generateMetadata({ params }: { params: Params }): Promise<Metadata> {
  const locale = await resolve(params);
  const t = await getTranslations({ locale, namespace: "help" });
  return { title: t("metaIndexTitle"), description: t("lead") };
}

export default async function HelpIndexPage({ params }: { params: Params }) {
  const locale = await resolve(params);
  setRequestLocale(locale);
  const t = await getTranslations({ locale, namespace: "help" });
  const summaryOf = (slug: string, source: string) =>
    source === "markdown" ? loadGuide(locale, slug).summary : source === "glossary" ? t("glossarySummary") : t("releasesSummary");
  return (
    <HelpShell locale={locale} slug={null} title={t("title")} summary={t("lead")} sections={[]}>
      {GROUPS.map((group) => (
        <section key={group} aria-labelledby={`group-${group}`} className="mt-10">
          <h2 id={`group-${group}`} className="font-display text-[28px] text-text-primary">
            {t(`groups.${group}`)}
          </h2>
          <ul className="mt-4 grid gap-3 sm:grid-cols-2">
            {GUIDES.filter((g) => g.group === group).map((g) => (
              <li key={g.slug}>
                <Link
                  href={`/help/${g.slug}`}
                  className="block h-full rounded-card glass px-5 py-4 hover:border-accent-starlight"
                  data-testid={`help-card-${g.slug}`}
                >
                  <span className="block text-body font-semibold text-text-primary">{t(`guide.${g.slug}`)}</span>
                  <span className="mt-1 block text-small text-text-secondary">{summaryOf(g.slug, g.source)}</span>
                </Link>
              </li>
            ))}
          </ul>
        </section>
      ))}
    </HelpShell>
  );
}
