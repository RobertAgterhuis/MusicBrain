// D-60 (ADR 0021): the screen "Users and rights" — who may use this Sonstellation and in which role, invitations, and the rights
// matrix (read-only: rule rights-matrix-v1 lives in the API). For whoever has the right `manage-users`; the API decides, this page
// only shows its answer. Server-rendered with the caller's own token, not indexed, never cached.
import type { Metadata } from "next";
import { hasLocale } from "next-intl";
import { getTranslations, setRequestLocale } from "next-intl/server";
import { headers } from "next/headers";
import { notFound } from "next/navigation";
import { InviteForm } from "@/components/admin/users/InviteForm";
import { UserRow } from "@/components/admin/users/UserRow";
import { SiteHeader } from "@/components/SiteHeader";
import { Link } from "@/i18n/navigation";
import { routing } from "@/i18n/routing";
import { adminApi } from "@/lib/admin-server";
import { accessToken, getSession } from "@/lib/auth/session";
import { clientIpHeader } from "@/lib/client-ip";
import { localeTag } from "@/lib/format";
import { matrixRows, type UserList } from "@/lib/users";

type Params = Promise<{ locale: string }>;

export const dynamic = "force-dynamic";

export async function generateMetadata({ params }: { params: Params }): Promise<Metadata> {
  const { locale } = await params;
  if (!hasLocale(routing.locales, locale)) notFound();
  const t = await getTranslations({ locale, namespace: "users" });
  return { title: t("metaTitle"), robots: { index: false, follow: false } };
}

type View = { state: "ready"; list: UserList } | { state: "forbidden" | "unavailable" | "signedOut" };

async function load(): Promise<View> {
  const token = accessToken(await getSession());
  if (!token) return { state: "signedOut" };
  try {
    const { data, response } = await adminApi(token, clientIpHeader(await headers())).GET("/api/v1/admin/users");
    if (response.status === 401) return { state: "signedOut" };
    if (response.status === 403) return { state: "forbidden" };
    return data ? { state: "ready", list: data } : { state: "unavailable" };
  } catch {
    return { state: "unavailable" };
  }
}

export default async function UsersPage({ params }: { params: Params }) {
  const { locale } = await params;
  if (!hasLocale(routing.locales, locale)) notFound();
  setRequestLocale(locale);
  const t = await getTranslations("users");
  const when = new Intl.DateTimeFormat(localeTag(locale), { dateStyle: "medium", timeStyle: "short", timeZone: "UTC" });
  const view = await load();

  return (
    <div className="min-h-screen bg-sky-950">
      <SiteHeader href="/admin/users" locale={locale} />
      <main id="main" className="mx-auto max-w-[1200px] px-4 pb-16 pt-6 md:px-6 lg:px-8">
        <p className="eyebrow text-text-muted">
          <Link href="/admin" className="underline hover:text-text-secondary">
            {t("eyebrow")}
          </Link>
        </p>
        <h1 className="mt-2 font-display text-[clamp(36px,5vw,56px)] leading-tight text-text-primary">{t("title")}</h1>

        {view.state === "forbidden" ? (
          <section className="mt-6 max-w-2xl" aria-labelledby="forbidden-title">
            <h2 id="forbidden-title" className="text-body text-text-primary">
              {t("forbiddenTitle")}
            </h2>
            <p className="mt-2 text-body text-text-secondary" data-testid="forbidden">
              {t("forbiddenIntro")}
            </p>
          </section>
        ) : view.state !== "ready" ? (
          <p className="mt-6 text-body text-text-secondary" role="alert" data-testid="users-unavailable">
            {t(view.state === "signedOut" ? "signedOut" : "unavailable")}
          </p>
        ) : (
          <Ready list={view.list} format={(at) => when.format(new Date(at))} />
        )}
      </main>
    </div>
  );
}

async function Ready({ list, format }: { list: UserList; format: (at: string) => string }) {
  const t = await getTranslations("users");
  const matrix = matrixRows(list);
  return (
    <>
      <p className="mt-4 max-w-3xl text-body text-text-secondary">{t("intro")}</p>

      <section aria-labelledby="invite-title" className="mt-8">
        <h2 id="invite-title" className="eyebrow text-text-muted">
          {t("invite.title")}
        </h2>
        <p className="mt-2 max-w-3xl text-caption text-text-secondary">
          {t(list.createsAccounts ? "invite.intro" : "invite.introProvider")}
        </p>
        <div className="mt-4">
          <InviteForm createsAccounts={list.createsAccounts} />
        </div>
      </section>

      <section aria-labelledby="list-title" className="mt-10">
        <h2 id="list-title" className="eyebrow text-text-muted">
          {t("list.title")}
        </h2>
        {/* Scrolls sideways on a phone: focusable and named, so a keyboard can scroll it too (axe scrollable-region-focusable). */}
        <div className="mt-3 overflow-x-auto rounded-panel glass" tabIndex={0} role="region" aria-labelledby="list-title">
          <table className="w-full min-w-[980px] text-left text-small" data-testid="users">
            <caption className="sr-only">{t("list.caption", { count: list.users.length })}</caption>
            <thead className="text-caption text-text-muted">
              <tr>
                {(["address", "status", "role", "account", "invited", "actions"] as const).map((column) => (
                  <th key={column} scope="col" className="px-4 py-2 font-normal">
                    {t(`list.columns.${column}`)}
                  </th>
                ))}
              </tr>
            </thead>
            <tbody>
              {list.users.map((user) => (
                <UserRow key={user.id} user={user} createsAccounts={list.createsAccounts} invitedAt={format(user.createdAt)} />
              ))}
            </tbody>
          </table>
        </div>
        <p className="mt-2 text-caption text-text-muted">{t("list.timeZoneNote")}</p>
      </section>

      <section aria-labelledby="matrix-title" className="mt-10">
        <h2 id="matrix-title" className="eyebrow text-text-muted">
          {t("matrix.title")}
        </h2>
        <p className="mt-2 max-w-3xl text-caption text-text-secondary">{t("matrix.intro")}</p>
        <div className="mt-3 overflow-x-auto rounded-panel glass" tabIndex={0} role="region" aria-labelledby="matrix-title">
          <table className="w-full text-left text-small" data-testid="rights-matrix">
            <caption className="sr-only">{t("matrix.caption")}</caption>
            <thead className="text-caption text-text-muted">
              <tr>
                <th scope="col" className="px-4 py-2 font-normal">
                  {t("matrix.right")}
                </th>
                {matrix.roles.map((role) => (
                  <th key={role} scope="col" className="px-4 py-2 font-normal">
                    {t(`roles.${role}`)}
                  </th>
                ))}
              </tr>
            </thead>
            <tbody>
              {matrix.rows.map((row) => (
                <tr key={row.right} className="border-t border-glass-border text-text-secondary" data-right={row.right}>
                  <th scope="row" className="px-4 py-2 font-normal text-text-primary">
                    {t(`rights.${row.right}`)}
                  </th>
                  {row.allowed.map((allowed, index) => (
                    <td key={matrix.roles[index]} className="px-4 py-2" data-role={matrix.roles[index]} data-allowed={allowed}>
                      <span aria-hidden="true">{allowed ? "✓" : "—"}</span>
                      <span className="sr-only">{t(allowed ? "matrix.yes" : "matrix.no")}</span>
                    </td>
                  ))}
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </section>
    </>
  );
}
