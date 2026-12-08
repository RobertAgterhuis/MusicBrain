import { getTranslations } from "next-intl/server";
import type { components } from "@sonstellation/api-client";
import { NoteEditor } from "@/components/notes/NoteEditor";
import { ExternalLink } from "@/components/ExternalLink";

type Discography = components["schemas"]["DiscographyDto"];
type Kind = "album" | "ep" | "single" | "broadcast" | "other";

const ORDER: Kind[] = ["album", "ep", "single", "broadcast", "other"];
/** Albums and EPs open; the long tail (singles, broadcasts, other) folded so the side panel stays readable. */
const OPEN: ReadonlySet<Kind> = new Set(["album", "ep"]);

/** FR-040: the discography from MusicBrainz (CC0), grouped by kind in the API's deterministic order. Covers: BACKLOG (per-image rights). */
export async function Discography({ discography }: { discography: Discography }) {
  const t = await getTranslations("discography");
  const groups = ORDER.map((kind) => ({ kind, items: discography.items.filter((i) => i.kind === kind) })).filter((g) => g.items.length > 0);
  return (
    <section aria-labelledby="discography-title" className="rounded-panel glass p-6 lg:p-8" data-testid="discography">
      <h2 id="discography-title" className="eyebrow text-text-muted">
        {t("title")}
      </h2>
      {groups.length === 0 ? (
        <p className="mt-3 text-body text-text-secondary">{t("none")}</p>
      ) : (
        groups.map(({ kind, items }) => {
          const list = (
            <ul className="mt-2 flex flex-col gap-1">
              {items.map((i) => (
                <li key={i.mbid} className="flex flex-wrap gap-x-3 text-body">
                  <span className="w-12 shrink-0 tabular-nums text-text-muted">{i.firstReleased?.slice(0, 4) ?? "—"}</span>
                  <ExternalLink
                    href={`https://musicbrainz.org/release-group/${i.mbid}`}

                    className="text-text-primary underline-offset-2 hover:underline"
                  >
                    {i.title}
                  </ExternalLink>
                  <span className="ml-auto">
                    <NoteEditor kind="release-group" target={i.mbid.toLowerCase()} label={i.title} compact />
                  </span>
                </li>
              ))}
            </ul>
          );
          const heading = t("kind", { label: t(`kinds.${kind}`), count: items.length });
          return OPEN.has(kind) ? (
            <div key={kind} className="mt-5">
              <h3 className="text-caption font-medium text-text-secondary">{heading}</h3>
              {list}
            </div>
          ) : (
            <details key={kind} className="mt-5">
              <summary className="cursor-pointer text-caption font-medium text-text-secondary">{heading}</summary>
              {list}
            </details>
          );
        })
      )}
      {Number(discography.total) > discography.items.length ? (
        <p className="mt-4 text-caption text-text-muted">{t("partial", { shown: discography.items.length, total: discography.total })}</p>
      ) : null}
      <p className="mt-4 text-caption text-text-muted">{t("attribution")}</p>
    </section>
  );
}
