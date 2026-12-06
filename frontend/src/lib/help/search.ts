// Search over all help guides (D-55, kit rule 09 adapted): the index is built once per locale at build time from the same parsed guides the
// pages render; the scorer runs in the browser. Every query word must occur; rarer words weigh more; a hit in the topic title counts more
// than one in a subtopic, which counts more than one in the text; the whole phrase earns a bonus. Pure, deterministic.

import { blockText, foldAccents, inlineText, type Guide } from "./markdown";

export interface SearchEntry {
  /** Guide slug and the anchor the result opens at. */
  guide: string;
  guideTitle: string;
  anchor: string;
  topic: string;
  subtopic: string | null;
  text: string;
}

/** The search box's own limit; the scorer reads at most `MAX_QUERY_WORDS` distinct words, so a pasted essay costs no more than ten. */
export const MAX_QUERY_LENGTH = 200;
export const MAX_QUERY_WORDS = 10;

/** Lower case, accents dropped, everything but letters and digits as a space. */
export function normalise(text: string): string {
  return foldAccents(text)
    .toLowerCase()
    .replace(/[^\p{L}\p{N}]+/gu, " ")
    .trim();
}

export function words(text: string): string[] {
  const n = normalise(text);
  return n ? n.split(" ") : [];
}

/** True when every word of `query` starts a word of `text` (glossary filter): "art" finds "Artist" and "(cap)", "tist" finds nothing. */
export function wordStartMatch(text: string, query: string): boolean {
  const haystack = ` ${normalise(text)}`;
  return words(query).every((w) => haystack.includes(` ${w}`));
}

/** One entry per section and one per subtopic (h3) within it. */
export function indexGuide(slug: string, guide: Guide): SearchEntry[] {
  const out: SearchEntry[] = [];
  for (const section of guide.sections) {
    let current: SearchEntry = { guide: slug, guideTitle: guide.title, anchor: section.id, topic: section.title, subtopic: null, text: "" };
    out.push(current);
    for (const block of section.blocks) {
      if (block.t === "h3") {
        current = { guide: slug, guideTitle: guide.title, anchor: block.id, topic: section.title, subtopic: inlineText(block.c), text: "" };
        out.push(current);
        continue;
      }
      const text = blockText(block);
      if (text) current.text = current.text ? `${current.text} ${text}` : text;
    }
  }
  return out;
}

export interface SearchHit {
  entry: SearchEntry;
  score: number;
  snippet: string;
}

interface Prepared {
  entry: SearchEntry;
  topic: string[];
  subtopic: string[];
  text: string[];
  all: string;
}

/** True when `word` matches a token: equal, or a prefix of it for words of three letters or more (typing "narr" finds "narration"). */
const matches = (token: string, word: string) => token === word || (word.length >= 3 && token.startsWith(word));
const has = (tokens: string[], word: string) => tokens.some((t) => matches(t, word));

export function prepare(entries: SearchEntry[]): Prepared[] {
  return entries.map((entry) => {
    const topic = words(entry.topic);
    const subtopic = words(entry.subtopic ?? "");
    const text = words(entry.text);
    return { entry, topic, subtopic, text, all: ` ${[...topic, ...subtopic, ...text].join(" ")} ` };
  });
}

/** A short piece of the text around the first query word, on word boundaries. */
export function snippet(text: string, query: string[], length = 160): string {
  if (!text) return "";
  const lower = normalise(text);
  // `normalise` keeps the length only for plain text; find the position in the normalised text and map it roughly onto the original.
  let at = -1;
  for (const w of query) {
    const p = lower.indexOf(w);
    if (p >= 0 && (at < 0 || p < at)) at = p;
  }
  if (at < 0 || text.length <= length) return text.length <= length ? text : `${text.slice(0, length).replace(/\s+\S*$/, "")} …`;
  const start = Math.max(0, at - 40);
  const from = start === 0 ? 0 : text.indexOf(" ", start) + 1;
  const piece = text.slice(from, from + length).replace(/\s+\S*$/, "");
  return `${from > 0 ? "… " : ""}${piece}${from + piece.length < text.length ? " …" : ""}`;
}

/** Ranks the prepared index for a query; at most `limit` hits, best first, ties in index (reading) order. */
export function search(index: Prepared[], query: string, limit = 12): SearchHit[] {
  const q = [...new Set(words(query))].slice(0, MAX_QUERY_WORDS);
  if (!q.length) return [];
  const n = index.length;
  const weight = new Map(
    q.map((w) => [w, Math.log(1 + n / (1 + index.filter((p) => has(p.topic, w) || has(p.subtopic, w) || has(p.text, w)).length))]),
  );
  const phrase = ` ${q.join(" ")}`;
  const hits: SearchHit[] = [];
  index.forEach((p, order) => {
    let score = 0;
    for (const w of q) {
      const inTopic = has(p.topic, w);
      const inSub = has(p.subtopic, w);
      const inText = has(p.text, w);
      if (!inTopic && !inSub && !inText) return;
      const idf = weight.get(w)!;
      score += idf * ((inTopic ? 3 : 0) + (inSub ? 2 : 0) + (inText ? 1 : 0));
    }
    if (q.length > 1 && p.all.includes(phrase)) score *= 1.5;
    hits.push({ entry: p.entry, score: score - order * 1e-9, snippet: snippet(p.entry.text, q) });
  });
  return hits.sort((a, b) => b.score - a.score).slice(0, limit);
}
