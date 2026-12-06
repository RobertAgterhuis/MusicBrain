// The search index of the help (D-55) for one locale, built once at build time from the parsed guides, the glossary and the release notes.
import { getTranslations } from "next-intl/server";
import { routing } from "@/i18n/routing";
import { buildSearchIndex, type HelpLocale } from "@/lib/help/content";

export const dynamic = "force-static";
export const dynamicParams = false;

export function generateStaticParams() {
  return routing.locales.map((locale) => ({ locale }));
}

export async function GET(_request: Request, { params }: { params: Promise<{ locale: string }> }) {
  const { locale } = await params;
  const l = (locale === "nl" ? "nl" : "en") as HelpLocale;
  const t = await getTranslations({ locale: l, namespace: "help.guide" });
  return Response.json(buildSearchIndex(l, { glossary: t("glossary"), releases: t("releases") }));
}
