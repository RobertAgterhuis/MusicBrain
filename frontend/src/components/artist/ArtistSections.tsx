// The artist's server-rendered sections, shown as tabs of the side panel (design 03, D-47): About, Facts with a source chip per fact,
// Sources (FR-042, NFR-07) and external links. Every chip comes from the API's licence policy (the attributions), never from the page.
import { getTranslations } from "next-intl/server";
import type { ArtistDetail } from "@/lib/api-server";
import { formatPeriodYears, licence, sourceName, toNumber } from "@/lib/format";
import { AboutEmptyLive } from "@/components/artist/AboutEmpty";
import { ExternalLink } from "@/components/ExternalLink";

type Attribution = ArtistDetail["attributions"][number];

/** The attribution that covers catalogue facts (MusicBrainz, CC0) and the one that covers genres, as the licence policy returned them. */
function factSources(detail: ArtistDetail): { core: Attribution | null; genres: Attribution | null } {
  const mb = detail.attributions.filter((a) => a.source.toLowerCase() === "musicbrainz");
  const genres = mb.find((a) => a.url?.endsWith("/genres")) ?? null;
  const core = mb.find((a) => a !== genres) ?? null;
  return { core, genres };
}

function SourceChip({ attribution }: { attribution: Attribution | null }) {
  if (!attribution) return null;
  const lic = licence(attribution.license);
  return (
    <span className="mt-0.5 block text-caption text-text-muted" data-testid="fact-source">
      {sourceName(attribution.source) ?? attribution.source} · {lic?.label ?? attribution.license}
    </span>
  );
}

export async function About({ detail }: { detail: ArtistDetail }) {
  const t = await getTranslations("artist");
  const bio = detail.bio;
  const lic = bio ? licence(bio.attribution.license) : null;
  return (
    <section aria-labelledby="about-title" className="rounded-panel glass p-6 lg:p-8">
      <h2 id="about-title" className="eyebrow text-text-muted">
        {t("about")}
      </h2>
      {bio ? (
        <>
          <p
            className="mt-3 text-[16px] leading-relaxed text-text-primary"
            lang={bio.language === "nl" ? "nl-NL" : bio.language === "en" ? "en" : bio.language}
          >
            {bio.text}
          </p>
          <p className="mt-3 text-caption text-text-muted">
            {t("bioAttribution", {
              source: sourceName(bio.attribution.source) ?? bio.attribution.source,
              licence: lic?.label ?? bio.attribution.license,
              revision: bio.revisionId,
            })}
            {bio.attribution.url ? (
              <>
                {" · "}
                <ExternalLink href={bio.attribution.url} className="underline hover:text-text-secondary">
                  {t("revisionLink")}
                </ExternalLink>
              </>
            ) : null}
            {lic ? (
              <>
                {" · "}
                <ExternalLink href={lic.url} rel="license" className="underline hover:text-text-secondary">
                  {t("licenceLink")}
                </ExternalLink>
              </>
            ) : null}
          </p>
        </>
      ) : (
        // D-56: while the texts from Wikimedia are still imported after setup, this says so instead of "no biography is available".
        <AboutEmptyLive />
      )}
    </section>
  );
}

export async function Facts({ detail, kind }: { detail: ArtistDetail; kind: string }) {
  const t = await getTranslations("facts");
  const tp = await getTranslations("period");
  const a = detail.artist;
  const { core, genres } = factSources(detail);
  const years = formatPeriodYears(a.lifeSpan, { present: tp("present"), unknown: tp("unknown") });
  const prominence = toNumber(a.prominence);
  const rows: { key: string; label: string; value: React.ReactNode; source: Attribution | null }[] = [];
  if (years) rows.push({ key: "years", label: a.kind === "person" ? t("lived") : t("yearsActive"), value: years, source: core });
  if (detail.origin) rows.push({ key: "origin", label: t("origin"), value: detail.origin, source: core });
  rows.push({ key: "type", label: t("type"), value: kind, source: core });
  if (detail.genres.length > 0)
    rows.push({
      key: "genres",
      label: t("genres"),
      value: (
        <ul className="flex flex-wrap gap-1.5">
          {detail.genres.map((g) => (
            <li key={g} className="rounded-chip border border-glass-border px-2 py-0.5 text-caption text-text-secondary">
              {g}
            </li>
          ))}
        </ul>
      ),
      source: genres,
    });
  return (
    <section aria-labelledby="facts-title" className="rounded-panel glass p-6" data-testid="facts">
      <h2 id="facts-title" className="eyebrow text-text-muted">
        {t("title")}
      </h2>
      <dl className="mt-3 grid grid-cols-[minmax(0,7.5rem)_minmax(0,1fr)] gap-x-4 gap-y-4 text-body">
        {rows.map((r) => (
          <div key={r.key} className="contents">
            <dt className="text-text-muted">{r.label}</dt>
            <dd className="text-text-primary">
              {r.value}
              <SourceChip attribution={r.source} />
            </dd>
          </div>
        ))}
        <div className="contents">
          <dt className="text-text-muted">{t("prominence")}</dt>
          <dd className="text-text-primary">
            <span className="flex items-center gap-3">
              <span aria-hidden="true" className="h-1.5 w-28 overflow-hidden rounded-pill bg-sky-800">
                <span
                  className="block h-full rounded-pill bg-accent-starlight"
                  style={{ width: `${Math.round(Math.min(1, Math.max(0, prominence)) * 100)}%` }}
                />
              </span>
              <span className="tabular">{prominence.toFixed(2)}</span>
            </span>
            <span className="mt-0.5 block text-caption text-text-muted">{t("prominenceHint")}</span>
          </dd>
        </div>
      </dl>
    </section>
  );
}

/** Attribution per fact category (FR-042, NFR-07), exactly as the API's licence policy returns it. */
export async function Sources({ detail }: { detail: ArtistDetail }) {
  const t = await getTranslations("artist");
  return (
    <section aria-labelledby="sources-title" className="rounded-panel glass p-6 lg:p-8">
      <h2 id="sources-title" className="eyebrow text-text-muted">
        {t("sources")}
      </h2>
      <p className="mt-2 text-small text-text-secondary">{t("sourcesIntro")}</p>
      <ul className="mt-3 flex flex-col gap-2 text-small">
        {detail.attributions.map((attr) => {
          const lic = licence(attr.license);
          return (
            <li key={`${attr.source}-${attr.license}-${attr.url ?? ""}`} className="text-text-secondary">
              {attr.url ? (
                <ExternalLink href={attr.url} className="underline hover:text-text-primary">
                  {attr.text}
                </ExternalLink>
              ) : (
                attr.text
              )}
              {lic ? (
                <>
                  {" "}
                  <ExternalLink href={lic.url} rel="license" className="text-caption text-text-muted underline">
                    {lic.label}
                  </ExternalLink>
                </>
              ) : null}
            </li>
          );
        })}
      </ul>
      <p className="mt-4 text-caption text-text-muted">{t("dataVersion", { version: detail.dataVersion })}</p>
    </section>
  );
}

export async function ExternalLinks({ detail }: { detail: ArtistDetail }) {
  if (detail.links.length === 0) return null;
  const t = await getTranslations("facts");
  return (
    <section aria-labelledby="external-links-title" className="rounded-panel glass p-6">
      <h2 id="external-links-title" className="eyebrow text-text-muted">
        {t("externalLinks")}
      </h2>
      <ul className="mt-3 flex flex-wrap gap-2 text-caption">
        {detail.links.map((l) => (
          <li key={l.url}>
            <ExternalLink
              href={l.url}
              rel="nofollow"
              icon
              className="rounded-chip border border-glass-border px-2 py-0.5 text-text-secondary hover:text-text-primary"
            >
              {hostOf(l.url)}
            </ExternalLink>
          </li>
        ))}
      </ul>
    </section>
  );
}

function hostOf(url: string): string {
  try {
    return new URL(url).hostname.replace(/^www\./, "");
  } catch {
    return url;
  }
}
