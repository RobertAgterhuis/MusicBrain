"use client";
// D-56: setup may be finished while Wikimedia and Discogs are still imported. Every visitor then sees this slim notice on every page: what
// is still being added, in words, and that the app can be used already. It goes away by itself when the imports end, and can be closed
// for the browser session. A visitor never sees progress, job names or errors here; an administrator gets a link to the "Source data"
// card, which has them. The status region is always in the page and fixed over it, so the notice appearing moves nothing (no layout
// shift) and is announced politely.
import { useCallback, useSyncExternalStore } from "react";
import { useFormatter, useLocale, useTranslations } from "next-intl";
import { useAdditions } from "@/components/useAdditions";
import { can } from "@/lib/access";
import type { AdditionSource } from "@/lib/additions";
import { useAccount } from "@/lib/use-account";

const DISMISSED_KEY = "sonstellation.additions.dismissed";
const DISMISSED_EVENT = "sonstellation:additions-dismissed";

function readDismissed(): boolean {
  try {
    return window.sessionStorage.getItem(DISMISSED_KEY) === "1";
  } catch {
    return false; // storage refused (private mode, policy): the notice just shows again on the next page
  }
}

function subscribeDismissed(listener: () => void): () => void {
  window.addEventListener(DISMISSED_EVENT, listener);
  return () => window.removeEventListener(DISMISSED_EVENT, listener);
}

export function AdditionsNotice() {
  const sources = useAdditions();
  const account = useAccount();
  const dismissed = useSyncExternalStore(subscribeDismissed, readDismissed, () => false);
  const dismiss = useCallback(() => {
    try {
      window.sessionStorage.setItem(DISMISSED_KEY, "1");
    } catch {
      // see readDismissed
    }
    window.dispatchEvent(new Event(DISMISSED_EVENT));
  }, []);
  return (
    <AdditionsNoticeView
      sources={sources}
      // D-60: the link leads to the "Source data" card, which is for whoever may run data updates.
      admin={account?.signedIn === true && can(account.rights, "run-data-updates")}
      dismissed={dismissed}
      onDismiss={dismiss}
    />
  );
}

export function AdditionsNoticeView({
  sources,
  admin,
  dismissed,
  onDismiss,
}: {
  sources: readonly AdditionSource[];
  admin: boolean;
  dismissed: boolean;
  onDismiss: () => void;
}) {
  const t = useTranslations("additions");
  const format = useFormatter();
  const locale = useLocale();
  const shown = sources.length > 0 && !dismissed;
  return (
    // Phones: under the one-row header (the bottom holds the sheet); from md: bottom left, clear of the side panel.
    <div
      role="status"
      className="pointer-events-none fixed inset-x-3 top-[4.25rem] z-30 flex justify-center md:inset-x-auto md:bottom-4 md:left-4 md:top-auto md:justify-start print:hidden"
      data-testid="additions-notice"
      data-sources={shown ? sources.join(" ") : undefined}
    >
      {shown ? (
        <div className="glass-strong pointer-events-auto flex max-w-[30rem] items-start gap-3 rounded-card py-2 pl-4 pr-2 text-small text-text-secondary">
          <svg aria-hidden="true" width="16" height="16" viewBox="0 0 24 24" className="mt-0.5 shrink-0 text-accent-starlight">
            <path fill="currentColor" d="M12 0c.6 6.4 5 11 12 12-7 1-11.4 5.6-12 12-.6-6.4-5-11-12-12 7-1 11.4-5.6 12-12Z" />
          </svg>
          <p className="min-w-0 py-1">
            <span className="text-text-primary">{t("adding", { list: format.list(sources.map((s) => t(`what.${s}`))) })}</span>{" "}
            {t("usable")}
            {admin ? (
              <>
                {" "}
                <a href={`/${locale}/admin#source-data`} className="text-accent-starlight underline" data-testid="additions-admin-link">
                  {t("progress")}
                </a>
              </>
            ) : null}
          </p>
          <button
            type="button"
            onClick={onDismiss}
            className="grid size-11 shrink-0 place-items-center rounded-full text-text-secondary hover:text-text-primary md:size-9"
            data-testid="additions-dismiss"
          >
            <svg aria-hidden="true" width="14" height="14" viewBox="0 0 14 14" fill="none" stroke="currentColor" strokeWidth="1.6">
              <path d="M2 2l10 10M12 2L2 12" />
            </svg>
            <span className="sr-only">{t("dismiss")}</span>
          </button>
        </div>
      ) : null}
    </div>
  );
}
