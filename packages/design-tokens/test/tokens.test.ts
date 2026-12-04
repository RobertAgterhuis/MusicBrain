// Deterministic checks of the token set (ADR 0006): WCAG contrast of text on the sky, and completeness of the
// relation-type and genre-family vocabularies of the domain model (docs/domain-model.md).
import { describe, expect, it } from "vitest";
import flat from "../dist/tokens.json";

type Flat = Record<string, { type: string; value: unknown; css: string }>;
const tokens = flat as Flat;
const color = (path: string): string => {
  const t = tokens[path];
  if (!t) throw new Error(`missing token ${path}`);
  return String(t.value);
};

function luminance(hex: string): number {
  const n = parseInt(hex.replace("#", ""), 16);
  const ch = [(n >> 16) & 255, (n >> 8) & 255, n & 255].map((c) => {
    const s = c / 255;
    return s <= 0.03928 ? s / 12.92 : ((s + 0.055) / 1.055) ** 2.4;
  });
  return 0.2126 * ch[0] + 0.7152 * ch[1] + 0.0722 * ch[2];
}
const contrast = (a: string, b: string) => {
  const [l1, l2] = [luminance(a), luminance(b)].sort((x, y) => y - x);
  return (l1 + 0.05) / (l2 + 0.05);
};

describe("text contrast (WCAG 2.1 AA, FR-100)", () => {
  const backgrounds = ["color.sky.950", "color.sky.900"];
  const texts: Array<[string, number]> = [
    ["color.text.primary", 7],
    ["color.text.secondary", 7],
    ["color.text.muted", 4.5],
    ["color.accent.starlight", 4.5],
    ["color.personal.aurora", 4.5],
  ];
  for (const bg of backgrounds)
    for (const [fg, min] of texts)
      it(`${fg} on ${bg} ≥ ${min}:1`, () => expect(contrast(color(fg), color(bg))).toBeGreaterThanOrEqual(min));
});

describe("vocabulary completeness", () => {
  // RelationType of the domain model + the personal link (FR-011, FR-093)
  const relationTypes = [
    "member-of",
    "side-project",
    "solo-project",
    "collaboration",
    "featured-on",
    "credit",
    "similar-to",
    "influenced-by",
    "personal",
  ];
  it.each(relationTypes)("edge style exists for %s", (rt) => {
    expect(tokens[`edge.${rt}.style`]).toBeDefined();
    expect(tokens[`edge.${rt}.width`]).toBeDefined();
  });
  // GenreFamily of the domain model (FR-012)
  const families = [
    "rock",
    "metal",
    "punk",
    "pop",
    "electronic",
    "hip-hop",
    "jazz",
    "blues",
    "folk",
    "country",
    "classical",
    "reggae",
    "latin",
    "world",
    "soul-rnb",
    "other",
  ];
  it.each(families)("genre colour exists for %s", (f) => expect(color(`color.genre.${f}`)).toMatch(/^#[0-9A-F]{6}$/i));
  it("genre colours are unique", () => {
    const values = families.map((f) => color(`color.genre.${f}`).toUpperCase());
    expect(new Set(values).size).toBe(values.length);
  });
});
