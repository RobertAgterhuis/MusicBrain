// Surprise jump (FR-060): /surprise?from=<mbid>&lens=<lens> draws a seed and redirects to the seeded URL; the seeded URL asks the API
// (rule surprise-v1) and redirects to the artist it lands on, with the start on the trail and the seed in the URL. The seeded URL is the
// shareable one: same start + seed + lens + data version → same artist. When there is nothing to land on, the page says why.
import type { Metadata } from "next";
import { hasLocale } from "next-intl";
import { getTranslations, setRequestLocale } from "next-intl/server";
import { notFound } from "next/navigation";
import { SiteHeader } from "@/components/SiteHeader";
import { Link, redirect } from "@/i18n/navigation";
import { routing } from "@/i18n/routing";
import { getArtist, getSurprise } from "@/lib/api-server";
import { artistHref, loadSurpriseView, randomSeed, surpriseHref, trailAfterTravel } from "@/state/url-state";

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
  const t = await getTranslations({ locale, namespace: "surprise" });
  return { title: t("metaTitle"), robots: { index: false } };
}

export default async function SurprisePage({ params, searchParams }: { params: Params; searchParams: SearchParams }) {
  const locale = await resolve(params);
  setRequestLocale(locale);
  const { from, seed, lens } = await loadSurpriseView(searchParams);
  const t = await getTranslations("surprise");

  if (!from) {
    return (
      <Shell locale={locale} href="/surprise">
        <p className="text-body text-text-secondary">{t("missing")}</p>
      </Shell>
    );
  }
  if (seed === null) redirect({ href: surpriseHref({ from, seed: randomSeed(), lens }), locale });

  const result = await getSurprise(from, seed!, lens);
  if (!result) notFound();
  if (result.outcome === "found" && result.target) {
    const target = result.target.mbid;
    redirect({ href: artistHref(target, { lens, trail: trailAfterTravel([], from, target), surprise: seed }), locale });
  }

  const start = await getArtist(from, locale).catch(() => null);
  const name = start?.artist.name ?? from;
  const budget = result.outcome === "budget_exceeded";
  return (
    <Shell locale={locale} href={surpriseHref({ from, seed, lens })}>
      <h1
        className="font-display text-[clamp(32px,4vw,48px)] leading-tight text-text-primary"
        data-testid="surprise-outcome"
        data-outcome={result.outcome}
      >
        {budget ? t("budgetTitle") : t("isolatedTitle")}
      </h1>
      <p className="mt-3 text-body text-text-secondary">{budget ? t("budget") : t("isolated", { name })}</p>
      <p className="mt-6 flex flex-wrap gap-3">
        <Link
          href={surpriseHref({ from, lens, seed: budget ? seed : null })}
          className="rounded-pill glass px-4 py-2 text-small text-text-primary"
        >
          {budget ? t("retry") : t("another")}
        </Link>
        <Link
          href={artistHref(from, { lens })}
          className="rounded-pill glass px-4 py-2 text-small text-text-secondary hover:text-text-primary"
        >
          {t("back", { name })}
        </Link>
      </p>
    </Shell>
  );
}

function Shell({ locale, href, children }: { locale: string; href: string; children: React.ReactNode }) {
  return (
    <div className="min-h-screen bg-sky-950">
      <SiteHeader href={href} locale={locale} />
      <main id="main" className="mx-auto max-w-[760px] px-6 py-16">
        {children}
      </main>
    </div>
  );
}
