"use client";

// Design 01 (D-47): Surprise me inside the hero search. The jump starts from one of the landing's named stars, drawn at the click so
// every visit can start elsewhere; the link's own href (no script, middle click, copy link) starts from the first star. The jump itself
// is surprise-v1.
import { useTranslations } from "next-intl";
import { Link, useRouter } from "@/i18n/navigation";
import { LANDING_STARS } from "@/lib/landing-stars";
import { surpriseHref } from "@/state/url-state";

function randomStart(): string {
  const pick = new Uint32Array(1);
  crypto.getRandomValues(pick);
  return LANDING_STARS[pick[0]! % LANDING_STARS.length]!.mbid;
}

export function LandingSurprise() {
  const t = useTranslations("surprise");
  const router = useRouter();
  return (
    <Link
      href={surpriseHref({ from: LANDING_STARS[0]!.mbid })}
      prefetch={false}
      title={t("buttonHint")}
      onClick={(e) => {
        if (e.metaKey || e.ctrlKey || e.shiftKey || e.altKey || e.button !== 0) return;
        e.preventDefault();
        router.push(surpriseHref({ from: randomStart() }));
      }}
      className="inline-flex h-12 shrink-0 items-center gap-2 rounded-pill bg-accent-starlight px-5 text-small font-semibold text-sky-950 hover:brightness-110"
      data-testid="landing-surprise"
    >
      <svg aria-hidden="true" width="16" height="16" viewBox="0 0 16 16" fill="none" stroke="currentColor" strokeWidth="1.6">
        <path d="M8 1.5l1.6 4.1 4.4.3-3.4 2.8 1.1 4.3L8 10.6 4.3 13l1.1-4.3L2 5.9l4.4-.3z" />
      </svg>
      {t("button")}
    </Link>
  );
}
