// D-49 / D-52 first-run setup (ADR 0018 "Slice 4.2" and "Review of 4.2"): served only while setup is not completed, and only to this
// computer. Another visitor learns that setup is under way and where to finish it; a configuration that keeps setup closed is named, with
// its fix; after completion the page is gone (404). Never cached, never indexed.
import type { Metadata } from "next";
import { hasLocale } from "next-intl";
import { getTranslations, setRequestLocale } from "next-intl/server";
import { headers } from "next/headers";
import { notFound } from "next/navigation";
import { LandingSky } from "@/components/landing/LandingSky";
import { SetupWizard } from "@/components/setup/SetupWizard";
import { Link } from "@/i18n/navigation";
import { routing } from "@/i18n/routing";
import { installationPhase, loadSetupProgress, setupRefusal, type SetupProgress, type SetupRefusal } from "@/lib/setup-server";

export const dynamic = "force-dynamic";

type Params = Promise<{ locale: string }>;

/** What the page shows instead of the wizard; `unreachable` and `starting` are the API's, the rest are refusals. */
type Notice = SetupRefusal | "unreachable" | "starting" | "api_host";

/** Notices with a second paragraph that says how to fix it. */
const WITH_FIX: ReadonlySet<Notice> = new Set(["exposed", "proxy", "forwarded", "no_peer", "host", "api_host"]);

export async function generateMetadata({ params }: { params: Params }): Promise<Metadata> {
  const { locale } = await params;
  if (!hasLocale(routing.locales, locale)) notFound();
  const t = await getTranslations({ locale, namespace: "setup" });
  return { title: t("metaTitle"), robots: { index: false, follow: false } };
}

export default async function SetupPage({ params }: { params: Params }) {
  const { locale } = await params;
  if (!hasLocale(routing.locales, locale)) notFound();
  setRequestLocale(locale);
  const t = await getTranslations("setup");
  const phase = await installationPhase();
  if (phase === "completed") notFound();

  const requestHeaders = await headers();
  let progress: SetupProgress | null = null;
  let notice: Notice | null = phase === "unavailable" ? "starting" : setupRefusal(requestHeaders);
  if (notice === null) {
    try {
      const load = await loadSetupProgress(requestHeaders);
      if (load.kind === "progress") progress = load.progress;
      else if (load.kind === "host") notice = "api_host";
      else if ((await installationPhase()) === "completed") notFound();
      else notice = "remote";
    } catch {
      notice = "unreachable";
    }
  }

  return (
    <div className="relative min-h-screen overflow-hidden bg-sky-950">
      <LandingSky names={false} />
      <main id="main" className="relative mx-auto max-w-[880px] px-4 pb-16 pt-10 md:px-6">
        <p className="eyebrow text-accent-starlight [letter-spacing:0.32em]">{t("eyebrow")}</p>
        <h1 className="mt-3 font-display text-[clamp(40px,6vw,72px)] leading-none text-text-primary">{t("title")}</h1>
        {progress ? (
          <SetupWizard initial={progress} locale={locale} />
        ) : notice === "unreachable" ? (
          <section className="glass-strong mt-8 rounded-panel p-6" data-testid="setup-unreachable">
            <p className="text-body text-text-secondary">{t("unreachable")}</p>
          </section>
        ) : notice === "starting" ? (
          <section className="glass-strong mt-8 rounded-panel p-6" data-testid="setup-starting">
            <p className="text-body text-text-secondary">{t("starting.text")}</p>
            <p className="mt-3 text-body text-text-secondary">{t("starting.reload")}</p>
          </section>
        ) : notice ? (
          <section
            className="glass-strong mt-8 rounded-panel p-6"
            data-testid={`setup-${notice.replace("_", "-")}`}
            aria-labelledby="setup-notice-title"
          >
            <h2 id="setup-notice-title" className="font-display text-[28px] leading-tight text-text-primary">
              {t(`${notice}.title`)}
            </h2>
            <p className="mt-3 text-body text-text-secondary">{t(`${notice}.text`)}</p>
            {WITH_FIX.has(notice) ? <p className="mt-3 text-body text-text-secondary">{t(`${notice}.fix` as "exposed.fix")}</p> : null}
            <p className="mt-4">
              <Link href="/help/administration#setup" className="underline">
                {t("remote.help")}
              </Link>
            </p>
          </section>
        ) : null}
      </main>
    </div>
  );
}
