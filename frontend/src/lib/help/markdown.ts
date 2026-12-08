// Help guides (D-55, kit rule 09 adapted): a small, strict Markdown dialect for the guide files in `content/help/{locale}/*.md`. One parser
// feeds the rendered page, the contents column, the print contents and the search index, so they cannot drift apart. Pure: no I/O.
//
// Dialect:
//   front matter   ---\ntitle: …\nsummary: …\n---
//   section        ## Title {#id}            (h2; the id is required: contextual (?) links and the glossary point at it)
//   subtopic       ### Title {#id}           (h3; the id is optional, a slug of the title otherwise)
//   paragraph, - list, 1. numbered steps, > note (a callout), | table |
//   screenshot     ![Caption](shot:name)     (on its own line; /help/{locale}/{name}.png)
//   diagram        {{diagram:name}}          (on its own line; an SVG built in TSX, Architecture guide)
//   inline         **bold**, *italic*, `code`, [text](href)

export type Inline =
  | { t: "text"; v: string }
  | { t: "strong"; c: Inline[] }
  | { t: "em"; c: Inline[] }
  | { t: "code"; v: string }
  | { t: "link"; href: string; c: Inline[] };

export type Block =
  | { t: "p"; c: Inline[] }
  | { t: "ul"; items: Inline[][] }
  | { t: "ol"; items: Inline[][] }
  | { t: "h3"; id: string; c: Inline[] }
  | { t: "note"; paragraphs: Inline[][] }
  | { t: "table"; head: Inline[][]; rows: Inline[][][] }
  | { t: "figure"; name: string; caption: Inline[] }
  | { t: "diagram"; name: string };

export interface Section {
  id: string;
  title: string;
  blocks: Block[];
}

export interface Guide {
  title: string;
  summary: string;
  intro: Block[];
  sections: Section[];
}

const ID = /^[a-z0-9][a-z0-9-]*$/;

/** Ids the help pages use themselves (HelpShell's `<main id="main">`, the release-notes overview); a guide or release may not take them. */
export const RESERVED_IDS: readonly string[] = ["main", "all-releases"];

/** Compatibility decomposition with the combining accents dropped ("Élan" → "Elan", "ﬁ" → "fi"); case and punctuation are kept. */
export function foldAccents(text: string): string {
  return text.normalize("NFKD").replace(/[̀-ͯ]/g, "");
}

/** The trimmed cells of one Markdown table row: `| a | b |` → ["a", "b"]. */
export function tableCells(line: string): string[] {
  return line
    .trim()
    .replace(/^\||\|$/g, "")
    .split("|")
    .map((c) => c.trim());
}

/**
 * What a link in help text may point at: another website over http(s), an anchor on the page, or a path on this site (one leading slash).
 * Anything else (javascript:, data:, mailto:, protocol-relative `//`, relative paths) is null and renders as plain text.
 */
export function linkTarget(href: string): "external" | "anchor" | "internal" | null {
  if (/^https?:\/\/[^\s/\\]/i.test(href)) return "external";
  if (/^#[A-Za-z0-9_-]+$/.test(href)) return "anchor";
  if (/^\/(?![/\\])/.test(href)) return "internal";
  return null;
}

/** A heading's text and its `{#id}` suffix, if any. */
function splitHeading(text: string): { title: string; id: string | null } {
  const m = /^(.*?)\s*\{#([^}]+)\}\s*$/.exec(text);
  if (!m) return { title: text.trim(), id: null };
  const id = m[2]!.trim();
  if (!ID.test(id)) throw new Error(`Invalid heading id "${id}"`);
  return { title: m[1]!.trim(), id };
}

/** A URL-safe id from a title: lower case, accents dropped, words joined with hyphens. */
export function slugify(text: string): string {
  return foldAccents(text)
    .toLowerCase()
    .replace(/[^a-z0-9]+/g, "-")
    .replace(/^-+|-+$/g, "");
}

/** Inline Markdown: **bold**, *italic*, `code`, [text](href). Anything else is text; an unclosed marker is kept literally. */
export function parseInline(src: string): Inline[] {
  const out: Inline[] = [];
  let text = "";
  const flush = () => {
    if (text) out.push({ t: "text", v: text });
    text = "";
  };
  let i = 0;
  while (i < src.length) {
    const ch = src[i]!;
    if (ch === "`") {
      const end = src.indexOf("`", i + 1);
      if (end > i) {
        flush();
        out.push({ t: "code", v: src.slice(i + 1, end) });
        i = end + 1;
        continue;
      }
    }
    if (ch === "*" && src[i + 1] === "*") {
      const end = src.indexOf("**", i + 2);
      if (end > i + 2) {
        flush();
        out.push({ t: "strong", c: parseInline(src.slice(i + 2, end)) });
        i = end + 2;
        continue;
      }
    }
    if (ch === "*" && src[i + 1] !== " ") {
      const end = src.indexOf("*", i + 1);
      if (end > i + 1 && src[end + 1] !== "*") {
        flush();
        out.push({ t: "em", c: parseInline(src.slice(i + 1, end)) });
        i = end + 1;
        continue;
      }
    }
    if (ch === "[") {
      const m = /^\[([^\]]+)\]\(([^)\s]+)\)/.exec(src.slice(i));
      if (m) {
        flush();
        out.push({ t: "link", href: m[2]!, c: parseInline(m[1]!) });
        i += m[0].length;
        continue;
      }
    }
    text += ch;
    i++;
  }
  flush();
  return out;
}

/** The plain text of inline content (search index, headings, alt texts). */
export function inlineText(nodes: Inline[]): string {
  return nodes.map((n) => (n.t === "text" || n.t === "code" ? n.v : inlineText(n.c))).join("");
}

function parseFrontMatter(lines: string[]): { meta: Record<string, string>; rest: string[] } {
  if (lines[0]?.trim() !== "---") throw new Error("A guide starts with front matter (---).");
  const end = lines.indexOf("---", 1);
  if (end < 0) throw new Error("Front matter is not closed (---).");
  const meta: Record<string, string> = {};
  for (const line of lines.slice(1, end)) {
    const m = /^(\w+):\s*(.*)$/.exec(line);
    if (m) meta[m[1]!] = m[2]!.trim();
  }
  return { meta, rest: lines.slice(end + 1) };
}

/** Parses one guide file. Throws on a structural mistake (missing section id, duplicate id), so a broken guide fails the build and tests. */
export function parseGuide(source: string): Guide {
  const { meta, rest } = parseFrontMatter(source.replace(/\r\n/g, "\n").split("\n"));
  if (!meta.title) throw new Error("Front matter needs a title.");
  const intro: Block[] = [];
  const sections: Section[] = [];
  const ids = new Set<string>();
  const claim = (id: string) => {
    if (RESERVED_IDS.includes(id)) throw new Error(`The id "${id}" is reserved by the help page`);
    if (ids.has(id)) throw new Error(`Duplicate id "${id}"`);
    ids.add(id);
    return id;
  };
  let target = intro;
  let i = 0;
  const lines = rest;
  while (i < lines.length) {
    const line = lines[i]!;
    const trimmed = line.trim();
    if (!trimmed) {
      i++;
      continue;
    }
    if (trimmed.startsWith("## ")) {
      const { title, id } = splitHeading(trimmed.slice(3));
      if (!id) throw new Error(`Section "${title}" needs an id: ## ${title} {#id}`);
      const section: Section = { id: claim(id), title, blocks: [] };
      claim(`${id}-title`); // the section's h2 (GuideSections)
      sections.push(section);
      target = section.blocks;
      i++;
      continue;
    }
    if (trimmed.startsWith("### ")) {
      const { title, id } = splitHeading(trimmed.slice(4));
      target.push({ t: "h3", id: claim(id ?? slugify(title)), c: parseInline(title) });
      i++;
      continue;
    }
    const figure = /^!\[([^\]]*)\]\(shot:([a-z0-9-]+)\)$/.exec(trimmed);
    if (figure) {
      target.push({ t: "figure", name: figure[2]!, caption: parseInline(figure[1]!) });
      i++;
      continue;
    }
    const diagram = /^\{\{diagram:([a-z0-9-]+)\}\}$/.exec(trimmed);
    if (diagram) {
      target.push({ t: "diagram", name: diagram[1]! });
      i++;
      continue;
    }
    if (trimmed.startsWith(">")) {
      const paragraphs: Inline[][] = [];
      let current: string[] = [];
      while (i < lines.length && lines[i]!.trim().startsWith(">")) {
        const body = lines[i]!.trim().replace(/^>\s?/, "");
        if (!body.trim()) {
          if (current.length) paragraphs.push(parseInline(current.join(" ")));
          current = [];
        } else current.push(body.trim());
        i++;
      }
      if (current.length) paragraphs.push(parseInline(current.join(" ")));
      target.push({ t: "note", paragraphs });
      continue;
    }
    if (trimmed.startsWith("|")) {
      const rows: string[][] = [];
      while (i < lines.length && lines[i]!.trim().startsWith("|")) {
        rows.push(tableCells(lines[i]!));
        i++;
      }
      const [head, sep, ...body] = rows;
      if (!head || !sep || !sep.every((c) => /^:?-+:?$/.test(c))) throw new Error("A table needs a header row and a --- row.");
      target.push({ t: "table", head: head.map(parseInline), rows: body.map((r) => r.map(parseInline)) });
      continue;
    }
    const bullet = /^[-*]\s+/;
    const numbered = /^\d+\.\s+/;
    if (bullet.test(trimmed) || numbered.test(trimmed)) {
      const kind = bullet.test(trimmed) ? "ul" : "ol";
      const marker = kind === "ul" ? bullet : numbered;
      const items: string[] = [];
      while (i < lines.length) {
        const l = lines[i]!;
        const lt = l.trim();
        if (!lt) break;
        if (marker.test(lt)) items.push(lt.replace(marker, ""));
        else if (/^\s+/.test(l) && items.length) items[items.length - 1] += ` ${lt}`;
        else break;
        i++;
      }
      target.push({ t: kind, items: items.map(parseInline) });
      continue;
    }
    const para: string[] = [];
    while (i < lines.length) {
      const lt = lines[i]!.trim();
      if (!lt || /^(#{2,3} |>|\||!\[|\{\{|[-*]\s|\d+\.\s)/.test(lt)) break;
      para.push(lt);
      i++;
    }
    target.push({ t: "p", c: parseInline(para.join(" ")) });
  }
  return { title: meta.title, summary: meta.summary ?? "", intro, sections };
}

/** Plain text of a block (search index). */
export function blockText(block: Block): string {
  switch (block.t) {
    case "p":
    case "h3":
      return inlineText(block.c);
    case "ul":
    case "ol":
      return block.items.map(inlineText).join(" ");
    case "note":
      return block.paragraphs.map(inlineText).join(" ");
    case "table":
      return [block.head, ...block.rows].map((r) => r.map(inlineText).join(" ")).join(" ");
    case "figure":
      return inlineText(block.caption);
    case "diagram":
      return "";
  }
}

/** Every id a link may point at in a guide: its sections and subtopics. */
export function anchorsOf(guide: Guide): Set<string> {
  const out = new Set<string>();
  for (const s of guide.sections) {
    out.add(s.id);
    for (const b of s.blocks) if (b.t === "h3") out.add(b.id);
  }
  return out;
}
