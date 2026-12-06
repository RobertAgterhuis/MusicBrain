// Release notes (D-55, kit rule 12 adapted): release.md / release.nl.md at the repository root, newest first. Each release is a `## ` section
// with an italic date line, a summary and the groups New / Improved / Fixed (Nieuw / Verbeterd / Opgelost). Pure.

import { parseInline, RESERVED_IDS, slugify, tableCells, type Inline } from "./markdown";

export type ReleaseGroup = "new" | "improved" | "fixed";

export interface Release {
  version: string;
  anchor: string;
  date: string;
  summary: Inline[];
  groups: { kind: ReleaseGroup; items: Inline[][] }[];
}

export interface ReleaseNotes {
  title: string;
  intro: Inline[];
  /** The overview table: version, date, highlights. */
  table: { version: string; date: string; highlights: Inline[] }[];
  releases: Release[];
}

const GROUP_WORDS: Record<string, ReleaseGroup> = {
  new: "new",
  nieuw: "new",
  improved: "improved",
  verbeterd: "improved",
  fixed: "fixed",
  opgelost: "fixed",
};

/** Parses a release file. Throws when a release lacks its date, summary or groups, or has no row in the table (kit rule 12's test). */
export function parseReleaseNotes(markdown: string): ReleaseNotes {
  const lines = markdown.replace(/\r\n/g, "\n").split("\n");
  let title = "";
  const introLines: string[] = [];
  const table: ReleaseNotes["table"] = [];
  const releases: (Release & { summaryLines: string[] })[] = [];
  let current: (Release & { summaryLines: string[] }) | null = null;
  let group: Release["groups"][number] | null = null;

  for (let i = 0; i < lines.length; i++) {
    const line = lines[i]!.trim();
    if (!line) continue;
    if (line.startsWith("# ")) {
      title = line.slice(2).trim();
      continue;
    }
    if (line.startsWith("## ")) {
      const version = line.slice(3).trim();
      const anchor = slugify(version);
      if (RESERVED_IDS.includes(anchor)) throw new Error(`Release ${version}: the anchor "${anchor}" is reserved by the help page`);
      if (releases.some((r) => r.anchor === anchor)) throw new Error(`Release ${version}: the anchor "${anchor}" is already used`);
      current = { version, anchor, date: "", summary: [], summaryLines: [], groups: [] };
      releases.push(current);
      group = null;
      continue;
    }
    if (!current) {
      if (line.startsWith("|")) {
        const row = tableCells(line);
        if (row[0] === "Version" || row[0] === "Versie" || /^:?-+:?$/.test(row[0] ?? "")) continue;
        table.push({ version: row[0] ?? "", date: row[1] ?? "", highlights: parseInline(row[2] ?? "") });
      } else introLines.push(line);
      continue;
    }
    if (line.startsWith("### ")) {
      const kind = GROUP_WORDS[line.slice(4).trim().toLowerCase()];
      if (!kind) throw new Error(`Unknown release group "${line}" in ${current.version}`);
      group = { kind, items: [] };
      current.groups.push(group);
      continue;
    }
    if (/^[-*]\s+/.test(line)) {
      if (!group) throw new Error(`A list item outside New / Improved / Fixed in ${current.version}`);
      group.items.push(parseInline(line.replace(/^[-*]\s+/, "")));
      continue;
    }
    if (!current.date && /^\*[^*].*\*$/.test(line)) {
      current.date = line.slice(1, -1).trim();
      continue;
    }
    if (!group) current.summaryLines.push(line);
    else if (group.items.length) {
      const last = group.items.length - 1;
      group.items[last] = [...group.items[last]!, { t: "text", v: " " }, ...parseInline(line)];
    }
  }

  for (const r of releases) {
    if (!r.date) throw new Error(`Release ${r.version} has no date line`);
    if (!r.summaryLines.length) throw new Error(`Release ${r.version} has no summary`);
    if (!r.groups.length || r.groups.some((g) => !g.items.length)) throw new Error(`Release ${r.version} has an empty or no group`);
    if (!table.some((t) => t.version === r.version)) throw new Error(`Release ${r.version} has no row in the table`);
    r.summary = parseInline(r.summaryLines.join(" "));
  }
  if (!title) throw new Error("Release notes need a # title");
  return {
    title,
    intro: parseInline(introLines.join(" ")),
    table,
    releases: releases.map((r) => ({ version: r.version, anchor: r.anchor, date: r.date, summary: r.summary, groups: r.groups })),
  };
}
