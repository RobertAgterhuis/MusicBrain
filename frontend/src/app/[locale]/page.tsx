import { hasLocale } from "next-intl";
import { getTranslations, setRequestLocale } from "next-intl/server";
import { notFound } from "next/navigation";
import { SearchBox } from "@/components/SearchBox";
import { SiteHeader } from "@/components/SiteHeader";
import { Link } from "@/i18n/navigation";
import { routing } from "@/i18n/routing";

// Landing / search (screen 01, FR-001). CSS-only sky so the LCP is the title, not WebGL.
export default async function HomePage({ params }: { params: Promise<{ locale: string }> }) {
  const { locale } = await params;
  if (!hasLocale(routing.locales, locale)) notFound();
  setRequestLocale(locale);
  const t = await getTranslations("landing");
  return (
    <div className="night-sky flex min-h-screen flex-col">
      <SiteHeader href="/" locale={locale} />
      <main id="main" className="flex flex-1 flex-col items-center justify-center px-6 pb-24 text-center">
        <p className="eyebrow text-accent-starlight [letter-spacing:0.32em]">{t("eyebrow")}</p>
        <h1 className="mt-6 font-display text-[clamp(56px,10vw,128px)] leading-[0.95] text-text-primary [text-shadow:0_0_48px_rgba(245,198,107,0.18)]">
          Sonstellation
        </h1>
        <p className="mt-6 max-w-[580px] text-[19px] leading-relaxed text-text-secondary">{t("lead")}</p>
        <div className="mt-10 flex w-full justify-center">
          <SearchBox variant="hero" />
        </div>
        <Link
          href="/ask"
          className="mt-6 text-small text-text-secondary underline underline-offset-4 hover:text-text-primary"
          data-testid="ask-link"
        >
          {t("askLink")}
        </Link>
      </main>
      <footer className="flex flex-wrap items-center justify-between gap-2 px-8 py-5 text-caption text-text-muted">
        <p>
          {t("factsFrom")}{" "}
          <a className="underline hover:text-text-secondary" href="https://musicbrainz.org/" rel="noopener">
            MusicBrainz
          </a>{" "}
          (CC0) ·{" "}
          <a className="underline hover:text-text-secondary" href="https://www.wikidata.org/" rel="noopener">
            Wikidata
          </a>{" "}
          (CC0) ·{" "}
          <a className="underline hover:text-text-secondary" href="https://www.wikipedia.org/" rel="noopener">
            Wikipedia
          </a>{" "}
          (CC BY-SA 4.0) · {t("aiNote")}
        </p>
      </footer>
    </div>
  );
}
