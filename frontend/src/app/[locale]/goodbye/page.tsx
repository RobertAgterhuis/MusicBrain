// NFR-06: where the browser lands after "delete my account" (the session has ended). Static and not indexed.
import type { Metadata } from "next";
import { hasLocale } from "next-intl";
import { getTranslations, setRequestLocale } from "next-intl/server";
import { notFound } from "next/navigation";
import { SiteHeader } from "@/components/SiteHeader";
import { Link } from "@/i18n/navigation";
import { routing } from "@/i18n/routing";

type Params = Promise<{ locale: string }>;

export function generateStaticParams() {
  return routing.locales.map((locale) => ({ locale }));
}

export async function generateMetadata({ params }: { params: Params }): Promise<Metadata> {
  const { locale } = await params;
  if (!hasLocale(routing.locales, locale)) notFound();
  const t = await getTranslations({ locale, namespace: "account" });
  return { title: t("goodbyeTitle"), robots: { index: false, follow: false } };
}

export default async function GoodbyePage({ params }: { params: Params }) {
  const { locale } = await params;
  if (!hasLocale(routing.locales, locale)) notFound();
  setRequestLocale(locale);
  const t = await getTranslations("account");
  return (
    <div className="min-h-screen bg-sky-950">
      <SiteHeader href="/goodbye" locale={locale} />
      <main id="main" className="mx-auto max-w-[900px] px-4 pb-16 pt-6 md:px-6 lg:px-8">
        <h1 className="font-display text-h1 text-text-primary" data-testid="goodbye">
          {t("goodbyeTitle")}
        </h1>
        <p className="mt-4 text-body text-text-secondary">{t("goodbyeText")}</p>
        <p className="mt-6">
          <Link href="/" className="underline">
            {t("goodbyeHome")}
          </Link>
        </p>
      </main>
    </div>
  );
}
