// D-55 help system: the Markdown dialect, the search scorer, the glossary and release-note parsers, and the guides themselves (both
// languages parse, carry the same ids, link only to sections that exist, use only screenshots that exist).
import { existsSync, readFileSync } from "node:fs";
import { join } from "node:path";
import { describe, expect, it } from "vitest";
import { buildGlossary, letterOf, apiKey, parseDutchDefinitions, parseTerminology, termId } from "@/lib/help/glossary";
import { GLOSSARY_META } from "@/lib/help/glossary-meta";
import { DIAGRAM_NAMES, GUIDES, MARKDOWN_GUIDES, parseHelpRef } from "@/lib/help/guides";
import { focusHelpHeading, helpHeadingId } from "@/lib/help/focus";
import {
  anchorsOf,
  foldAccents,
  inlineText,
  linkTarget,
  parseGuide,
  parseInline,
  RESERVED_IDS,
  slugify,
  tableCells,
  type Block,
  type Guide,
  type Inline,
} from "@/lib/help/markdown";
import { parseReleaseNotes } from "@/lib/help/releases";
import {
  indexGuide,
  MAX_QUERY_LENGTH,
  MAX_QUERY_WORDS,
  normalise,
  prepare,
  search,
  snippet,
  wordStartMatch,
  type SearchEntry,
} from "@/lib/help/search";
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
    expect(slugify("Ångström · Mötley Crüe 2")).toBe("angstrom-motley-crue-2");
  });

  it("folds accents the same way for slugs, search and glossary letters", () => {
    expect(foldAccents("Élan Ça ñ ü")).toBe("Elan Ca n u");
    expect(foldAccents("ﬁ")).toBe("fi");
    expect(normalise("Mötley — Crüe!")).toBe("motley crue");
  });

  it("splits a table row into trimmed cells", () => {
    expect(tableCells("| a | **b** |  c |")).toEqual(["a", "**b**", "c"]);
    expect(tableCells("  |x|y|  ")).toEqual(["x", "y"]);
    expect(tableCells("| a || c |")).toEqual(["a", "", "c"]);
  });

  it("allows only web, in-page and same-site link targets; everything else stays text", () => {
    expect(linkTarget("https://musicbrainz.org/")).toBe("external");
    expect(linkTarget("HTTP://example.org/x")).toBe("external");
    expect(linkTarget("#rule")).toBe("anchor");
    expect(linkTarget("/help/paths#rule")).toBe("internal");
    expect(linkTarget("/")).toBe("internal");
    for (const bad of [
      "javascript:alert(1)",
      "JavaScript:alert(1)",
      "data:text/html,x",
      "mailto:someone@example.org",
      "//evil.example/x",
      "/\\evil.example/x",
      "https:/missing-slash",
      "https://",
      "help/paths",
      "#",
      "vbscript:x",
    ])
      expect(linkTarget(bad), bad).toBeNull();
  });

  it("reserves the ids the help pages use themselves", () => {
    expect(RESERVED_IDS).toEqual(expect.arrayContaining(["main", "all-releases"]));
    expect(() => parseGuide("---\ntitle: x\n---\n## Main {#main}\n")).toThrow(/reserved/);
    expect(() => parseGuide("---\ntitle: x\n---\n## A {#a}\n### Main\n")).toThrow(/reserved/);
    expect(() => parseGuide("---\ntitle: x\n---\n## A {#a}\n### All releases\n")).toThrow(/reserved/);
    // A section's heading carries `{id}-title`; a subtopic may not take it.
    expect(() => parseGuide("---\ntitle: x\n---\n## A {#a}\n### A title\n")).toThrow(/Duplicate/);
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

  it(`uses at most ${MAX_QUERY_WORDS} distinct words of a query`, () => {
    expect(MAX_QUERY_LENGTH).toBe(200);
    const ten = Array.from({ length: MAX_QUERY_WORDS }, () => "story").join(" ");
    // Repeats count once, so the 11th distinct word still counts here …
    expect(search(index, `${ten} zebra`)).toEqual([]);
    // … but beyond ten distinct words the rest is ignored.
    const distinct = ["story", "route", "tell", "the", "of", "a", "stor", "rou", "tel", "sto"];
    expect(new Set(distinct).size).toBe(MAX_QUERY_WORDS);
    expect(search(index, distinct.join(" ")).map((h) => h.entry.anchor)).toEqual(["narration"]);
    expect(search(index, `${distinct.join(" ")} zebra`).map((h) => h.entry.anchor)).toEqual(["narration"]);
  });
});

describe("help search focus", () => {
  const heading = (id: string) => {
    const el = { id, focused: false, focus: () => (el.focused = true) };
    return el;
  };
  const fakeDoc = (guide: string | null, ids: string[]) => {
    const els = new Map(ids.map((id) => [id, heading(id)]));
    return {
      els,
      doc: {
        querySelector: (sel: string) => (guide && sel === `main#main[data-guide="${guide}"]` ? ({} as Element) : null),
        getElementById: (id: string) => (els.get(id) as unknown as HTMLElement) ?? null,
      },
    };
  };

  it("names the heading of a section (its h2) and of a subtopic (the h3 itself)", () => {
    const { doc } = fakeDoc("paths", ["rule", "rule-title", "sub"]);
    expect(helpHeadingId(doc, "rule")).toBe("rule-title");
    expect(helpHeadingId(doc, "sub")).toBe("sub");
    expect(helpHeadingId(doc, "missing")).toBeNull();
  });

  it("focuses the heading once the target guide is on screen, never the old page's", async () => {
    const frames: (() => void)[] = [];
    const raf = (cb: () => void) => frames.push(cb);
    let state = fakeDoc("explore", ["rule", "rule-title"]);
    const view = {
      get doc() {
        return state.doc;
      },
    };
    const done = focusHelpHeading(() => view.doc, "paths", "rule", { raf, maxFrames: 10 });
    frames.shift()!();
    expect(state.els.get("rule-title")!.focused).toBe(false);
    const old = state;
    state = fakeDoc("paths", ["rule", "rule-title"]);
    frames.shift()!();
    expect(await done).toBe(true);
    expect(state.els.get("rule-title")!.focused).toBe(true);
    expect(old.els.get("rule-title")!.focused).toBe(false);
  });

  it("gives up after the frame budget", async () => {
    const frames: (() => void)[] = [];
    const done = focusHelpHeading(() => fakeDoc(null, []).doc, "paths", "rule", { raf: (cb) => frames.push(cb), maxFrames: 3 });
    while (frames.length) frames.shift()!();
    expect(await done).toBe(false);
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

  it("refuses two terms that would share an anchor id on the glossary page", () => {
    const row = (key: string) => ({ key, concept: key, en: key, nl: key, definition: "D." });
    const m = { explainedIn: "/help/explore#search", related: [] };
    const twins = [row("member_of"), row("member-of")];
    expect(() => buildGlossary("en", twins, new Map(), { member_of: m, "member-of": m })).toThrow(/anchor id "term-member-of"/);
  });

  it("filters on word starts only (also after punctuation), ignoring case and accents", () => {
    expect(wordStartMatch("Artist A person or a group", "art")).toBe(true);
    expect(wordStartMatch("Artist A person or a group", "tist")).toBe(false);
    expect(wordStartMatch("Artist A person or a group", "pers GROUP")).toBe(true);
    expect(wordStartMatch("Artist A person or a group", "pers zebra")).toBe(false);
    expect(wordStartMatch("+N more … Neighbours (cap)", "cap")).toBe(true);
    expect(wordStartMatch("Ça va, side-project", "ca project")).toBe(true);
    expect(wordStartMatch("anything", "  ")).toBe(true);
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

  it("refuses two releases with the same anchor, or one on an id the page uses itself", () => {
    const base = fixture("release.md");
    const twin = base.replace("## v1.0.0", "## v1-1.0").replace("| v1.0.0 |", "| v1-1.0 |");
    expect(() => parseReleaseNotes(twin)).toThrow(/anchor "v1-1-0"/);
    const reserved = base.replace("## v1.0.0", "## All releases").replace("| v1.0.0 |", "| All releases |");
    expect(() => parseReleaseNotes(reserved)).toThrow(/reserved/);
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

  /** Every link in the help's own text, per locale: the guides, the glossary definitions and the release notes, with the ids on that page. */
  const linkSources = (locale: "en" | "nl") => {
    const rows = parseTerminology(sources.terminology);
    const dutch = parseDutchDefinitions(sources.terminologyNl);
    const glossary = buildGlossary(locale, rows, dutch, GLOSSARY_META);
    const notes = parseReleaseNotes(locale === "en" ? sources.releaseEn : sources.releaseNl);
    return [
      ...MARKDOWN_GUIDES.map((slug) => ({
        page: slug,
        ids: anchorsOf(guides[locale][slug]!),
        hrefs: allBlocks(guides[locale][slug]!).flatMap(inlineOf).flatMap(linksIn),
      })),
      {
        page: "glossary",
        ids: new Set(glossary.map((t) => termId(t.key))),
        hrefs: glossary.flatMap((t) => linksIn(parseInline(t.definition))),
      },
      {
        page: "releases",
        ids: new Set(["all-releases", ...notes.releases.map((r) => r.anchor)]),
        hrefs: [
          ...linksIn(notes.intro),
          ...notes.table.flatMap((r) => linksIn(r.highlights)),
          ...notes.releases.flatMap((r) => [...linksIn(r.summary), ...r.groups.flatMap((g) => g.items.flatMap(linksIn))]),
        ],
      },
    ];
  };

  it("link only to safe targets and to guide sections that exist (guides, glossary, release notes)", () => {
    for (const locale of ["en", "nl"] as const)
      for (const { page, ids, hrefs } of linkSources(locale))
        for (const href of hrefs) {
          const where = `${locale}/${page}: ${href}`;
          const kind = linkTarget(href);
          expect(kind, where).not.toBeNull();
          if (kind === "external") continue;
          if (kind === "anchor") {
            expect(ids.has(href.slice(1)), where).toBe(true);
            continue;
          }
          const ref = parseHelpRef(href);
          expect(ref, where).not.toBeNull();
          expect(
            GUIDES.some((g) => g.slug === ref!.slug),
            where,
          ).toBe(true);
          if (ref!.section && MARKDOWN_GUIDES.includes(ref!.slug))
            expect(anchorsOf(guides[locale][ref!.slug]!).has(ref!.section), where).toBe(true);
        }
  });

  it("give every release and every glossary term its own anchor id", () => {
    for (const locale of ["en", "nl"] as const) {
      const notes = parseReleaseNotes(locale === "en" ? sources.releaseEn : sources.releaseNl);
      const anchors = notes.releases.map((r) => r.anchor);
      expect(new Set(anchors).size, `${locale} releases`).toBe(anchors.length);
      for (const a of anchors) expect(RESERVED_IDS, a).not.toContain(a);
      const glossary = buildGlossary(
        locale,
        parseTerminology(sources.terminology),
        parseDutchDefinitions(sources.terminologyNl),
        GLOSSARY_META,
      );
      const ids = glossary.map((t) => termId(t.key));
      expect(new Set(ids).size, `${locale} glossary`).toBe(ids.length);
      for (const id of ids) expect(RESERVED_IDS, id).not.toContain(id);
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
