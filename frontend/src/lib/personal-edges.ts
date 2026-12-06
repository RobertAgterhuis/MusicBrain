// FR-093: personal links as sky edges — the user's own, dotted aurora lines, never a sourced relation (the edge carries no source or licence).
import type { SkyEdge } from "@/sky/port";

export type PersonalLinkEnds = { id?: string; from: string; to: string; label: string };

/** Only links with both ends among the drawn nodes; ids prefixed so they never collide with relation ids. */
export function personalEdges(links: readonly PersonalLinkEnds[], nodeIds: ReadonlySet<string>): SkyEdge[] {
  return links
    .map((l) => ({ ...l, from: l.from.toLowerCase(), to: l.to.toLowerCase() }))
    .filter((l) => nodeIds.has(l.from) && nodeIds.has(l.to))
    .map((l) => ({
      id: `personal:${l.id ?? `${l.from}:${l.to}`}`,
      from: l.from,
      to: l.to,
      type: "personal",
      style: "personal" as const,
      role: l.label,
      period: { begin: null, end: null, ended: false },
      source: "personal",
      license: "",
      confidence: 1,
      derived: false,
      personal: true,
    }));
}
