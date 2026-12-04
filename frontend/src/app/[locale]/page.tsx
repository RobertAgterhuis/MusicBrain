import { hasLocale } from "next-intl";
import { getTranslations, setRequestLocale } from "next-intl/server";
import { notFound } from "next/navigation";
import { Link } from "@/i18n/navigation";
import { routing } from "@/i18n/routing";

// Placeholder only: the real screens are built after the design gate (brief §6.2, D-12/D-17).
export default async function HomePage({ params }: { params: Promise<{ locale: string }> }) {
  const { locale } = await params;
  if (!hasLocale(routing.locales, locale)) notFound();
  setRequestLocale(locale);
  const t = await getTranslations("skeleton");
  return (
    <main className="min-h-screen grid place-items-center p-8">
      <div className="max-w-xl text-center">
        <h1 className="font-display text-display text-text-primary">{t("title")}</h1>
        <p className="mt-4 text-body text-text-secondary">{t("body")}</p>
        <p className="mt-6 text-caption text-accent-starlight">
          <Link href="/" locale="en" hrefLang="en-GB">
            English
          </Link>{" "}
          ·{" "}
          <Link href="/" locale="nl" hrefLang="nl-NL">
            Nederlands
          </Link>
        </p>
      </div>
    </main>
  );
}
