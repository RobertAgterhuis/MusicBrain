// FR-096: "Download as Obsidian vault" — a plain form post to the BFF; the ZIP arrives as a download and the page stays. Server component.
import { getTranslations } from "next-intl/server";
import type { ExportOutcome } from "@/lib/vault";

export async function VaultExport({ mapId, locale, outcome }: { mapId: string; locale: string; outcome: ExportOutcome | null }) {
  const t = await getTranslations("maps");
  return (
    <form method="post" action={`/api/me/maps/${mapId}/export/obsidian`} className="flex flex-col gap-3" data-testid="vault-export">
      <p className="text-small text-text-secondary">{t("vaultHint")}</p>
      <input type="hidden" name="locale" value={locale} />
      <label className="flex items-center gap-2 text-small text-text-secondary">
        <input type="checkbox" name="reproducible" />
        {t("vaultReproducible")}
      </label>
      <div>
        <button
          type="submit"
          className="rounded-pill border border-glass-border px-3 py-1 text-small text-text-primary hover:border-accent-starlight"
        >
          {t("vaultDownload")}
        </button>
      </div>
      {outcome ? (
        <p role="status" className="text-caption text-text-secondary" data-testid="vault-export-error">
          {t(`vaultError.${outcome}`)}
        </p>
      ) : null}
    </form>
  );
}
