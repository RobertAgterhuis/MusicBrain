// FR-110 admin screen: AI settings, write-only keys for external services and the change log. Server-rendered with the admin's token
// (ADR 0004: access checked in the UI, by the API policy and again in the application layer). Not indexed, never cached.
import type { Metadata } from "next";
import { hasLocale } from "next-intl";
import { getTranslations, setRequestLocale } from "next-intl/server";
import { notFound } from "next/navigation";
import { CredentialRow } from "@/components/admin/CredentialRow";
import { AutoRefresh } from "@/components/admin/AutoRefresh";
import { DatabaseCard } from "@/components/admin/DatabaseCard";
import { DeletionRow } from "@/components/admin/DeletionRow";
import { SourceDataCard } from "@/components/admin/SourceDataCard";
import { CREDENTIAL_KINDS, type CredentialKind } from "@/lib/admin-kinds";
import { SettingsForm } from "@/components/admin/SettingsForm";
import { SiteHeader } from "@/components/SiteHeader";
import { HelpLink } from "@/components/help/HelpLink";
import { routing } from "@/i18n/routing";
import { can } from "@/lib/access";
import { isAuditAction } from "@/lib/admin-sections";
import { parseSources, withChoice } from "@/lib/admin-ops";
import { loadAdminView, type AuditEntry } from "@/lib/admin-server";
import { authEnv } from "@/lib/auth/session";
import { localeTag } from "@/lib/format";

type Params = Promise<{ locale: string }>;
type Search = Promise<Record<string, string | string[] | undefined>>;

export const dynamic = "force-dynamic";

export async function generateMetadata({ params }: { params: Params }): Promise<Metadata> {
  const { locale } = await params;
  if (!hasLocale(routing.locales, locale)) notFound();
  const t = await getTranslations({ locale, namespace: "admin" });
  return { title: t("metaTitle"), robots: { index: false, follow: false } };
}

export default async function AdminPage({ params, searchParams }: { params: Params; searchParams: Search }) {
  const { locale } = await params;
  const chosen = parseSources((await searchParams).sources);
  if (!hasLocale(routing.locales, locale)) notFound();
  setRequestLocale(locale);
  const t = await getTranslations("admin");
  const here = `/${locale}/admin`;
  const when = new Intl.DateTimeFormat(localeTag(locale), { dateStyle: "medium", timeStyle: "short", timeZone: "UTC" });
  const view = authEnv() ? await loadAdminView(chosen) : null;
  // The keys belong to the settings section: shown only with the settings, and only when the API answered.
  const credentials = view?.state === "ready" && view.settings ? (view.credentials ?? null) : null;

  return (
    <div className="min-h-screen bg-sky-950">
      <SiteHeader href="/admin" locale={locale} />
      <main id="main" className="mx-auto max-w-[1100px] px-4 pb-16 pt-6 md:px-6 lg:px-8">
        <p className="eyebrow text-text-muted">{t("eyebrow")}</p>
        <div className="mt-2 flex flex-wrap items-end justify-between gap-4">
          <div className="flex items-center gap-4">
            <h1 className="font-display text-[clamp(36px,5vw,56px)] leading-tight text-text-primary">{t("title")}</h1>
            <HelpLink guide="administration" section="ai-settings" topic="admin" />
          </div>
          {view && view.state !== "signedOut" ? (
            <form method="post" action="/api/auth/logout" className="flex items-center gap-3 text-small text-text-secondary">
              <span data-testid="signed-in-as">{t("signedInAs", { name: view.session.name ?? view.session.sub })}</span>
              <input type="hidden" name="returnTo" value={`/${locale}`} />
              <button type="submit" className="rounded-pill border border-glass-border px-4 py-1.5 text-text-primary">
                {t("signOut")}
              </button>
            </form>
          ) : null}
        </div>

        {!view ? (
          <p className="mt-6 text-body text-text-secondary">{t("notConfigured")}</p>
        ) : view.state === "signedOut" ? (
          <section className="mt-6 max-w-2xl" aria-labelledby="sign-in-title">
            <h2 id="sign-in-title" className="text-body text-text-primary">
              {t("signInTitle")}
            </h2>
            <p className="mt-2 text-body text-text-secondary">{t("signInIntro")}</p>
            {/* A plain link (GET), so the CSP form-action rule never has to allow the identity provider. */}
            <a
              href={`/api/auth/login?returnTo=${encodeURIComponent(here)}`}
              className="mt-4 inline-block rounded-pill bg-accent-starlight px-5 py-2 text-small font-medium text-sky-950"
              data-testid="sign-in"
            >
              {t("signIn")}
            </a>
          </section>
        ) : view.state === "forbidden" ? (
          <section className="mt-6 max-w-2xl" aria-labelledby="forbidden-title">
            <h2 id="forbidden-title" className="text-body text-text-primary">
              {t("forbiddenTitle")}
            </h2>
            <p className="mt-2 text-body text-text-secondary" data-testid="forbidden">
              {t("forbiddenIntro")}
            </p>
          </section>
        ) : view.state === "unavailable" ? (
          <p className="mt-6 text-body text-text-secondary" role="alert">
            {t("unavailable")}
          </p>
        ) : (
          // D-60: only the sections this person's rights include (lib/admin-sections.ts); `undefined` = not theirs, so not shown.
          <>
            {can(view.rights, "manage-users") ? (
              <section aria-labelledby="users-title" className="mt-8" data-testid="users-link-section">
                <h2 id="users-title" className="eyebrow text-text-muted">
                  {t("users.title")}
                </h2>
                <p className="mt-2 max-w-3xl text-caption text-text-secondary">{t("users.intro")}</p>
                <a
                  href={`/${locale}/admin/users`}
                  className="mt-3 inline-block rounded-pill border border-glass-border px-4 py-1.5 text-small text-text-primary hover:border-accent-starlight"
                  data-testid="users-link"
                >
                  {t("users.open")}
                </a>
              </section>
            ) : null}

            {view.settings === undefined ? null : view.settings === null ? (
              <p className="mt-8 text-body text-text-secondary" role="alert" data-testid="settings-unavailable">
                {t("unavailable")}
              </p>
            ) : (
              <section aria-labelledby="settings-title" className="mt-8">
                <h2 id="settings-title" className="eyebrow text-text-muted">
                  {t("settings.title")}
                </h2>
                <p className="mt-2 text-caption text-text-secondary" data-testid="settings-last-change">
                  {view.settings.version === 0 || !view.settings.updatedAt
                    ? t("settings.never")
                    : t("settings.lastChange", {
                        when: when.format(new Date(view.settings.updatedAt)),
                        who: view.settings.updatedBy ?? "?",
                      })}
                </p>
                <div className="mt-4 rounded-panel glass p-5">
                  <SettingsForm settings={view.settings} />
                </div>
              </section>
            )}

            {credentials ? (
              <section aria-labelledby="credentials-title" className="mt-10">
                <h2 id="credentials-title" className="eyebrow text-text-muted">
                  {t("credentials.title")}
                </h2>
                <p className="mt-2 max-w-3xl text-caption text-text-secondary">{t("credentials.intro")}</p>
                <ul className="mt-4 grid gap-3 md:grid-cols-2">
                  {CREDENTIAL_KINDS.map((kind: CredentialKind) => {
                    const c = credentials.find((x) => x.kind === kind);
                    const detail = c?.isSet
                      ? [
                          c.hint ? t("credentials.hint", { hint: c.hint }) : null,
                          c.updatedAt
                            ? t("credentials.setBy", { when: when.format(new Date(c.updatedAt)), who: c.updatedBy ?? "?" })
                            : null,
                        ]
                          .filter(Boolean)
                          .join(" · ")
                      : null;
                    return (
                      <CredentialRow key={`${kind}-${c?.updatedAt ?? "none"}`} kind={kind} isSet={c?.isSet ?? false} detail={detail} />
                    );
                  })}
                </ul>
              </section>
            ) : null}

            {/* One refresh loop for both cards while a job chain is unfinished. */}
            <AutoRefresh active={Boolean(view.dataStatus?.chainRunning || view.database?.chainRunning)} />

            {view.dataStatus === undefined ? null : (
              <section aria-labelledby="source-data-title" className="mt-10" id="source-data">
                <div className="flex items-center gap-3">
                  <h2 id="source-data-title" className="eyebrow text-text-muted">
                    {t("dataStatus.title")}
                  </h2>
                  <HelpLink guide="administration" section="data-updates" topic="adminDataUpdates" />
                </div>
                <p className="mt-2 max-w-3xl text-caption text-text-secondary">{t("dataStatus.intro")}</p>
                {view.dataStatus ? (
                  <SourceDataCard status={withChoice(view.dataStatus, chosen)} now={new Date().toISOString()} />
                ) : (
                  <p className="mt-3 text-small text-text-secondary" role="alert" data-testid="source-data-unavailable">
                    {t("dataStatus.unavailable")}
                  </p>
                )}
              </section>
            )}

            {view.database === undefined ? null : (
              <section aria-labelledby="database-title" className="mt-10" id="database">
                <div className="flex items-center gap-3">
                  <h2 id="database-title" className="eyebrow text-text-muted">
                    {t("maintenance.title")}
                  </h2>
                  <HelpLink guide="administration" section="maintenance" topic="adminMaintenance" />
                </div>
                <p className="mt-2 max-w-3xl text-caption text-text-secondary">{t("maintenance.intro")}</p>
                {view.database ? (
                  <DatabaseCard status={view.database} />
                ) : (
                  <p className="mt-3 text-small text-text-secondary" role="alert" data-testid="database-unavailable">
                    {t("maintenance.unavailable")}
                  </p>
                )}
              </section>
            )}

            {view.deletions === undefined ? null : (
              <section aria-labelledby="deletions-title" className="mt-10">
                <h2 id="deletions-title" className="eyebrow text-text-muted">
                  {t("deletions.title")}
                </h2>
                <p className="mt-2 max-w-3xl text-caption text-text-secondary">{t("deletions.intro")}</p>
                {view.deletions === null ? (
                  <p className="mt-3 text-small text-text-secondary" role="alert">
                    {t("unavailable")}
                  </p>
                ) : view.deletions.length === 0 ? (
                  <p className="mt-3 text-small text-text-secondary" data-testid="no-account-deletions">
                    {t("deletions.none")}
                  </p>
                ) : (
                  <ul className="mt-3 flex flex-col gap-2">
                    {view.deletions.map((d) => (
                      <DeletionRow
                        key={d.id}
                        id={d.id}
                        issuer={d.issuer}
                        subject={d.subject}
                        deletedAt={when.format(new Date(d.deletedAt))}
                      />
                    ))}
                  </ul>
                )}
              </section>
            )}

            {view.audit === undefined ? null : (
              <section aria-labelledby="audit-title" className="mt-10">
                <h2 id="audit-title" className="eyebrow text-text-muted">
                  {t("audit.title")}
                </h2>
                {view.audit === null ? (
                  <p className="mt-3 text-small text-text-secondary" role="alert">
                    {t("unavailable")}
                  </p>
                ) : (
                  <AuditTable entries={view.audit} format={(at) => when.format(new Date(at))} />
                )}
                <p className="mt-2 text-caption text-text-muted">{t("timeZoneNote")}</p>
              </section>
            )}
          </>
        )}
      </main>
    </div>
  );
}

async function AuditTable({ entries, format }: { entries: AuditEntry[]; format: (at: string) => string }) {
  const t = await getTranslations("admin.audit");
  if (entries.length === 0) return <p className="mt-3 text-small text-text-secondary">{t("empty")}</p>;
  return (
    // Scrolls sideways on a phone: focusable and named, so a keyboard can scroll it too (axe scrollable-region-focusable).
    <div className="mt-3 overflow-x-auto rounded-panel glass" tabIndex={0} role="region" aria-label={t("title")}>
      <table className="w-full text-left text-small" data-testid="audit">
        <thead className="text-caption text-text-muted">
          <tr>
            <th scope="col" className="px-4 py-2 font-normal">
              {t("when")}
            </th>
            <th scope="col" className="px-4 py-2 font-normal">
              {t("who")}
            </th>
            <th scope="col" className="px-4 py-2 font-normal">
              {t("what")}
            </th>
            <th scope="col" className="px-4 py-2 font-normal">
              {t("change")}
            </th>
          </tr>
        </thead>
        <tbody>
          {entries.map((e) => (
            <tr key={e.id} className="border-t border-glass-border text-text-secondary">
              <td className="whitespace-nowrap px-4 py-2 tabular">{format(e.at)}</td>
              <td className="px-4 py-2">{e.actor}</td>
              <td className="px-4 py-2">
                {isAuditAction(e.action) ? t(`actions.${e.action}`) : <code>{e.action}</code>} · <code>{e.target}</code>
              </td>
              <td className="px-4 py-2">
                {e.action === "data_update_requested" && e.newValue ? (
                  <code>{e.newValue}</code>
                ) : e.action === "setting_changed" ? (
                  <>
                    <code>{e.oldValue ?? "—"}</code> → <code>{e.newValue ?? "—"}</code>
                  </>
                ) : (
                  <span className="text-text-muted">{t("hidden")}</span>
                )}
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}
