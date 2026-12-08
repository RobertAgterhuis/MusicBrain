"use client";
// Slices 4.3 and 4.4: the worker's last look at its disks. The API cannot see them, so the worker writes them every minute; an old
// measurement means the worker is not running. Under Docker Desktop / WSL 2 the free space is the virtual disk's, not the host drive's.
import { useLocale, useTranslations } from "next-intl";
import type { DiskProbe } from "@/lib/admin-ops";
import { formatBytes, localeTag } from "@/lib/format";

export function DiskLine({ disk, testId }: { disk: DiskProbe | null | undefined; testId: string }) {
  const t = useTranslations("admin.dataStatus.disks");
  const locale = useLocale();
  if (!disk) {
    return (
      <p className="mt-3 text-caption text-text-secondary" data-testid={testId} data-fresh="none">
        {t("never")}
      </p>
    );
  }

  const when = new Intl.DateTimeFormat(localeTag(locale), { dateStyle: "medium", timeStyle: "short", timeZone: "UTC" });
  const of = (free: number | string, total: number | string | null) =>
    total == null
      ? t("free", { free: formatBytes(locale, free) })
      : t("freeOf", { free: formatBytes(locale, free), total: formatBytes(locale, total) });
  return (
    <div className="mt-3 text-caption text-text-secondary" data-testid={testId} data-fresh={String(disk.fresh)}>
      <p>
        {disk.shared || disk.databaseFreeBytes == null
          ? t("shared", { space: of(disk.dataFreeBytes, disk.dataTotalBytes) })
          : t("apart", {
              data: of(disk.dataFreeBytes, disk.dataTotalBytes),
              database: of(disk.databaseFreeBytes, disk.databaseTotalBytes),
            })}
      </p>
      {disk.fresh ? null : <p className="mt-1 text-state-danger">{t("stale", { when: when.format(new Date(disk.probedAt)) })}</p>}
      {disk.virtualDisk ? <p className="mt-1">{t("virtual")}</p> : null}
    </div>
  );
}
