"use client";
// FR-090: sign in / signed in as … / admin / sign out, in the site header on every page. The status comes from GET /api/account after the
// page has loaded, so static pages stay static; until it arrives the slot stays empty (no wrong state flashes).
import { useEffect, useState } from "react";
import { useLocale, useTranslations } from "next-intl";
import { isAccountStatus, type AccountStatus } from "@/lib/auth/account";

export function AccountMenu() {
  const t = useTranslations("account");
  const locale = useLocale();
  // The page to return to after sign-in is read together with the status, once the page runs in the browser.
  const [state, setState] = useState<{ status: AccountStatus; here: string } | null>(null);

  useEffect(() => {
    const controller = new AbortController();
    const settle = (status: AccountStatus) => setState({ status, here: window.location.pathname + window.location.search });
    fetch("/api/account", { cache: "no-store", signal: controller.signal })
      .then((r) => (r.ok ? r.json() : null))
      .then((body: unknown) => settle(isAccountStatus(body) ? body : { signedIn: false }))
      .catch(() => {
        if (!controller.signal.aborted) settle({ signedIn: false });
      });
    return () => controller.abort();
  }, []);

  if (!state) return <div className="min-w-[72px]" data-testid="account" data-state="loading" aria-hidden="true" />;

  const { status, here } = state;
  if (!status.signedIn) {
    return (
      <div data-testid="account" data-state="signedOut" className="shrink-0">
        {/* A plain link (GET), so the CSP form-action rule never has to allow the identity provider. */}
        <a
          href={`/api/auth/login?returnTo=${encodeURIComponent(here)}`}
          className="rounded-pill border border-glass-border px-3 py-1 text-small text-text-primary hover:border-accent-starlight"
          data-testid="account-sign-in"
        >
          {t("signIn")}
        </a>
      </div>
    );
  }

  return (
    <div data-testid="account" data-state="signedIn" className="flex shrink-0 items-center gap-2 text-small">
      <span className="hidden max-w-[22ch] truncate text-text-secondary lg:inline" data-testid="account-name">
        {status.name ? t("signedInAs", { name: status.name }) : t("signedIn")}
      </span>
      <a
        href={`/${locale}/me/maps`}
        className="rounded-pill px-3 py-1 text-text-secondary hover:text-text-primary"
        data-testid="account-maps"
      >
        {t("myMaps")}
      </a>
      {status.isAdmin ? (
        <a
          href={`/${locale}/admin`}
          className="rounded-pill px-3 py-1 text-text-secondary hover:text-text-primary"
          data-testid="account-admin"
        >
          {t("admin")}
        </a>
      ) : null}
      <form method="post" action="/api/auth/logout">
        <input type="hidden" name="returnTo" value={`/${locale}`} />
        <button
          type="submit"
          className="rounded-pill border border-glass-border px-3 py-1 text-text-primary hover:border-accent-starlight"
          data-testid="account-sign-out"
        >
          {t("signOut")}
        </button>
      </form>
    </div>
  );
}
