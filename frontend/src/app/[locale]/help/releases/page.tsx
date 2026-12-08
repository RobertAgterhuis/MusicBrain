// Release notes (D-55, kit rule 12 adapted): read from release.md / release.nl.md (copied into generated/sources.json), newest first.
import type { Metadata } from "next";
import { hasLocale } from "next-intl";
import { getTranslations, setRequestLocale } from "next-intl/server";
import { notFound } from "next/navigation";
import { InlineNodes } from "@/components/help/GuideBody";
import { HelpShell } from "@/components/help/HelpShell";
import { routing } from "@/i18n/routing";
import { loadReleaseNotes, type HelpLocale } from "@/lib/help/content";

type Params = Promise<{ locale: string }>;

export const dynamic = "force-static";

export function generateStaticParams() {
  return routing.locales.map((locale) => ({ locale }));
}

async function resolve(params: Params) {
  const { locale } = await params;
  if (!hasLocale(routing.locales, locale)) notFound();
  return locale as HelpLocale;
}

export async function generateMetadata({ params }: { params: Params }): Promise<Metadata> {
  const locale = await resolve(params);
  const t = await getTranslations({ locale, namespace: "help" });
  return { title: t("metaTitle", { guide: t("guide.releases") }), description: t("releasesSummary") };
}

const MARK = { new: "✦", improved: "▲", fixed: "✔" } as const;

export default async function ReleasesPage({ params }: { params: Params }) {
  const locale = await resolve(params);
  setRequestLocale(locale);
  const t = await getTranslations({ locale, namespace: "help" });
  const tc = await getTranslations({ locale, namespace: "common" });
  const notes = loadReleaseNotes(locale);
  const newTab = tc("newTab");
  const sections = [
    { id: "all-releases", title: t("releases.all"), subs: [] },
    ...notes.releases.map((r) => ({ id: r.anchor, title: r.version, subs: [] })),
  ];
  return (
    <HelpShell locale={locale} slug="releases" title={t("guide.releases")} summary={t("releasesSummary")} sections={sections}>
      <p className="mt-6 text-body text-text-secondary">
        <InlineNodes nodes={notes.intro} newTab={newTab} />
      </p>
      <section id="all-releases" className="help-section help-anchor mt-10">
        <h2 className="mb-4 font-display text-[30px] text-text-primary">{t("releases.all")}</h2>
        <div className="help-table relative overflow-x-auto">
          <table className="w-full border-collapse text-left text-small text-text-secondary" data-testid="releases-table">
            <thead>
              <tr>
                <th scope="col" className="border-b border-glass-border px-3 py-2 font-semibold text-text-primary">
                  {t("releases.version")}
                </th>
                <th scope="col" className="border-b border-glass-border px-3 py-2 font-semibold text-text-primary">
                  {t("releases.date")}
                </th>
                <th scope="col" className="border-b border-glass-border px-3 py-2 font-semibold text-text-primary">
                  {t("releases.highlights")}
                </th>
              </tr>
            </thead>
            <tbody>
              {notes.table.map((row) => (
                <tr key={row.version} className="border-b border-glass-border/60">
                  <th scope="row" className="px-3 py-2 text-left align-top font-semibold text-text-primary">
                    <a
                      href={`#${notes.releases.find((r) => r.version === row.version)?.anchor ?? ""}`}
                      className="underline underline-offset-2"
                    >
                      {row.version}
                    </a>
                  </th>
                  <td className="px-3 py-2 align-top">{row.date}</td>
                  <td className="px-3 py-2 align-top">
                    <InlineNodes nodes={row.highlights} newTab={newTab} />
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </section>
      {notes.releases.map((r) => (
        <section key={r.anchor} id={r.anchor} className="help-section help-anchor mt-12" data-testid="release">
          <h2 className="font-display text-[30px] text-text-primary">{r.version}</h2>
          <p className="mt-1 text-small italic text-text-muted">{r.date}</p>
          <p className="mt-3 text-body text-text-secondary">
            <InlineNodes nodes={r.summary} newTab={newTab} />
          </p>
          {r.groups.map((g) => (
            <div key={g.kind} className="mt-6">
              <h3 className="text-[19px] font-semibold text-text-primary">{t(`releases.group.${g.kind}`)}</h3>
              <ul className="mt-2 flex flex-col gap-2">
                {g.items.map((item, i) => (
                  <li key={i} className="flex gap-3 text-body text-text-secondary">
                    <span aria-hidden="true" className="text-accent-starlight">
                      {MARK[g.kind]}
                    </span>
                    <span>
                      <InlineNodes nodes={item} newTab={newTab} />
                    </span>
                  </li>
                ))}
              </ul>
            </div>
          ))}
        </section>
      ))}
    </HelpShell>
  );
}
