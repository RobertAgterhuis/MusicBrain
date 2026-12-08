import { hasLocale } from "next-intl";
import { getTranslations, setRequestLocale } from "next-intl/server";
import { notFound } from "next/navigation";
import { LandingSky } from "@/components/landing/LandingSky";
import { LandingSurprise } from "@/components/landing/LandingSurprise";
import { SearchBox } from "@/components/SearchBox";
import { SiteHeader } from "@/components/SiteHeader";
import { SourceLink } from "@/components/SourceLink";
import { Link } from "@/i18n/navigation";
import { routing } from "@/i18n/routing";
import { getCatalogStats } from "@/lib/api-server";
import { genreColour } from "@/lib/genre";
import { TRY_ARTISTS } from "@/lib/landing-stars";
import { artistHref, pathHref } from "@/state/url-state";
import { ExternalLink } from "@/components/ExternalLink";

// The footer counts change only with a new data version (D-48): the static landing is regenerated at most once an hour (ISR). Next needs a
// literal here; keep it equal to CATALOG_STATS_REVALIDATE_SECONDS.
export const revalidate = 3600;

// Landing / search (screen 01, FR-001; D-47). The title is the LCP: the living sky is a 2D canvas started when the page is idle.
export default async function HomePage({ params }: { params: Promise<{ locale: string }> }) {
  const { locale } = await params;
  if (!hasLocale(routing.locales, locale)) notFound();
  setRequestLocale(locale);
  const t = await getTranslations("landing");
  const stats = await getCatalogStats();
  const { kingsX, boDiddley, qotsa, bjork } = TRY_ARTISTS;
  const dot = (genre: string) => (
    <span aria-hidden="true" className="h-2 w-2 shrink-0 rounded-full" style={{ background: genreColour(genre) }} />
  );
  const chip = "inline-flex items-center gap-2 rounded-pill glass px-3 py-1.5 text-small text-text-primary hover:border-accent-starlight";
  return (
    <div className="night-sky flex min-h-screen flex-col">
      <SiteHeader
        href="/"
        locale={locale}
        links={
          <nav aria-label={t("pageNav")} className="hidden items-center gap-5 text-small text-text-secondary md:flex">
            <a href="#how" className="hover:text-text-primary">
              {t("howLink")}
            </a>
            <a href="#sources" className="hover:text-text-primary">
              {t("sourcesLink")}
            </a>
          </nav>
        }
      />
      <main id="main" className="flex flex-1 flex-col">
        <section className="relative flex min-h-[calc(100vh-64px)] flex-col items-center justify-center px-6 pb-24 text-center">
          <LandingSky />
          <div className="relative flex w-full flex-col items-center">
            <p className="eyebrow text-accent-starlight [letter-spacing:0.32em]">{t("eyebrow")}</p>
            <h1 className="mt-6 font-display text-[clamp(56px,10vw,128px)] leading-[0.95] text-text-primary [text-shadow:0_0_48px_rgba(245,198,107,0.18)]">
              Sonstellation
            </h1>
            <p className="mt-6 max-w-[580px] text-[19px] leading-relaxed text-text-secondary">{t("lead")}</p>
            <div className="mt-10 flex w-full justify-center">
              <SearchBox variant="hero" trailing={<LandingSurprise />} />
            </div>
            <div className="mt-5 flex flex-wrap items-center justify-center gap-2" data-testid="landing-try">
              <span className="text-small text-text-muted">{t("try")}</span>
              <Link href={artistHref(kingsX.mbid)} className={chip}>
                {dot(kingsX.genreFamily)}
                {kingsX.name}
              </Link>
              <Link href={pathHref({ from: boDiddley.mbid, to: qotsa.mbid })} className={chip}>
                {dot(boDiddley.genreFamily)}
                {boDiddley.name}
                <span aria-label={t("to")} className="text-text-muted">
                  →
                </span>
                {qotsa.name}
              </Link>
              <Link href={artistHref(bjork.mbid)} className={chip}>
                {dot(bjork.genreFamily)}
                {bjork.name}
              </Link>
            </div>
            <Link
              href="/ask"
              className="mt-6 text-small text-text-secondary underline underline-offset-4 hover:text-text-primary"
              data-testid="ask-link"
            >
              {t("askLink")}
            </Link>
          </div>
        </section>

        <section id="how" aria-labelledby="how-title" className="mx-auto w-full max-w-[1100px] scroll-mt-20 px-6 py-16">
          <h2 id="how-title" className="font-display text-[40px] text-text-primary">
            {t("howTitle")}
          </h2>
          <ol className="mt-8 grid gap-6 md:grid-cols-3">
            {(["search", "travel", "keep"] as const).map((step, i) => (
              <li key={step} className="rounded-panel glass p-6">
                <p className="eyebrow text-accent-starlight tabular">{String(i + 1).padStart(2, "0")}</p>
                <h3 className="mt-2 text-[19px] text-text-primary">{t(`how.${step}.title`)}</h3>
                <p className="mt-2 text-small leading-relaxed text-text-secondary">{t(`how.${step}.body`)}</p>
              </li>
            ))}
          </ol>
        </section>

        <section id="sources" aria-labelledby="sources-title" className="mx-auto w-full max-w-[1100px] scroll-mt-20 px-6 pb-20">
          <h2 id="sources-title" className="font-display text-[40px] text-text-primary">
            {t("sourcesTitle")}
          </h2>
          <p className="mt-3 max-w-[720px] text-body text-text-secondary">{t("sourcesBody")}</p>
          <ul className="mt-6 grid gap-3 text-small text-text-secondary md:grid-cols-2">
            <li className="rounded-card glass px-4 py-3">
              <ExternalLink className="text-text-primary underline" href="https://musicbrainz.org/">
                MusicBrainz
              </ExternalLink>{" "}
              — {t("source.musicbrainz")} · CC0
            </li>
            <li className="rounded-card glass px-4 py-3">
              <ExternalLink className="text-text-primary underline" href="https://www.wikidata.org/">
                Wikidata
              </ExternalLink>{" "}
              — {t("source.wikidata")} · CC0
            </li>
            <li className="rounded-card glass px-4 py-3">
              <ExternalLink className="text-text-primary underline" href="https://www.wikipedia.org/">
                Wikipedia
              </ExternalLink>{" "}
              — {t("source.wikipedia")} · CC BY-SA 4.0
            </li>
            <li className="rounded-card glass px-4 py-3">
              <ExternalLink className="text-text-primary underline" href="https://www.discogs.com/data/">
                Discogs
              </ExternalLink>{" "}
              — {t("source.discogs")} · CC0
            </li>
          </ul>
        </section>
      </main>
      <footer className="flex flex-wrap items-center justify-between gap-2 px-8 py-5 text-caption text-text-muted">
        <p>
          {t("factsFrom")}{" "}
          <ExternalLink className="underline hover:text-text-secondary" href="https://musicbrainz.org/">
            MusicBrainz
          </ExternalLink>{" "}
          (CC0) ·{" "}
          <ExternalLink className="underline hover:text-text-secondary" href="https://www.wikidata.org/">
            Wikidata
          </ExternalLink>{" "}
          (CC0) ·{" "}
          <ExternalLink className="underline hover:text-text-secondary" href="https://www.wikipedia.org/">
            Wikipedia
          </ExternalLink>{" "}
          (CC BY-SA 4.0) ·{" "}
          <ExternalLink className="underline hover:text-text-secondary" href="https://www.discogs.com/data/">
            Discogs
          </ExternalLink>{" "}
          (CC0) · {t("aiNote")} · <SourceLink className="underline hover:text-text-secondary" />
        </p>
        {stats && (
          <p className="tabular" data-testid="landing-counts">
            <span data-testid="landing-count-artists">{t("counts.artists", { count: stats.artists })}</span> ·{" "}
            <span data-testid="landing-count-connections">{t("counts.connections", { count: stats.connections })}</span>
          </p>
        )}
      </footer>
    </div>
  );
}
