// D-55 help system: the Markdown dialect, the search scorer, the glossary and release-note parsers, and the guides themselves (both
// languages parse, carry the same ids, link only to sections that exist, use only screenshots that exist).
import { existsSync, readFileSync } from "node:fs";
import { join } from "node:path";
import { describe, expect, it } from "vitest";
import { buildGlossary, letterOf, apiKey, parseDutchDefinitions, parseTerminology, termId } from "@/lib/help/glossary";
import { GLOSSARY_META } from "@/lib/help/glossary-meta";
import { DIAGRAM_NAMES, GUIDES, MARKDOWN_GUIDES, parseHelpRef } from "@/lib/help/guides";
import { anchorsOf, inlineText, parseGuide, parseInline, slugify, type Block, type Guide, type Inline } from "@/lib/help/markdown";
import { parseReleaseNotes } from "@/lib/help/releases";
import { indexGuide, normalise, prepare, search, snippet, type SearchEntry } from "@/lib/help/search";
import sources from "@/lib/help/generated/sources.json";

const fixture = (name: string) => readFileSync(join(__dirname, "fixtures", "help", name), "utf8");

describe("help Markdown dialect", () => {
  const guide = parseGuide(`---
title: A guide
summary: What it is.
---

Intro paragraph.

## First section {#first}

A paragraph with **bold**, *italic*, \`code\` and a [link](/help/paths#rule)
that continues on the next line.

### A subtopic

- one
- two
  continued

1. step one
2. step two

> **Note:** a callout
>
> second paragraph

| Head | Other |
|---|---|
| a | **b** |

![The caption](shot:landing)

{{diagram:technical}}

## Second {#second}

### Named {#named-sub}
Text.
`);

  it("reads front matter, intro and sections", () => {
    expect(guide.title).toBe("A guide");
    expect(guide.summary).toBe("What it is.");
    expect(guide.intro).toEqual([{ t: "p", c: [{ t: "text", v: "Intro paragraph." }] }]);
    expect(guide.sections.map((s) => [s.id, s.title])).toEqual([
      ["first", "First section"],
      ["second", "Second"],
    ]);
  });

  it("parses every block kind", () => {
    const kinds = guide.sections[0]!.blocks.map((b) => b.t);
    expect(kinds).toEqual(["p", "h3", "ul", "ol", "note", "table", "figure", "diagram"]);
    const [p, h3, ul, ol, note, table, figure, diagram] = guide.sections[0]!.blocks as [
      Block,
      Block,
      Block,
      Block,
      Block,
      Block,
      Block,
      Block,
    ];
    expect(inlineText((p as { c: Inline[] }).c)).toBe("A paragraph with bold, italic, code and a link that continues on the next line.");
    expect(h3).toMatchObject({ t: "h3", id: "a-subtopic" });
    expect(ul).toMatchObject({ t: "ul", items: [[{ t: "text", v: "one" }], [{ t: "text", v: "two continued" }]] });
    expect(ol).toMatchObject({ t: "ol" });
    expect((ol as { items: Inline[][] }).items).toHaveLength(2);
    expect((note as { paragraphs: Inline[][] }).paragraphs.map(inlineText)).toEqual(["Note: a callout", "second paragraph"]);
    expect(table).toMatchObject({ t: "table", rows: [[[{ t: "text", v: "a" }], [{ t: "strong" }]]] });
    expect(figure).toMatchObject({ t: "figure", name: "landing", caption: [{ t: "text", v: "The caption" }] });
    expect(diagram).toEqual({ t: "diagram", name: "technical" });
    expect(guide.sections[1]!.blocks[0]).toMatchObject({ t: "h3", id: "named-sub" });
    expect([...anchorsOf(guide)]).toEqual(["first", "a-subtopic", "second", "named-sub"]);
  });

  it("parses inline markup and keeps unclosed markers as text", () => {
    expect(parseInline("a **b** *c* `d` [e](https://x.org) f")).toEqual([
      { t: "text", v: "a " },
      { t: "strong", c: [{ t: "text", v: "b" }] },
      { t: "text", v: " " },
      { t: "em", c: [{ t: "text", v: "c" }] },
      { t: "text", v: " " },
      { t: "code", v: "d" },
      { t: "text", v: " " },
      { t: "link", href: "https://x.org", c: [{ t: "text", v: "e" }] },
      { t: "text", v: " f" },
    ]);
    expect(parseInline("2 * 3 and `open")).toEqual([{ t: "text", v: "2 * 3 and `open" }]);
  });

  it("refuses structural mistakes", () => {
    expect(() => parseGuide("no front matter")).toThrow(/front matter/);
    expect(() => parseGuide("---\ntitle: x\n---\n## No id\n")).toThrow(/needs an id/);
    expect(() => parseGuide("---\ntitle: x\n---\n## A {#a}\n### A {#a}\n")).toThrow(/Duplicate/);
    expect(() => parseGuide("---\ntitle: x\n---\n## A {#Bad_Id}\n")).toThrow(/Invalid heading id/);
    expect(() => parseGuide("---\ntitle: x\n---\n## A {#a}\n| a |\n| b |\n")).toThrow(/header row/);
  });

  it("slugifies titles", () => {
    expect(slugify("Écoute — Listen along!")).toBe("ecoute-listen-along");
  });
});

describe("help search", () => {
  const entries: SearchEntry[] = [
    {
      guide: "paths",
      guideTitle: "Routes",
      anchor: "narration",
      topic: "The story of a route",
      subtopic: null,
      text: "Tell the story of a route.",
    },
    { guide: "paths", guideTitle: "Routes", anchor: "rule", topic: "How the route is chosen", subtopic: null, text: "Fewest steps first." },
    {
      guide: "time",
      guideTitle: "Time",
      anchor: "play",
      topic: "Play through time",
      subtopic: null,
      text: "One year per step, then the story ends.",
    },
    { guide: "explore", guideTitle: "Sky", anchor: "sky", topic: "The sky", subtopic: "Colours", text: "Genre family sets the colour." },
  ];
  const index = prepare(entries);

  it("needs every word and ranks a title hit above a text hit", () => {
    expect(search(index, "story").map((h) => h.entry.anchor)).toEqual(["narration", "play"]);
    expect(search(index, "story route").map((h) => h.entry.anchor)).toEqual(["narration"]);
    expect(search(index, "story zebra")).toEqual([]);
    expect(search(index, "   ")).toEqual([]);
  });

  it("matches prefixes of three letters or more, ignoring case and accents", () => {
    expect(search(index, "COLOU").map((h) => h.entry.anchor)).toEqual(["sky"]);
    expect(search(index, "géńre").map((h) => h.entry.anchor)).toEqual(["sky"]);
    expect(search(index, "co")).toEqual([]);
  });

  it("weighs rarer words more and gives the whole phrase a bonus", () => {
    const hits = search(index, "steps first");
    expect(hits[0]!.entry.anchor).toBe("rule");
    expect(hits[0]!.score).toBeGreaterThan(0);
  });

  it("indexes sections and subtopics of a guide", () => {
    const g = parseGuide("---\ntitle: G\n---\n## S {#s}\nText one.\n### Sub {#sub}\nText two.\n");
    expect(indexGuide("g", g)).toEqual([
      { guide: "g", guideTitle: "G", anchor: "s", topic: "S", subtopic: null, text: "Text one." },
      { guide: "g", guideTitle: "G", anchor: "sub", topic: "S", subtopic: "Sub", text: "Text two." },
    ]);
  });

  it("cuts a snippet around the first hit on word boundaries", () => {
    const text = `${"word ".repeat(60)}needle and the rest of the sentence ${"tail ".repeat(40)}`;
    const s = snippet(text.trim(), ["needle"]);
    expect(s.startsWith("… ")).toBe(true);
    expect(s.endsWith(" …")).toBe(true);
    expect(s).toContain("needle");
    expect(snippet("short text", ["x"])).toBe("short text");
    expect(normalise("Ça va? Oké!")).toBe("ca va oke");
  });
});

describe("glossary parser", () => {
  const rows = parseTerminology(fixture("terminology.md"));
  const dutch = parseDutchDefinitions(fixture("terminology.nl.md"));
  const meta = {
    artist: { explainedIn: "/help/explore#search", related: ["cluster"] },
    at: { explainedIn: "/help/time#time-panel", related: [] },
    cluster: { explainedIn: "/help/lenses#clusters", related: [] },
    evidence: { explainedIn: "/help/paths#grounding", related: ["artist"] },
  };

  it("reads the concept tables only, keyed by the first API name", () => {
    expect(rows.map((r) => r.key)).toEqual(["artist", "at", "cluster", "evidence"]);
    expect(rows[2]).toMatchObject({ en: "+N more …", nl: "+N meer …" });
    expect(apiKey("`evidence` / `evidenceRelationIds`")).toBe("evidence");
    expect(apiKey("none")).toBeNull();
    expect(dutch.get("at")).toBe("Toont de hemel in een jaar.");
  });

  it("builds a sorted glossary per language with links and letters", () => {
    const en = buildGlossary("en", rows, dutch, meta);
    expect(en.map((t) => t.term)).toEqual(["+N more …", "Artist", "Source", "Time slider"]);
    expect(en[1]).toMatchObject({ key: "artist", explainedIn: "/help/explore#search", related: ["cluster"] });
    const nl = buildGlossary("nl", rows, dutch, meta);
    expect(nl.map((t) => t.term)).toEqual(["+N meer …", "Artiest", "Bron", "Tijdlijn"]);
    expect(nl.find((t) => t.key === "at")!.definition).toBe("Toont de hemel in een jaar.");
    expect(letterOf("+N more")).toBe("#");
    expect(letterOf("Élan")).toBe("E");
    expect(termId("member_of")).toBe("term-member-of");
  });

  it("refuses incomplete sources", () => {
    expect(() => buildGlossary("en", rows, dutch, { ...meta, at: undefined } as never)).toThrow(/glossary-meta/);
    expect(() => buildGlossary("nl", rows, new Map(), meta)).toThrow(/Dutch definition/);
    expect(() => parseTerminology("## Domain\n\n| Concept | a | b | c | d |\n|---|---|---|---|---|\n| X | Y | Z | none | D |\n")).toThrow(
      /incomplete/,
    );
  });
});

describe("release notes parser", () => {
  const notes = parseReleaseNotes(fixture("release.md"));

  it("reads the table and every release with its groups", () => {
    expect(notes.title).toBe("Product — release notes");
    expect(inlineText(notes.intro)).toBe("Every release, newest first.");
    expect(notes.table.map((r) => [r.version, r.date])).toEqual([
      ["v1.1.0", "2 January 2027"],
      ["v1.0.0", "1 December 2026"],
    ]);
    const [latest, first] = notes.releases;
    expect(latest).toMatchObject({ version: "v1.1.0", anchor: "v1-1-0", date: "2 January 2027" });
    expect(inlineText(latest!.summary)).toBe("The second release, in two lines.");
    expect(latest!.groups.map((g) => [g.kind, g.items.map(inlineText)])).toEqual([
      ["new", ["Maps: keep your journeys across two lines.", "code item"]],
      ["fixed", ["A bug — now fixed."]],
    ]);
    expect(first!.groups[0]!.kind).toBe("improved");
  });

  it("refuses a release without date, summary, groups or table row", () => {
    const base = fixture("release.md");
    expect(() => parseReleaseNotes(base.replace("*2 January 2027*\n", ""))).toThrow(/date/);
    expect(() => parseReleaseNotes(base.replace("| v1.0.0 | 1 December 2026 | First |\n", ""))).toThrow(/no row/);
    expect(() => parseReleaseNotes(base.replace("### Improved\n- Everything.\n", ""))).toThrow(/group/);
    expect(() => parseReleaseNotes(base.replace("### Fixed", "### Other"))).toThrow(/Unknown release group/);
  });
});

describe("the guides", () => {
  const dir = join(process.cwd(), "content", "help");
  const load = (locale: string, slug: string): Guide => parseGuide(readFileSync(join(dir, locale, `${slug}.md`), "utf8"));
  const guides = Object.fromEntries(
    ["en", "nl"].map((l) => [l, Object.fromEntries(MARKDOWN_GUIDES.map((s) => [s, load(l, s)]))]),
  ) as Record<"en" | "nl", Record<string, Guide>>;

  const allBlocks = (g: Guide) => [...g.intro, ...g.sections.flatMap((s) => s.blocks)];
  const linksIn = (nodes: Inline[]): string[] =>
    nodes.flatMap((n) => (n.t === "link" ? [n.href, ...linksIn(n.c)] : n.t === "strong" || n.t === "em" ? linksIn(n.c) : []));
  const inlineOf = (b: Block): Inline[][] =>
    b.t === "p" || b.t === "h3"
      ? [b.c]
      : b.t === "ul" || b.t === "ol"
        ? b.items
        : b.t === "note"
          ? b.paragraphs
          : b.t === "table"
            ? [...b.head, ...b.rows.flat()]
            : b.t === "figure"
              ? [b.caption]
              : [];

  it("have the same sections and subtopics in English and Dutch", () => {
    for (const slug of MARKDOWN_GUIDES) expect([...anchorsOf(guides.nl[slug]!)], slug).toEqual([...anchorsOf(guides.en[slug]!)]);
  });

  it("link only to guide sections that exist", () => {
    for (const locale of ["en", "nl"] as const)
      for (const slug of MARKDOWN_GUIDES)
        for (const href of allBlocks(guides[locale][slug]!).flatMap(inlineOf).flatMap(linksIn)) {
          if (/^https?:\/\//.test(href)) continue;
          if (href.startsWith("#")) {
            expect(anchorsOf(guides[locale][slug]!).has(href.slice(1)), `${locale}/${slug}: ${href}`).toBe(true);
            continue;
          }
          const ref = parseHelpRef(href);
          expect(ref, `${locale}/${slug}: ${href}`).not.toBeNull();
          expect(
            GUIDES.some((g) => g.slug === ref!.slug),
            href,
          ).toBe(true);
          if (ref!.section && MARKDOWN_GUIDES.includes(ref!.slug))
            expect(anchorsOf(guides[locale][ref!.slug]!).has(ref!.section), `${locale}/${slug}: ${href}`).toBe(true);
        }
  });

  it("use only screenshots that exist, and only known diagrams", () => {
    for (const locale of ["en", "nl"] as const)
      for (const slug of MARKDOWN_GUIDES)
        for (const b of allBlocks(guides[locale][slug]!)) {
          if (b.t === "figure")
            expect(existsSync(join(process.cwd(), "public", "help", locale, `${b.name}.png`)), `${locale}/${b.name}`).toBe(true);
          if (b.t === "diagram") expect(DIAGRAM_NAMES as readonly string[]).toContain(b.name);
        }
  });

  it("have a glossary whose every term is explained in a section that exists and relates to real terms", () => {
    const rows = parseTerminology(sources.terminology);
    const dutch = parseDutchDefinitions(sources.terminologyNl);
    expect(Object.keys(GLOSSARY_META).sort()).toEqual(rows.map((r) => r.key).sort());
    for (const locale of ["en", "nl"] as const)
      for (const term of buildGlossary(locale, rows, dutch, GLOSSARY_META)) {
        const ref = parseHelpRef(term.explainedIn)!;
        expect(anchorsOf(guides[locale][ref.slug]!).has(ref.section!), `${term.key} → ${term.explainedIn}`).toBe(true);
        for (const r of term.related)
          expect(
            rows.some((x) => x.key === r),
            `${term.key} → ${r}`,
          ).toBe(true);
      }
  });

  it("parse the release notes in both languages", () => {
    expect(parseReleaseNotes(sources.releaseEn).releases.length).toBeGreaterThan(0);
    expect(parseReleaseNotes(sources.releaseNl).releases.map((r) => r.groups.map((g) => g.kind))).toEqual(
      parseReleaseNotes(sources.releaseEn).releases.map((r) => r.groups.map((g) => g.kind)),
    );
  });
});

describe("generated/sources.json", () => {
  it("is in step with docs/Terminology*.md and release*.md (run `npm run help:sources` after editing them)", () => {
    const root = join(process.cwd(), "..");
    const read = (p: string) => readFileSync(join(root, p), "utf8").replace(/\r\n/g, "\n");
    expect(sources).toEqual({
      terminology: read("docs/Terminology.md"),
      terminologyNl: read("docs/Terminology.nl.md"),
      releaseEn: read("release.md"),
      releaseNl: read("release.nl.md"),
    });
  });
});
