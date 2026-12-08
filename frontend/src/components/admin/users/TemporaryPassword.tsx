"use client";
// D-60: the temporary password of a new invitation, shown once. It lives only in the state of the page that asked for it (the server
// action's answer): leaving or reloading the page loses it, and nothing can show it again — only "New temporary password" makes another.
import { useTranslations } from "next-intl";

export function TemporaryPassword({ email, password }: { email: string | null; password: string }) {
  const t = useTranslations("users.password");
  return (
    <div className="mt-3 rounded-card border border-accent-starlight p-4" data-testid="temporary-password-box">
      <p className="text-small text-text-primary">{email ? t("for", { email }) : t("forUnknown")}</p>
      <p className="mt-2">
        <span className="sr-only">{t("label")}: </span>
        {/* select-all: one click selects exactly the password; no clipboard script, so nothing else ever holds it. */}
        <code
          className="select-all break-all rounded-card bg-sky-900 px-3 py-2 text-body text-text-primary"
          data-testid="temporary-password"
        >
          {password}
        </code>
      </p>
      <ul className="mt-3 list-disc pl-5 text-caption text-text-secondary">
        <li>{t("handOver")}</li>
        <li>{t("mustChange")}</li>
        <li>{t("whenWorks")}</li>
        <li>{t("once")}</li>
      </ul>
    </div>
  );
}
