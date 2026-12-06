// FR-092: a note is rendered sanitised whatever it contains (property test), and the BFF boundary checks targets and bodies.
import fc from "fast-check";
import { renderToStaticMarkup } from "react-dom/server";
import { describe, expect, it } from "vitest";
import { NoteMarkdown } from "@/components/notes/NoteMarkdown";
import { noteBody, noteTarget, safeNoteUrl } from "@/lib/notes";

const render = (body: string) => renderToStaticMarkup(<NoteMarkdown body={body} />);

const PAYLOADS = [
  "<script>alert(1)</script>",
  "<img src=x onerror=alert(1)>",
  "![x](https://example.org/x.png)",
  "[x](javascript:alert(1))",
  "[x](JaVaScRiPt:alert(1))",
  "[x](data:text/html;base64,PHNjcmlwdD4=)",
  "[x](vbscript:msgbox)",
  "<iframe src=https://evil.example></iframe>",
  '<a href="javascript:alert(1)">x</a>',
  "<svg onload=alert(1)>",
  "<style>body{display:none}</style>",
  "[x](  javascript:alert(1))",
  "<details open ontoggle=alert(1)>",
  "<!-- comment -->",
  "[ref]: javascript:alert(1)\n\n[x][ref]",
  "<https://example.org>",
  "**bold** _em_ `code` > quote",
  "\n\n# heading\n- item\n1. one\n",
];

/** Text is escaped (&lt;), so only real tags matter: their names, their attributes and the link targets. */
function assertSafe(html: string) {
  const tags = html.match(/<[a-z][^>]*>/gi) ?? [];
  for (const tag of tags) {
    const name = /^<([a-z0-9]+)/i.exec(tag)![1]!.toLowerCase();
    expect(["div", "p", "br", "em", "strong", "del", "a", "span", "ul", "ol", "li", "blockquote", "code", "pre", "hr"]).toContain(name);
    expect(tag).not.toMatch(/\son[a-z]+\s*=/i);
    expect(tag).not.toMatch(/\s(src|style|srcdoc|formaction)\s*=/i);
    if (name === "a") {
      expect(tag).toMatch(/href="(https?:|mailto:)/i);
      const rel = /rel="([^"]*)"/.exec(tag)?.[1]?.split(" ").sort();
      expect(rel).toEqual(["nofollow", "noopener", "noreferrer", "ugc"]);
      // 4.0m: a web link opens in its own tab, a mail link does not.
      if (/href="https?:/i.test(tag)) expect(tag).toMatch(/target="_blank"/);
      else expect(tag).not.toMatch(/target=/);
    }
  }
  expect(html).not.toMatch(/href="\s*(javascript|vbscript|data):/i);
}

describe("NoteMarkdown (sanitiser)", () => {
  it.each(PAYLOADS)("renders %j safely", (payload) => assertSafe(render(payload)));

  it("never lets script, event handlers, images or unsafe links through, whatever the mix (property)", () => {
    fc.assert(
      fc.property(fc.array(fc.oneof(fc.constantFrom(...PAYLOADS), fc.string({ maxLength: 40 })), { maxLength: 12 }), (parts) => {
        assertSafe(render(parts.join(fc.sample(fc.constantFrom(" ", "\n", "\n\n", ""), 1)[0]!)));
      }),
      { numRuns: 400, seed: 20261206 },
    );
  });

  it("keeps ordinary Markdown and safe links", () => {
    const html = render("Seen **live** in *1994*.\n\n- Paradiso\n\n[setlist](https://www.setlist.fm/x)");
    expect(html).toContain("<strong>live</strong>");
    expect(html).toContain("<em>1994</em>");
    expect(html).toContain("<li>Paradiso</li>");
    expect(html).toContain('href="https://www.setlist.fm/x"');
  });

  it("opens web links in a new tab and says so; mail links stay in the page (4.0m)", () => {
    const html = renderToStaticMarkup(
      <NoteMarkdown body={"[setlist](https://www.setlist.fm/x) [mail](mailto:a@example.org)"} newTabLabel="(opens in a new tab)" />,
    );
    expect(html).toContain('target="_blank"');
    expect(html).toContain('setlist<span class="sr-only"> (opens in a new tab)</span></a>');
    expect(html).toMatch(/<a href="mailto:a@example.org" rel="nofollow noopener noreferrer ugc" class="underline">mail<\/a>/);
  });
});

describe("note boundary", () => {
  it("accepts the three target kinds with a UUID only", () => {
    expect(noteTarget("artist", "C8F5272E-8A94-4807-9099-70181E92FC46")).toEqual({
      kind: "artist",
      target: "c8f5272e-8a94-4807-9099-70181e92fc46",
    });
    expect(noteTarget("release-group", "c8f5272e-8a94-4807-9099-70181e92fc46")?.kind).toBe("release-group");
    expect(noteTarget("label", "c8f5272e-8a94-4807-9099-70181e92fc46")).toBeNull();
    expect(noteTarget("artist", "../../admin")).toBeNull();
  });

  it("checks body and version shapes", () => {
    expect(noteBody({ body: "x", version: null })).toEqual({ body: "x", version: null });
    expect(noteBody({ body: "x", version: 2 })).toEqual({ body: "x", version: 2 });
    expect(noteBody({ body: "x".repeat(10_001) })).toBeNull();
    expect(noteBody({ body: "x", version: 0 })).toBeNull();
    expect(noteBody({ body: 1 })).toBeNull();
    expect(noteBody(null)).toBeNull();
  });

  it("allows only web and mail links", () => {
    expect(safeNoteUrl("https://example.org/a b")).toBe("https://example.org/a%20b");
    expect(safeNoteUrl("mailto:someone@example.invalid")).toBe("mailto:someone@example.invalid");
    expect(safeNoteUrl("/relative")).toBeNull();
    expect(safeNoteUrl("javascript:alert(1)")).toBeNull();
    expect(safeNoteUrl("https://")).toBeNull();
  });
});
