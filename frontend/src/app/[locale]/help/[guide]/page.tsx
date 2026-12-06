// A help guide (D-55, kit rule 09 adapted): one Markdown file per guide and language (content/help/{locale}/{slug}.md), rendered at build
// time. Same section ids in both languages, so contextual (?) links and the glossary work in either.
import type { Metadata } from "next";
import { hasLocale } from "next-intl";
import { getTranslations, setRequestLocale } from "next-intl/server";
import { notFound } from "next/navigation";
import { Blocks, GuideSections } from "@/components/help/GuideBody";
import { HelpShell } from "@/components/help/HelpShell";
import { routing } from "@/i18n/routing";
import { loadGuide, type HelpLocale } from "@/lib/help/content";
import { MARKDOWN_GUIDES } from "@/lib/help/guides";
import { inlineText } from "@/lib/help/markdown";

type Params = Promise<{ locale: string; guide: string }>;

export const dynamic = "force-static";
export const dynamicParams = false;

export function generateStaticParams() {
  return routing.locales.flatMap((locale) => MARKDOWN_GUIDES.map((guide) => ({ locale, guide })));
}

async function resolve(params: Params) {
  const { locale, guide } = await params;
  if (!hasLocale(routing.locales, locale) || !MARKDOWN_GUIDES.includes(guide)) notFound();
  return { locale: locale as HelpLocale, slug: guide };
}

export async function generateMetadata({ params }: { params: Params }): Promise<Metadata> {
  const { locale, slug } = await resolve(params);
  const t = await getTranslations({ locale, namespace: "help" });
  const guide = loadGuide(locale, slug);
  return { title: t("metaTitle", { guide: guide.title }), description: guide.summary };
}

export default async function HelpGuidePage({ params }: { params: Params }) {
  const { locale, slug } = await resolve(params);
  setRequestLocale(locale);
  const guide = loadGuide(locale, slug);
  const sections = guide.sections.map((s) => ({
    id: s.id,
    title: s.title,
    subs: s.blocks.flatMap((b) => (b.t === "h3" ? [{ id: b.id, title: inlineText(b.c) }] : [])),
  }));
  return (
    <HelpShell locale={locale} slug={slug} title={guide.title} summary={guide.summary} sections={sections}>
      {guide.intro.length ? (
        <div className="mt-6">
          <Blocks blocks={guide.intro} locale={locale} />
        </div>
      ) : null}
      <GuideSections sections={guide.sections} locale={locale} />
    </HelpShell>
  );
}
