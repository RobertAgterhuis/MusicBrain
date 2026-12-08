import { useTranslations } from "next-intl";
import { Link } from "@/i18n/navigation";
import { helpHref } from "@/lib/help/guides";

/**
 * The contextual (?) of kit rule 09 (D-55): a small round link to the guide section that explains the thing next to it. Its accessible name
 * says what it helps with ("Help: routes and stories"); the visible "?" is decorative.
 */
export function HelpLink({
  guide,
  section,
  topic,
  className = "",
}: {
  guide: string;
  section?: string;
  topic: "artist" | "path" | "admin" | "time" | "adminDataUpdates" | "adminMaintenance";
  className?: string;
}) {
  const t = useTranslations("help");
  const label = t("helpWith", { topic: t(`topic.${topic}`) });
  return (
    <Link
      href={helpHref(guide, section)}
      aria-label={label}
      title={label}
      className={`inline-grid size-8 shrink-0 place-items-center rounded-full border border-glass-border text-small font-semibold text-text-secondary hover:border-accent-starlight hover:text-text-primary ${className}`}
      data-testid={`help-link-${topic}`}
    >
      <span aria-hidden="true">?</span>
    </Link>
  );
}
