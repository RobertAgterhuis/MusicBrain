// FR-111 / ADR 0011 §5 "AI and your notes": per scope, whether the AI may use the visitor's own content when they ask for a route's story.
// Plain explanation (what is sent, to which provider, how it is kept, how to withdraw), off by default, one form post per scope (works without
// JavaScript). Server-rendered with the visitor's token; not indexed, never cached.
import type { Metadata } from "next";
import { hasLocale } from "next-intl";
import { getTranslations, setRequestLocale } from "next-intl/server";
import { notFound } from "next/navigation";
import { SiteHeader } from "@/components/SiteHeader";
import { routing } from "@/i18n/routing";
import { consentOutcome, isConsentScope } from "@/lib/consent";
import { localeTag } from "@/lib/format";
import { meApi, pageToken } from "@/lib/me-server";

type Params = Promise<{ locale: string }>;
type Search = Promise<{ consent?: string | string[] }>;

const one = (v: string | string[] | undefined) => (Array.isArray(v) ? v[0] : v);
const button = "rounded-pill border border-glass-border px-3 py-1 text-small text-text-primary hover:border-accent-starlight";

export const dynamic = "force-dynamic";

export async function generateMetadata({ params }: { params: Params }): Promise<Metadata> {
  const { locale } = await params;
  if (!hasLocale(routing.locales, locale)) notFound();
  const t = await getTranslations({ locale, namespace: "consent" });
  return { title: t("metaTitle"), robots: { index: false, follow: false } };
}

export default async function ConsentPage({ params, searchParams }: { params: Params; searchParams: Search }) {
  const { locale } = await params;
  if (!hasLocale(routing.locales, locale)) notFound();
  setRequestLocale(locale);
  const t = await getTranslations("consent");
  const outcome = consentOutcome(one((await searchParams).consent));
  const token = await pageToken();
  const overview = token ? await (await meApi(token)).GET("/api/v1/me/consents", {}).catch(() => null) : null;
  const data = overview?.data;
  const date = (iso: string) =>
    new Intl.DateTimeFormat(localeTag(locale), { dateStyle: "long", timeStyle: "short", timeZone: "UTC" }).format(new Date(iso));
  const provider = data && (data.provider === "anthropic" || data.provider === "openai-compatible") ? data.provider : "anthropic";

  return (
    <div className="min-h-screen bg-sky-950">
      <SiteHeader href="/me/ai" locale={locale} />
      <main id="main" className="mx-auto max-w-[900px] px-4 pb-16 pt-6 md:px-6 lg:px-8">
        <h1 className="font-display text-h1 text-text-primary">{t("title")}</h1>
        <p className="mt-3 max-w-[70ch] text-body text-text-secondary">{t("intro")}</p>
        {outcome ? (
          <p role="status" className="mt-4 text-small text-text-primary" data-testid="consent-outcome" data-outcome={outcome}>
            {t(`outcome.${outcome}`)}
          </p>
        ) : null}
        {!token ? (
          <p className="mt-6 text-body text-text-secondary" data-testid="consent-signed-out">
            {t("signInFirst")}{" "}
            <a className="underline" href={`/api/auth/login?returnTo=${encodeURIComponent(`/${locale}/me/ai`)}`}>
              {t("signIn")}
            </a>
          </p>
        ) : !data ? (
          <p className="mt-6 text-body text-text-secondary" role="alert">
            {t("unavailable")}
          </p>
        ) : (
          <>
            <p className="mt-6 text-small text-text-secondary" data-testid="consent-provider">
              {t("provider", { provider: t(`providerName.${provider}`) })}
            </p>
            {!data.providerDpaConfirmed ? (
              <p className="mt-3 rounded-card border border-glass-border p-3 text-small text-text-primary" data-testid="consent-inactive">
                {t("inactive")}
              </p>
            ) : null}
            <ul className="mt-6 space-y-4" data-testid="consent-scopes">
              {data.scopes
                .filter((s) => isConsentScope(s.scope))
                .map((s) => {
                  const scope = s.scope as "notes" | "personalLinks";
                  const state =
                    s.active && s.grantedAt
                      ? t("on", { date: date(s.grantedAt) })
                      : s.revokedAt
                        ? t("offSince", { date: date(s.revokedAt) })
                        : t("off");
                  return (
                    <li
                      key={scope}
                      className="rounded-card glass p-4"
                      data-testid={`consent-${scope}`}
                      data-active={s.active ? "true" : "false"}
                    >
                      <h2 id={`consent-${scope}-title`} className="font-display text-h3 text-text-primary">
                        {t(`scope.${scope}.title`)}
                      </h2>
                      <p className="mt-2 text-small text-text-secondary">{t(`scope.${scope}.what`)}</p>
                      <p className="mt-2 text-small text-text-primary" data-testid={`consent-${scope}-state`}>
                        {state}
                      </p>
                      <form method="post" action="/api/me/consents" className="mt-3">
                        <input type="hidden" name="locale" value={locale} />
                        <input type="hidden" name="scope" value={scope} />
                        <input type="hidden" name="action" value={s.active ? "revoke" : "grant"} />
                        <button
                          type="submit"
                          className={button}
                          aria-describedby={`consent-${scope}-title`}
                          data-testid={`consent-${scope}-toggle`}
                        >
                          {s.active ? t("revoke") : t("grant")}
                        </button>
                      </form>
                    </li>
                  );
                })}
            </ul>
            <p className="mt-6 max-w-[70ch] text-small text-text-secondary">{t("how")}</p>
            <p className="mt-2 max-w-[70ch] text-small text-text-secondary">{t("thirdParties")}</p>
          </>
        )}
        <p className="mt-8 text-small">
          <a className="underline text-text-secondary hover:text-text-primary" href={`/${locale}/me/account`}>
            {t("back")}
          </a>
        </p>
      </main>
    </div>
  );
}
