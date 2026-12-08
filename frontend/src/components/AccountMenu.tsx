"use client";
// FR-090: sign in / signed in as … / admin / sign out, in the site header on every page. The status comes from GET /api/account after the
// page has loaded, so static pages stay static; until it arrives the slot stays empty (no wrong state flashes).
import { useLocale, useTranslations } from "next-intl";
import { can, hasAdminRight } from "@/lib/access";
import { useAccount } from "@/lib/use-account";
import { headerReturnTo } from "@/lib/wall";

/** `bar`: the desktop header row; `menu`: stacked items with 44 px targets in the phone header's menu (design 07). */
export function AccountMenu({ variant = "bar" }: { variant?: "bar" | "menu" }) {
  const t = useTranslations("account");
  const menu = variant === "menu";
  const item = menu
    ? "flex min-h-11 items-center rounded-card px-3 text-body text-text-primary hover:bg-glass-fill"
    : "rounded-pill px-3 py-1 text-text-secondary hover:text-text-primary";
  const locale = useLocale();
  const status = useAccount();

  if (!status) return <div className={menu ? "min-h-11" : "min-w-[72px]"} data-testid="account" data-state="loading" aria-hidden="true" />;

  // The page to return to after sign-in; only read in the browser (the status is never known during the server render). Behind the
  // sign-in wall (D-58) a visitor without a session sees this link on the open pages only: help, a shared map, the sign-in screen.
  const here = headerReturnTo(window.location.pathname, window.location.search);
  if (!status.signedIn) {
    return (
      <div data-testid="account" data-state="signedOut" className={menu ? "flex flex-col" : "shrink-0"}>
        {/* A plain link (GET), so the CSP form-action rule never has to allow the identity provider. */}
        <a
          href={`/api/auth/login?returnTo=${encodeURIComponent(here)}`}
          className={
            menu ? item : "rounded-pill border border-glass-border px-3 py-1 text-small text-text-primary hover:border-accent-starlight"
          }
          data-testid="account-sign-in"
        >
          {t("signIn")}
        </a>
      </div>
    );
  }

  return (
    <div
      data-testid="account"
      data-state="signedIn"
      className={menu ? "flex flex-col gap-1" : "flex shrink-0 items-center gap-2 text-small"}
    >
      <span
        className={menu ? "truncate px-3 py-1 text-caption text-text-muted" : "hidden max-w-[22ch] truncate text-text-secondary lg:inline"}
        data-testid="account-name"
      >
        {status.name ? t("signedInAs", { name: status.name }) : t("signedIn")}
      </span>
      {/* D-60: the entries follow the user list. Without access (the open pages show the header too) only the name and sign-out. */}
      {status.hasAccess ? (
        <>
          <a href={`/${locale}/me/maps`} className={item} data-testid="account-maps">
            {t("myMaps")}
          </a>
          <a href={`/${locale}/me/account`} className={item} data-testid="account-data">
            {t("myData")}
          </a>
        </>
      ) : null}
      {hasAdminRight(status.rights) ? (
        <a href={`/${locale}/admin`} className={item} data-testid="account-admin">
          {t("admin")}
        </a>
      ) : null}
      {can(status.rights, "manage-users") ? (
        <a href={`/${locale}/admin/users`} className={item} data-testid="account-users">
          {t("users")}
        </a>
      ) : null}
      <form method="post" action="/api/auth/logout">
        <input type="hidden" name="returnTo" value={`/${locale}`} />
        <button
          type="submit"
          className={
            menu
              ? `${item} w-full text-left`
              : "rounded-pill border border-glass-border px-3 py-1 text-text-primary hover:border-accent-starlight"
          }
          data-testid="account-sign-out"
        >
          {t("signOut")}
        </button>
      </form>
    </div>
  );
}
