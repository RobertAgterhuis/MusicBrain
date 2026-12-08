"use client";

// Inline listening (FR-041, D-05): official embeds only, YouTube → Spotify → Deezer. Nothing loads from a third party until the visitor
// asks for it (click-to-load facade, NFR-06): the page itself makes no request to Google, Spotify or Deezer. The chosen provider is
// per page view only; no consent is stored.
import { useId, useState } from "react";
import { useTranslations } from "next-intl";
import type { Embed, EmbedProvider } from "@/lib/embeds";
import { ExternalLink } from "@/components/ExternalLink";

const NAMES: Record<EmbedProvider, string> = { youtube: "YouTube", spotify: "Spotify", deezer: "Deezer" };
const HEIGHT: Record<EmbedProvider, number> = { youtube: 240, spotify: 352, deezer: 300 };

export function ListenPanel({ embeds, artistName }: { embeds: Embed[]; artistName: string }) {
  const t = useTranslations("listen");
  const titleId = useId();
  const [index, setIndex] = useState(0);
  const [loaded, setLoaded] = useState(false);
  const current = embeds[index];

  return (
    <section aria-labelledby={titleId} className="rounded-panel glass p-6 lg:p-8">
      <h2 id={titleId} className="eyebrow text-text-muted">
        {t("title")}
      </h2>
      {!current ? (
        <p className="mt-3 text-body text-text-secondary">{t("none")}</p>
      ) : (
        <>
          {embeds.length > 1 ? (
            <div role="group" aria-label={t("providers")} className="mt-3 flex flex-wrap gap-2 text-small">
              {embeds.map((e, i) => (
                <button
                  key={e.provider}
                  type="button"
                  aria-pressed={i === index}
                  onClick={() => {
                    setIndex(i);
                    setLoaded(false);
                  }}
                  className={`rounded-pill px-3 py-1 ${i === index ? "bg-accent-starlight font-medium text-sky-950" : "border border-glass-border text-text-secondary hover:text-text-primary"}`}
                >
                  {NAMES[e.provider]}
                </button>
              ))}
            </div>
          ) : null}
          {loaded ? (
            <iframe
              key={current.src}
              src={current.src}
              title={t("frameTitle", { provider: NAMES[current.provider], artist: artistName })}
              height={HEIGHT[current.provider]}
              className="mt-4 w-full rounded-card border-0"
              loading="lazy"
              referrerPolicy="strict-origin-when-cross-origin"
              allow="encrypted-media; picture-in-picture; fullscreen; clipboard-write"
              sandbox="allow-scripts allow-same-origin allow-popups allow-presentation"
            />
          ) : (
            <div className="mt-4 rounded-card border border-glass-border p-4">
              <p className="text-small text-text-secondary">{t("consent", { provider: NAMES[current.provider] })}</p>
              <button
                type="button"
                onClick={() => setLoaded(true)}
                className="mt-3 rounded-pill bg-accent-starlight px-4 py-1.5 text-small font-medium text-sky-950"
              >
                {t("load", { provider: NAMES[current.provider] })}
              </button>
            </div>
          )}
          <p className="mt-3 text-caption text-text-muted">
            <ExternalLink href={current.pageUrl} rel="nofollow" className="underline hover:text-text-secondary">
              {t("openOn", { provider: NAMES[current.provider] })}
            </ExternalLink>
          </p>
        </>
      )}
    </section>
  );
}
