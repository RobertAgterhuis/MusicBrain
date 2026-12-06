// Ask a question (FR-080): the AI interprets, the catalogue answers. ?query= (canonical JSON of an earlier answer) runs that query on
// arrival without a model call, so an answer can be shared.
import type { Metadata } from "next";
import { hasLocale } from "next-intl";
import { getTranslations, setRequestLocale } from "next-intl/server";
import { notFound } from "next/navigation";
import { AskPanel } from "@/components/ask/AskPanel";
import { SiteHeader } from "@/components/SiteHeader";
import { routing } from "@/i18n/routing";

type Params = Promise<{ locale: string }>;
type SearchParams = Promise<Record<string, string | string[] | undefined>>;

export const dynamic = "force-dynamic";

async function resolve(params: Params) {
  const { locale } = await params;
  if (!hasLocale(routing.locales, locale)) notFound();
  return locale;
}

export async function generateMetadata({ params }: { params: Params }): Promise<Metadata> {
  const locale = await resolve(params);
  const t = await getTranslations({ locale, namespace: "ask" });
  return { title: t("metaTitle"), robots: { index: false } };
}

export default async function AskPage({ params, searchParams }: { params: Params; searchParams: SearchParams }) {
  const locale = await resolve(params);
  setRequestLocale(locale);
  const t = await getTranslations("ask");
  const raw = (await searchParams).query;
  const initialQuery = typeof raw === "string" ? raw : null;
  return (
    <div className="night-sky flex min-h-screen flex-col">
      <SiteHeader href="/ask" locale={locale} />
      <main id="main" className="flex flex-1 flex-col items-center gap-8 px-6 pt-12 pb-24">
        <div className="w-full max-w-3xl">
          <h1 className="font-display text-[clamp(32px,4vw,48px)] leading-tight text-text-primary">{t("title")}</h1>
          <p className="mt-3 text-body text-text-secondary">{t("lead")}</p>
        </div>
        <AskPanel initialQuery={initialQuery} />
      </main>
    </div>
  );
}
