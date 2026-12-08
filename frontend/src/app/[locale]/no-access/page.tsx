// D-60 / D-64 (ADR 0021): what a signed-in person sees when the user list gives them nothing. The proxy serves this page in place of
// the page asked for (rule access-gate-v1: a rewrite with status 403; with access the address leads to the entry instead). One text for
// "never invited" and "switched off": the API does not say which, and neither does this page. It asks the API nothing and shows only
// what the person's own session holds (the name they signed in with). Not indexed, never cached.
import type { Metadata } from "next";
import { hasLocale } from "next-intl";
import { getTranslations, setRequestLocale } from "next-intl/server";
import { notFound } from "next/navigation";
import { SiteHeader } from "@/components/SiteHeader";
import { SourceLink } from "@/components/SourceLink";
import { Link } from "@/i18n/navigation";
import { routing } from "@/i18n/routing";
import { getSession } from "@/lib/auth/session";

type Params = Promise<{ locale: string }>;

export const dynamic = "force-dynamic";

export async function generateMetadata({ params }: { params: Params }): Promise<Metadata> {
  const { locale } = await params;
  if (!hasLocale(routing.locales, locale)) notFound();
  const t = await getTranslations({ locale, namespace: "noAccess" });
  return { title: t("metaTitle"), robots: { index: false, follow: false } };
}

export default async function NoAccessPage({ params }: { params: Params }) {
  const { locale } = await params;
  if (!hasLocale(routing.locales, locale)) notFound();
  setRequestLocale(locale);
  const t = await getTranslations("noAccess");
  const name = (await getSession())?.name ?? null;
  return (
    <div className="night-sky min-h-screen">
      <SiteHeader href="/no-access" locale={locale} />
      <main id="main" className="mx-auto max-w-[720px] px-4 pb-16 pt-10 md:px-6 lg:px-8" data-testid="no-access">
        <p className="eyebrow text-text-muted">{t("eyebrow")}</p>
        <h1 className="mt-2 font-display text-[clamp(36px,5vw,56px)] leading-tight text-text-primary">{t("title")}</h1>
        <p className="mt-6 text-body text-text-primary" data-testid="no-access-who">
          {name ? t("signedInAs", { name }) : t("signedIn")}
        </p>
        <p className="mt-3 text-body text-text-secondary">{t("why")}</p>
        <p className="mt-3 text-body text-text-secondary">{t("what")}</p>
        <form method="post" action="/api/auth/logout" className="mt-8">
          <input type="hidden" name="returnTo" value={`/${locale}`} />
          <button
            type="submit"
            className="min-h-11 rounded-pill bg-accent-starlight px-6 py-2 text-small font-medium text-sky-950"
            data-testid="no-access-sign-out"
          >
            {t("signOut")}
          </button>
        </form>
        <p className="mt-3 text-caption text-text-muted">{t("otherAccount")}</p>
        <p className="mt-8 text-small">
          <Link href="/help" className="underline text-text-secondary hover:text-text-primary">
            {t("help")}
          </Link>
        </p>
        {/* AGPL-3.0 section 13: the source is offered to everyone who reaches the app, with or without access. */}
        <p className="mt-3">
          <SourceLink className="text-caption text-text-muted underline underline-offset-4 hover:text-text-secondary" />
        </p>
      </main>
    </div>
  );
}
