// 4.0m: every link to another website opens in its own tab (target="_blank", rel="noopener noreferrer"). The visible text comes first and a
// visually hidden suffix says it opens a new tab (WCAG technique G201), so the accessible name still starts with what is shown (WCAG 2.5.3).
// `ExternalAnchor` takes the suffix as a prop (pure, renders anywhere); `ExternalLink` reads it from the `common.newTab` message.
import { useTranslations } from "next-intl";
import type { AnchorHTMLAttributes, ReactNode } from "react";
import { newTabRel } from "@/lib/external-link";

type AnchorProps = Omit<AnchorHTMLAttributes<HTMLAnchorElement>, "target" | "href"> & {
  href: string;
  children: ReactNode;
  /** A small decorative ↗ after the text. */
  icon?: boolean;
};

export function ExternalAnchor({ href, rel, children, icon = false, newTabLabel, ...rest }: AnchorProps & { newTabLabel?: string }) {
  return (
    <a {...rest} href={href} target="_blank" rel={newTabRel(rel)}>
      {children}
      {icon ? (
        <span aria-hidden="true" className="ml-0.5 inline-block text-[0.8em] opacity-60">
          ↗
        </span>
      ) : null}
      {newTabLabel ? <span className="sr-only"> {newTabLabel}</span> : null}
    </a>
  );
}

export function ExternalLink(props: AnchorProps) {
  const t = useTranslations("common");
  return <ExternalAnchor {...props} newTabLabel={t("newTab")} />;
}
