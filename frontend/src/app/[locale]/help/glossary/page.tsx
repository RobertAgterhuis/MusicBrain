// The glossary (D-55, kit rule 09 adapted): built at build time from docs/Terminology.md (+ docs/Terminology.nl.md for Dutch definitions);
// every term with its definition, "Explained in" (the guide section) and "See also"; letters and a filter box.
import type { Metadata } from "next";
import { hasLocale } from "next-intl";
import { getTranslations, setRequestLocale } from "next-intl/server";
import { notFound } from "next/navigation";
import { InlineNodes } from "@/components/help/GuideBody";
import { GlossaryView, type GlossaryItem } from "@/components/help/GlossaryView";
import { HelpShell } from "@/components/help/HelpShell";
import { Link } from "@/i18n/navigation";
import { routing } from "@/i18n/routing";
import { loadGlossary, sectionTitle, type HelpLocale } from "@/lib/help/content";
import { letterOf, termId } from "@/lib/help/glossary";
import { inlineText, parseInline } from "@/lib/help/markdown";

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
  return { title: t("metaTitle", { guide: t("guide.glossary") }), description: t("glossarySummary") };
}

export default async function GlossaryPage({ params }: { params: Params }) {
  const locale = await resolve(params);
  setRequestLocale(locale);
  const t = await getTranslations({ locale, namespace: "help" });
  const tc = await getTranslations({ locale, namespace: "common" });
  const terms = loadGlossary(locale);
  const byKey = new Map(terms.map((x) => [x.key, x]));
  const link = "text-accent-starlight underline decoration-accent-starlight/40 underline-offset-2 hover:decoration-accent-starlight";
  const items: GlossaryItem[] = terms.map((term) => {
    const definition = parseInline(term.definition);
    const where = sectionTitle(locale, term.explainedIn);
    const related = term.related.flatMap((k) => (byKey.get(k) ? [byKey.get(k)!] : []));
    return {
      id: termId(term.key),
      term: term.term,
      letter: letterOf(term.term),
      text: `${term.term} ${inlineText(definition)}`,
      body: (
        <>
          <span className="block">
            <InlineNodes nodes={definition} newTab={tc("newTab")} />
          </span>
          {where ? (
            <span className="mt-1 block text-small">
              <span className="text-text-muted">{t("glossary.explainedIn")}: </span>
              <Link href={term.explainedIn} className={link} data-testid="glossary-explained-in">
                {where.guide}
                {where.section ? ` › ${where.section}` : ""}
              </Link>
            </span>
          ) : null}
          {related.length ? (
            <span className="mt-0.5 block text-small">
              <span className="text-text-muted">{t("glossary.seeAlso")}: </span>
              {related.map((r, i) => (
                <span key={r.key}>
                  {i ? ", " : ""}
                  <a href={`#${termId(r.key)}`} className={link}>
                    {r.term}
                  </a>
                </span>
              ))}
            </span>
          ) : null}
        </>
      ),
    };
  });
  return (
    <HelpShell locale={locale} slug="glossary" title={t("guide.glossary")} summary={t("glossarySummary")} sections={[]}>
      <GlossaryView items={items} />
    </HelpShell>
  );
}
