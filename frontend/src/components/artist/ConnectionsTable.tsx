// The connections table (FR-003, FR-100): one presentational component for the server-rendered list in the page flow (`#connections`,
// indexable, works without JavaScript) and for the list view over the sky (design 06). It takes an already translated model, so it runs on
// the server and in the client dialog alike; ↑/↓/Home/End move between the row links (ArrowKeyList), Enter follows the link.
import { ArrowKeyList } from "@/components/ArrowKeyList";
import { Dots } from "@/components/Dots";
import { ExternalAnchor } from "@/components/ExternalLink";
import { Link } from "@/i18n/navigation";

export interface ConnectionRowModel {
  /** Relation id. */
  id: string;
  mbid: string;
  name: string;
  kind: string;
  role: string | null;
  period: string;
  dateUnknown: boolean;
  source: string;
  licence: { label: string; url: string } | null;
  confidence: number;
  confidenceLabel: string;
  href: string;
  colour: string;
}

export interface ConnectionGroupModel {
  key: string;
  type: string;
  label: string;
  rows: ConnectionRowModel[];
  /** "+N more not shown" (FR-013), or null. */
  more: string | null;
}

export interface ConnectionsLabels {
  artist: string;
  role: string;
  period: string;
  source: string;
  confidence: string;
  dateUnknown: string;
  termsOfUse: string;
  /** Visually hidden suffix of a link that opens another website in a new tab (4.0m). */
  newTab: string;
}

export interface ConnectionsModel {
  groups: ConnectionGroupModel[];
  /** Relation rows over all groups. */
  rowCount: number;
  labels: ConnectionsLabels;
}

/** FR-093 in the list view: the visitor's own links, apart from the sourced relations (no source, no confidence). */
export interface PersonalGroupModel {
  label: string;
  note: string;
  source: string;
  yours: string;
  rows: { id: string; mbid: string; name: string; kind: string | null; label: string; href: string; colour: string }[];
}

/** Small line icon per relation group (design 06); decorative. */
export function GroupIcon({ type }: { type: string }) {
  const common = {
    "aria-hidden": true,
    width: 14,
    height: 14,
    viewBox: "0 0 16 16",
    fill: "none",
    stroke: "currentColor",
    strokeWidth: 1.4,
  } as const;
  switch (type) {
    case "member_of":
      return (
        <svg {...common}>
          <circle cx="5.5" cy="5" r="2" />
          <circle cx="11" cy="5.5" r="1.7" />
          <path d="M1.8 13c.4-2.4 1.9-3.8 3.7-3.8s3.3 1.4 3.7 3.8M9.4 9.6c.5-.3 1-.4 1.6-.4 1.6 0 2.8 1.2 3.2 3.4" />
        </svg>
      );
    case "side_project":
    case "solo_project":
      return (
        <svg {...common}>
          <circle cx="4" cy="3.5" r="1.6" />
          <circle cx="12" cy="3.5" r="1.6" />
          <circle cx="8" cy="12.5" r="1.6" />
          <path d="M4 5.1c0 3 4 3 4 5.8M12 5.1c0 3-4 3-4 5.8" />
        </svg>
      );
    case "personal":
      return (
        <svg {...common}>
          <path d="M8 13.5S2 10 2 5.9A3 3 0 0 1 8 4.6a3 3 0 0 1 6 1.3C14 10 8 13.5 8 13.5Z" />
        </svg>
      );
    case "similar_to":
      return (
        <svg {...common}>
          <path d="M1.5 8c1.5-3 3-3 4.3 0s2.8 3 4.3 0 2.9-3 4.4 0" />
        </svg>
      );
    default:
      return (
        <svg {...common}>
          <path d="M8 1.8l1.6 4.1 4.4.3-3.4 2.8 1.1 4.3L8 10.9 4.3 13.3l1.1-4.3L2 6.2l4.4-.3z" />
        </svg>
      );
  }
}

export function ConnectionsTable({
  model,
  variant = "page",
  groups = model.groups,
  personal = null,
}: {
  model: ConnectionsModel;
  variant?: "page" | "overlay";
  /** The groups to draw (the list view's SHOW chips narrow them); default all. */
  groups?: ConnectionGroupModel[];
  personal?: PersonalGroupModel | null;
}) {
  const { labels } = model;
  const overlay = variant === "overlay";
  const cell = overlay ? "py-3 pr-4" : "py-2 pr-4";
  const head = overlay ? "pb-2 pt-6 text-body font-semibold text-text-primary" : "pb-2 pt-5 text-body font-semibold text-text-primary";
  return (
    <ArrowKeyList className={overlay ? "relative" : "relative mt-6 overflow-x-auto"}>
      <table className={`w-full min-w-[640px] border-collapse text-left text-small ${overlay ? "connections-overlay" : ""}`}>
        <thead>
          <tr className="eyebrow text-text-muted">
            <th scope="col" className={`py-2 pr-4 font-semibold ${overlay ? "pl-3" : ""}`}>
              {labels.artist}
            </th>
            <th scope="col" className="py-2 pr-4 font-semibold">
              {labels.role}
            </th>
            <th scope="col" className="py-2 pr-4 font-semibold">
              {labels.period}
            </th>
            <th scope="col" className="py-2 pr-4 font-semibold">
              {labels.source}
            </th>
            <th scope="col" className="py-2 font-semibold">
              {labels.confidence}
            </th>
          </tr>
        </thead>
        {groups.map((group) => (
          <tbody key={group.key} data-group={group.key} className={overlay ? "" : "border-t border-glass-border"}>
            <tr>
              <th scope="colgroup" colSpan={5} className={head}>
                <span className={overlay ? "flex items-center gap-2 pl-3" : ""}>
                  {overlay ? (
                    <span className="text-accent-starlight">
                      <GroupIcon type={group.type} />
                    </span>
                  ) : null}
                  {group.label} <span className="font-normal text-text-muted tabular">· {group.rows.length}</span>
                </span>
              </th>
            </tr>
            {group.rows.map((row) => (
              <tr key={row.id} data-row="" data-mbid={row.mbid} className="align-top hover:bg-white/[0.03]">
                <td className={`${cell} ${overlay ? "pl-3" : ""}`}>
                  <span className="flex items-center gap-2">
                    <span aria-hidden="true" className="size-2 shrink-0 rounded-full" style={{ background: row.colour }} />
                    <Link data-row-link href={row.href} className="rounded font-medium text-text-primary hover:text-accent-starlight">
                      {row.name}
                    </Link>
                    <span className="text-caption text-text-muted">{row.kind}</span>
                  </span>
                </td>
                <td className={`${cell} text-text-secondary`}>{row.role ?? "—"}</td>
                <td className={`${cell} text-text-secondary tabular`}>
                  {row.period || "—"}
                  {row.dateUnknown ? (
                    <span
                      className="ml-2 rounded-chip border border-glass-border px-1.5 py-0.5 text-caption text-text-muted"
                      data-date-unknown=""
                    >
                      {labels.dateUnknown}
                    </span>
                  ) : null}
                </td>
                <td className={`${cell} text-caption text-text-muted ${overlay ? "whitespace-nowrap" : ""}`}>
                  {row.source} ·{" "}
                  {row.licence ? (
                    <ExternalAnchor
                      href={row.licence.url}
                      rel="license"
                      newTabLabel={labels.newTab}
                      className="underline hover:text-text-secondary"
                    >
                      {row.licence.label}
                    </ExternalAnchor>
                  ) : (
                    labels.termsOfUse
                  )}
                </td>
                <td className={overlay ? "py-3" : "py-2"}>
                  <Dots value={row.confidence} />
                  <span className="sr-only">{row.confidenceLabel}</span>
                </td>
              </tr>
            ))}
            {group.more ? (
              <tr>
                <td colSpan={5} className={`py-2 text-caption text-text-muted tabular ${overlay ? "pl-3" : ""}`}>
                  {group.more}
                </td>
              </tr>
            ) : null}
          </tbody>
        ))}
        {personal && personal.rows.length > 0 ? (
          <tbody data-group="personal" data-testid="list-view-personal">
            <tr>
              <th scope="colgroup" colSpan={5} className={head}>
                <span className="flex items-center gap-2 pl-3 text-personal-aurora">
                  <GroupIcon type="personal" />
                  {personal.label} <span className="font-normal tabular">· {personal.rows.length}</span>
                  <span className="text-caption font-normal">{personal.note}</span>
                </span>
              </th>
            </tr>
            {personal.rows.map((row) => (
              <tr key={row.id} data-row="" data-personal="" data-mbid={row.mbid} className="align-top">
                <td className={`${cell} pl-3`}>
                  <span className="flex items-center gap-2">
                    <span aria-hidden="true" className="size-2 shrink-0 rounded-full" style={{ background: row.colour }} />
                    <Link data-row-link href={row.href} className="rounded font-medium text-text-primary hover:text-accent-starlight">
                      {row.name}
                    </Link>
                    {row.kind ? <span className="text-caption text-text-muted">{row.kind}</span> : null}
                  </span>
                </td>
                <td className={`${cell} text-personal-aurora`}>
                  <span aria-hidden="true">✎ </span>
                  {row.label}
                </td>
                <td className={`${cell} text-text-secondary`}>—</td>
                <td className={`${cell} text-caption text-text-muted`}>{personal.source}</td>
                <td className="py-3 text-caption tracking-[0.15em] text-accent-starlight">{personal.yours}</td>
              </tr>
            ))}
          </tbody>
        ) : null}
      </table>
    </ArrowKeyList>
  );
}
