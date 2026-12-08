"use client";
// Design 01 / D-48: how many artists and connections the catalogue holds, in the landing footer. Asked by the browser from the BFF
// (/api/catalog/stats) once the page has loaded: the landing stays static, and the counts — catalogue data, so for people on the user
// list only (D-60) — are never part of a page kept in a shared cache. Nothing is shown until they are there, and nothing when they are not.
import { useEffect, useState } from "react";
import { useTranslations } from "next-intl";
import { parseCatalogStats, type CatalogStats } from "@/lib/catalog-stats";

export function LandingCounts() {
  const t = useTranslations("landing");
  const [stats, setStats] = useState<CatalogStats | null>(null);
  useEffect(() => {
    const abort = new AbortController();
    fetch("/api/catalog/stats", { signal: abort.signal })
      .then((response) => (response.ok ? response.json() : null))
      .then((body: unknown) => setStats(parseCatalogStats(body)))
      .catch(() => {});
    return () => abort.abort();
  }, []);
  if (!stats) return null;
  return (
    <p className="tabular" data-testid="landing-counts">
      <span data-testid="landing-count-artists">{t("counts.artists", { count: stats.artists })}</span> ·{" "}
      <span data-testid="landing-count-connections">{t("counts.connections", { count: stats.connections })}</span>
    </p>
  );
}
