"use client";
// D-56: the About tab of an artist without a text. While the texts from Wikimedia are still being imported after setup, "no biography is
// available" would contradict the notice on the same page: it says the texts are still being added instead. The server render is the
// plain sentence; the page's one additions read (useAdditions) changes it.
import { useTranslations } from "next-intl";
import { useAdditions } from "@/components/useAdditions";
import type { AdditionSource } from "@/lib/additions";

export function AboutEmptyLive() {
  return <AboutEmpty pending={useAdditions()} />;
}

export function AboutEmpty({ pending }: { pending: readonly AdditionSource[] }) {
  const t = useTranslations("artist");
  const adding = pending.includes("wikimedia");
  return (
    <p className="mt-3 text-body text-text-secondary" data-testid="about-empty" data-pending={adding ? "wikimedia" : undefined}>
      {adding ? t("noBioPending") : t("noBio")}
    </p>
  );
}
