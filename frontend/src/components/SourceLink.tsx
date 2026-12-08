// The link to this installation's source code (AGPL-3.0 section 13; see lib/source-code.ts). A server component: the address is read
// from the server's configuration when the page is rendered.
import { getTranslations } from "next-intl/server";
import { ExternalAnchor } from "@/components/ExternalLink";
import { sourceCodeUrl } from "@/lib/source-code";

export async function SourceLink({ className }: { className?: string }) {
  const t = await getTranslations("common");
  return (
    <ExternalAnchor className={className} href={sourceCodeUrl()} newTabLabel={t("newTab")} data-testid="source-link">
      {t("source")}
    </ExternalAnchor>
  );
}
