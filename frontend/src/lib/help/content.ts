// Server side of the help (D-55): reads the guide files at build time (every help page is static, so nothing is read at run time), and
// builds the glossary, the release notes and the search index from the same parsed sources.
import { readFileSync } from "node:fs";
import { join } from "node:path";
import { buildGlossary, parseDutchDefinitions, parseTerminology, termId, type GlossaryTerm } from "./glossary";
import { GLOSSARY_META } from "./glossary-meta";
import { MARKDOWN_GUIDES, parseHelpRef } from "./guides";
import { inlineText, parseGuide, type Guide } from "./markdown";
import { parseReleaseNotes, type ReleaseNotes } from "./releases";
import { indexGuide, type SearchEntry } from "./search";
import sources from "./generated/sources.json";

export type HelpLocale = "en" | "nl";

const guideCache = new Map<string, Guide>();

/** The directory of the guide files; `process.cwd()` is `frontend/` for `next build`, `next dev` and Vitest. */
export const HELP_CONTENT_DIR = join(process.cwd(), "content", "help");

export function loadGuide(locale: HelpLocale, slug: string): Guide {
  const key = `${locale}/${slug}`;
  const cached = guideCache.get(key);
  if (cached) return cached;
  if (!MARKDOWN_GUIDES.includes(slug)) throw new Error(`Unknown guide "${slug}"`);
  const guide = parseGuide(readFileSync(join(HELP_CONTENT_DIR, locale, `${slug}.md`), "utf8"));
  guideCache.set(key, guide);
  return guide;
}

export function loadGlossary(locale: HelpLocale): GlossaryTerm[] {
  return buildGlossary(locale, parseTerminology(sources.terminology), parseDutchDefinitions(sources.terminologyNl), GLOSSARY_META);
}

export function loadReleaseNotes(locale: HelpLocale): ReleaseNotes {
  return parseReleaseNotes(locale === "nl" ? sources.releaseNl : sources.releaseEn);
}

/** The title of a `/help/guide#section` target, for "Explained in" links: "Paths and stories › Writer credits". */
export function sectionTitle(locale: HelpLocale, href: string): { guide: string; section: string | null } | null {
  const ref = parseHelpRef(href);
  if (!ref || !MARKDOWN_GUIDES.includes(ref.slug)) return null;
  const guide = loadGuide(locale, ref.slug);
  if (!ref.section) return { guide: guide.title, section: null };
  for (const s of guide.sections) {
    if (s.id === ref.section) return { guide: guide.title, section: s.title };
    for (const b of s.blocks) if (b.t === "h3" && b.id === ref.section) return { guide: guide.title, section: inlineText(b.c) };
  }
  return null;
}

/** Every guide, glossary term and release of a locale, in reading order. */
export function buildSearchIndex(locale: HelpLocale, titles: { glossary: string; releases: string }): SearchEntry[] {
  const entries = MARKDOWN_GUIDES.flatMap((slug) => indexGuide(slug, loadGuide(locale, slug)));
  for (const term of loadGlossary(locale))
    entries.push({
      guide: "glossary",
      guideTitle: titles.glossary,
      anchor: termId(term.key),
      topic: term.term,
      subtopic: null,
      text: term.definition,
    });
  for (const release of loadReleaseNotes(locale).releases)
    entries.push({
      guide: "releases",
      guideTitle: titles.releases,
      anchor: release.anchor,
      topic: release.version,
      subtopic: null,
      text: release.groups.flatMap((g) => g.items.map(inlineText)).join(" "),
    });
  return entries;
}
