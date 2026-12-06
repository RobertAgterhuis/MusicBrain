// The help guides (D-55) in reading order. Markdown guides live in `content/help/{locale}/{slug}.md`; the glossary and the release notes are
// built from their own sources (docs/Terminology*.md, release*.md). Pure: shared by pages, the search index and the tests.

export type GuideGroup = "start" | "functions" | "reference";

export type GuideSlug =
  | "howto"
  | "explore"
  | "lenses"
  | "time"
  | "paths"
  | "ask"
  | "maps"
  | "notes"
  | "obsidian"
  | "listen"
  | "privacy"
  | "ai"
  | "account"
  | "administration"
  | "architecture"
  | "glossary"
  | "releases";

export interface GuideEntry {
  slug: GuideSlug;
  group: GuideGroup;
  /** Markdown guides are rendered from a file; the others have a page of their own. */
  source: "markdown" | "glossary" | "releases";
}

export const GUIDES: readonly GuideEntry[] = [
  { slug: "howto", group: "start", source: "markdown" },
  { slug: "explore", group: "functions", source: "markdown" },
  { slug: "lenses", group: "functions", source: "markdown" },
  { slug: "time", group: "functions", source: "markdown" },
  { slug: "paths", group: "functions", source: "markdown" },
  { slug: "ask", group: "functions", source: "markdown" },
  { slug: "maps", group: "functions", source: "markdown" },
  { slug: "notes", group: "functions", source: "markdown" },
  { slug: "obsidian", group: "functions", source: "markdown" },
  { slug: "listen", group: "functions", source: "markdown" },
  { slug: "privacy", group: "functions", source: "markdown" },
  { slug: "ai", group: "functions", source: "markdown" },
  { slug: "account", group: "reference", source: "markdown" },
  { slug: "administration", group: "reference", source: "markdown" },
  { slug: "architecture", group: "reference", source: "markdown" },
  { slug: "glossary", group: "reference", source: "glossary" },
  { slug: "releases", group: "reference", source: "releases" },
];

export const MARKDOWN_GUIDES: readonly string[] = GUIDES.filter((g) => g.source === "markdown").map((g) => g.slug);

export const GROUPS: readonly GuideGroup[] = ["start", "functions", "reference"];

/** The help URL of a guide (and section) without the locale prefix: `/help/paths#narration`. */
export function helpHref(slug: string, section?: string): string {
  return `/help/${slug}${section ? `#${section}` : ""}`;
}

/** A `/help/guide#section` reference from a guide or the glossary, split; null when it is not a help link. */
export function parseHelpRef(href: string): { slug: string; section: string | null } | null {
  const m = /^\/help\/([a-z0-9-]+)(?:#([a-z0-9-]+))?$/.exec(href);
  if (!m) return null;
  return { slug: m[1]!, section: m[2] ?? null };
}

/** The diagrams a guide may place with {{diagram:name}} (Architecture guide); a test checks the guides use only these. */
export const DIAGRAM_NAMES = ["functional", "data-path", "technical"] as const;
