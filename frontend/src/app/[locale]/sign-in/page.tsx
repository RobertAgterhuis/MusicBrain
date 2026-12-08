// D-58 (ADR 0004 amendment "Sign-in wall"): the sign-in screen. The proxy shows it at /[locale] to a visitor without a session (the
// address stays /en or /nl) and sends every page request without one here, with the page as `returnTo`. Design 01's sky and title, one
// action. Nothing of the catalogue: no search, no artists, no counts — and no API call (the page reads only its own query string).
import type { Metadata } from "next";
import { hasLocale } from "next-intl";
import { getTranslations, setRequestLocale } from "next-intl/server";
import { notFound } from "next/navigation";
import { ExternalLink } from "@/components/ExternalLink";
import { LandingSky } from "@/components/landing/LandingSky";
import { SiteHeader } from "@/components/SiteHeader";
import { SourceLink } from "@/components/SourceLink";
import { Link } from "@/i18n/navigation";
import { routing } from "@/i18n/routing";
import { entryReturnTo, inLocale, type WallLocale } from "@/lib/wall";

type Params = Promise<{ locale: string }>;
type Search = Promise<Record<string, string | string[] | undefined>>;

/** The page to continue to, in this screen's language (the language switch keeps it); null when there is none worth keeping. */
function returnToOf(search: Awaited<Search>, locale: WallLocale): string | null {
  const raw = search.returnTo;
  const back = entryReturnTo(new URLSearchParams(typeof raw === "string" ? { returnTo: raw } : {}));
  return back === null ? null : inLocale(back, locale);
}

export async function generateMetadata({ params, searchParams }: { params: Params; searchParams: Search }): Promise<Metadata> {
  const { locale } = await params;
  if (!hasLocale(routing.locales, locale)) return {};
  const t = await getTranslations({ locale, namespace: "signIn" });
  // With a page to return to the address is one visitor's detour, not a page for a search index.
  const detour = Object.keys(await searchParams).length > 0;
  return { title: t("metaTitle"), ...(detour ? { robots: { index: false, follow: false } } : {}) };
}

export default async function SignInPage({ params, searchParams }: { params: Params; searchParams: Search }) {
  const { locale } = await params;
  if (!hasLocale(routing.locales, locale)) notFound();
  setRequestLocale(locale);
  const t = await getTranslations("signIn");
  const tl = await getTranslations("landing");
  const back = returnToOf(await searchParams, locale);
  const returnTo = back ?? `/${locale}`;
  const source = "underline hover:text-text-secondary";
  return (
    <div className="night-sky flex min-h-screen flex-col" data-testid="sign-in-screen">
      {/* The language switch keeps the page sign-in is for. */}
      <SiteHeader href={back ? `/?returnTo=${encodeURIComponent(back)}` : "/"} locale={locale} />
      <main id="main" className="flex flex-1 flex-col">
        <section className="relative flex min-h-[calc(100vh-64px)] flex-col items-center justify-center px-6 pb-24 text-center">
          <LandingSky names={false} />
          <div className="relative flex w-full flex-col items-center">
            <p className="eyebrow text-accent-starlight [letter-spacing:0.32em]">{tl("eyebrow")}</p>
            <h1 className="mt-6 font-display text-[clamp(56px,10vw,128px)] leading-[0.95] text-text-primary [text-shadow:0_0_48px_rgba(245,198,107,0.18)]">
              Sonstellation
            </h1>
            <p className="mt-6 max-w-[580px] text-[19px] leading-relaxed text-text-secondary">{t("lead")}</p>
            {back ? (
              <p className="mt-6 text-body text-text-primary" data-testid="sign-in-continue">
                {t("continue")}
              </p>
            ) : null}
            {/* A plain link (GET), so the CSP form-action rule never has to allow the identity provider. */}
            <a
              href={`/api/auth/login?returnTo=${encodeURIComponent(returnTo)}`}
              className={`${back ? "mt-4" : "mt-10"} inline-flex min-h-12 items-center rounded-pill bg-accent-starlight px-10 text-[17px] font-medium text-sky-950 hover:bg-text-primary`}
              data-testid="sign-in"
            >
              {t("action")}
            </a>
            <p className="mt-5 max-w-[520px] text-small text-text-secondary" data-testid="sign-in-invite">
              {t("invite")}
            </p>
            <Link
              href="/help"
              className="mt-6 text-small text-text-secondary underline underline-offset-4 hover:text-text-primary"
              data-testid="sign-in-help"
            >
              {t("help")}
            </Link>
            {/* AGPL-3.0 section 13 asks for a prominent offer: here, in view without scrolling, not only in the footer. */}
            <SourceLink className="mt-3 text-caption text-text-muted underline underline-offset-4 hover:text-text-secondary" />
          </div>
        </section>
      </main>
      <footer className="px-8 py-5 text-caption text-text-muted">
        <p>
          {tl("factsFrom")}{" "}
          <ExternalLink className={source} href="https://musicbrainz.org/">
            MusicBrainz
          </ExternalLink>{" "}
          (CC0) ·{" "}
          <ExternalLink className={source} href="https://www.wikidata.org/">
            Wikidata
          </ExternalLink>{" "}
          (CC0) ·{" "}
          <ExternalLink className={source} href="https://www.wikipedia.org/">
            Wikipedia
          </ExternalLink>{" "}
          (CC BY-SA 4.0) ·{" "}
          <ExternalLink className={source} href="https://www.discogs.com/data/">
            Discogs
          </ExternalLink>{" "}
          (CC0) · {tl("aiNote")}
        </p>
      </footer>
    </div>
  );
}
