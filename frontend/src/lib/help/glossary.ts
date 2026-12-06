// The help glossary (D-55): built from docs/Terminology.md (concept, UI words in en and nl, API name, English definition) and
// docs/Terminology.nl.md (the Dutch definition per API name). Where each term is explained and which terms it relates to is in
// glossary-meta.ts. Pure: the sources arrive as text (generated/sources.json at build time, fixtures in tests).

import { foldAccents, tableCells } from "./markdown";

export interface TerminologyRow {
  /** The API / code name, the stable key across both files (`neighborhood`). */
  key: string;
  concept: string;
  en: string;
  nl: string;
  definition: string;
}

export interface GlossaryTerm {
  key: string;
  term: string;
  definition: string;
  /** `/help/guide#section` where the term is explained. */
  explainedIn: string;
  related: string[];
}

/** Rows of every Markdown table under the given `## ` headings whose header has the named columns. */
function tableRows(markdown: string, sections: readonly string[]): string[][][] {
  const lines = markdown.replace(/\r\n/g, "\n").split("\n");
  const out: string[][][] = [];
  let inSection = false;
  for (let i = 0; i < lines.length; i++) {
    const line = lines[i]!.trim();
    if (line.startsWith("## ")) {
      inSection = sections.includes(line.slice(3).trim());
      continue;
    }
    if (!inSection || !line.startsWith("|")) continue;
    const table: string[][] = [];
    while (i < lines.length && lines[i]!.trim().startsWith("|")) table.push(tableCells(lines[i++]!));
    out.push(table);
  }
  return out;
}

/** The first `code` name in an API cell: "`at` (query parameter)" → "at", "`evidence` / `evidenceRelationIds`" → "evidence". */
export function apiKey(cell: string): string | null {
  return /`([^`]+)`/.exec(cell)?.[1] ?? null;
}

/** A UI cell without the quotes some terms carry ("+N more …"). */
const plain = (cell: string) => cell.replace(/^"(.*)"$/, "$1").trim();

/** The concept tables (## Domain, ## Personal layer) of docs/Terminology.md. Throws when a row has no API name or a key repeats. */
export function parseTerminology(markdown: string): TerminologyRow[] {
  const rows: TerminologyRow[] = [];
  for (const table of tableRows(markdown, ["Domain", "Personal layer"])) {
    const [head, , ...body] = table;
    if (!head || head[0] !== "Concept") continue;
    for (const r of body) {
      const [concept, en, nl, api, definition] = r;
      const key = apiKey(api ?? "");
      if (!key || !concept || !en || !nl || !definition) throw new Error(`Terminology row "${r.join(" | ")}" is incomplete`);
      if (rows.some((x) => x.key === key)) throw new Error(`Terminology key "${key}" occurs twice`);
      rows.push({ key, concept, en: plain(en), nl: plain(nl), definition });
    }
  }
  return rows;
}

/** docs/Terminology.nl.md: `| API / code | Begrip | Definitie |` → definition per key. */
export function parseDutchDefinitions(markdown: string): Map<string, string> {
  const out = new Map<string, string>();
  for (const table of tableRows(markdown, ["Domein", "Persoonlijke laag"])) {
    const [, , ...body] = table;
    for (const r of body) {
      const key = apiKey(r[0] ?? "");
      const definition = r[2];
      if (!key || !definition) throw new Error(`Dutch terminology row "${r.join(" | ")}" is incomplete`);
      out.set(key, definition);
    }
  }
  return out;
}

export interface TermMeta {
  explainedIn: string;
  related: readonly string[];
}

/** The glossary of one locale, sorted by term in that locale. Throws when a term has no meta or no Dutch definition. */
export function buildGlossary(
  locale: string,
  rows: TerminologyRow[],
  dutch: Map<string, string>,
  meta: Readonly<Record<string, TermMeta>>,
): GlossaryTerm[] {
  const collator = new Intl.Collator(locale === "nl" ? "nl-NL" : "en-GB", { sensitivity: "base" });
  const ids = new Map<string, string>();
  for (const r of rows) {
    const id = termId(r.key);
    if (ids.has(id)) throw new Error(`Glossary terms "${ids.get(id)}" and "${r.key}" share the anchor id "${id}"`);
    ids.set(id, r.key);
  }
  return rows
    .map((r) => {
      const m = meta[r.key];
      if (!m) throw new Error(`Glossary term "${r.key}" has no entry in glossary-meta.ts`);
      const definition = locale === "nl" ? dutch.get(r.key) : r.definition;
      if (!definition) throw new Error(`Glossary term "${r.key}" has no Dutch definition in docs/Terminology.nl.md`);
      return { key: r.key, term: locale === "nl" ? r.nl : r.en, definition, explainedIn: m.explainedIn, related: [...m.related] };
    })
    .sort((a, b) => collator.compare(a.term, b.term));
}

/** The index letter of a term: its first letter without accents, upper case; "#" for anything else ("+N more …"). */
export function letterOf(term: string): string {
  const c = foldAccents(term).charAt(0).toUpperCase();
  return /[A-Z]/.test(c) ? c : "#";
}

/** The anchor id of a term on the glossary page. */
export const termId = (key: string) => `term-${key.replace(/[^A-Za-z0-9]+/g, "-").toLowerCase()}`;
