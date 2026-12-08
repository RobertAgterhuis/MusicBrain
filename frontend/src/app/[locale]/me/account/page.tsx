// NFR-06 "Your data and account": download everything Sonstellation keeps about the visitor, or delete the account and every row they own.
// Both are plain form posts (work without JavaScript). Server-rendered with the visitor's token; not indexed, never cached.
import type { Metadata } from "next";
import { hasLocale } from "next-intl";
import { getTranslations, setRequestLocale } from "next-intl/server";
import { notFound } from "next/navigation";
import { SiteHeader } from "@/components/SiteHeader";
import { routing } from "@/i18n/routing";
import { localeTag } from "@/lib/format";
import { meApi, pageToken } from "@/lib/me-server";
import { accountOutcome } from "@/lib/vault";

type Params = Promise<{ locale: string }>;
type Search = Promise<{ export?: string | string[]; delete?: string | string[] }>;

const one = (v: string | string[] | undefined) => (Array.isArray(v) ? v[0] : v);
const button = "rounded-pill border border-glass-border px-3 py-1 text-small text-text-primary hover:border-accent-starlight";

export const dynamic = "force-dynamic";

export async function generateMetadata({ params }: { params: Params }): Promise<Metadata> {
  const { locale } = await params;
  if (!hasLocale(routing.locales, locale)) notFound();
  const t = await getTranslations({ locale, namespace: "account" });
  return { title: t("metaTitle"), robots: { index: false, follow: false } };
}

export default async function AccountPage({ params, searchParams }: { params: Params; searchParams: Search }) {
  const { locale } = await params;
  if (!hasLocale(routing.locales, locale)) notFound();
  setRequestLocale(locale);
  const search = await searchParams;
  const t = await getTranslations("account");
  const token = await pageToken();
  const me = token ? (await (await meApi(token)).GET("/api/v1/me", {})).data : undefined;
  const exportOutcome = accountOutcome(one(search.export));
  const deleteOutcome = accountOutcome(one(search.delete));

  return (
    <div className="min-h-screen bg-sky-950">
      <SiteHeader href="/me/account" locale={locale} />
      <main id="main" className="mx-auto max-w-[900px] px-4 pb-16 pt-6 md:px-6 lg:px-8">
        <h1 className="font-display text-h1 text-text-primary">{t("title")}</h1>
        {!me ? (
          <p className="mt-6 text-body text-text-secondary" data-testid="account-signed-out">
            {t("signInFirst")}{" "}
            <a className="underline" href={`/api/auth/login?returnTo=${encodeURIComponent(`/${locale}/me/account`)}`}>
              {t("signIn")}
            </a>
          </p>
        ) : (
          <>
            <p className="mt-3 text-small text-text-secondary" data-testid="account-since">
              {t("since", {
                date: new Intl.DateTimeFormat(localeTag(locale), { dateStyle: "long", timeZone: "UTC" }).format(new Date(me.createdAt)),
              })}{" "}
              {t("keepsNoName")}
            </p>
            <section aria-labelledby="account-export" className="mt-8 rounded-card glass p-4">
              <h2 id="account-export" className="font-display text-h3 text-text-primary">
                {t("exportTitle")}
              </h2>
              <p className="mt-2 text-small text-text-secondary">{t("exportHint")}</p>
              <form method="post" action="/api/me/export" className="mt-3" data-testid="account-export">
                <input type="hidden" name="locale" value={locale} />
                <button type="submit" className={button}>
                  {t("exportButton")}
                </button>
              </form>
              {exportOutcome ? (
                <p role="status" className="mt-2 text-caption text-text-secondary" data-testid="account-export-status">
                  {t(`outcome.${exportOutcome}`)}
                </p>
              ) : null}
            </section>
            <p className="mt-8 text-small">
              <a className="underline text-text-secondary hover:text-text-primary" href={`/${locale}/me/ai`} data-testid="account-ai">
                {t("aiLink")}
              </a>
            </p>
            <section aria-labelledby="account-delete" className="mt-8 rounded-card glass p-4">
              <h2 id="account-delete" className="font-display text-h3 text-text-primary">
                {t("deleteTitle")}
              </h2>
              <p className="mt-2 text-small text-text-secondary">{t("deleteHint")}</p>
              <details className="mt-3" data-testid="account-delete">
                <summary className={`${button} inline-block cursor-pointer`}>{t("deleteOpen")}</summary>
                <form method="post" action="/api/me/delete" className="mt-3 flex flex-col gap-3">
                  <input type="hidden" name="locale" value={locale} />
                  <label className="flex items-start gap-2 text-small text-text-secondary">
                    <input type="checkbox" name="confirm" required className="mt-1" />
                    {t("deleteConfirm")}
                  </label>
                  <div>
                    <button type="submit" className={button}>
                      {t("deleteButton")}
                    </button>
                  </div>
                </form>
              </details>
              {deleteOutcome ? (
                <p
                  role="status"
                  className="mt-2 text-caption text-text-secondary"
                  data-testid="account-delete-status"
                  data-outcome={deleteOutcome}
                >
                  {t(`outcome.${deleteOutcome}`)}
                </p>
              ) : null}
            </section>
          </>
        )}
      </main>
    </div>
  );
}
