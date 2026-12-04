// Genre family → token colour (design system §3). The API sends the family in lower case without separators
// ("hiphop", "soulrnb"); the tokens use kebab case.
import { tokens } from "@sonstellation/design-tokens";

export const GENRE_FAMILIES = [
  "rock",
  "metal",
  "punk",
  "pop",
  "electronic",
  "hiphop",
  "jazz",
  "blues",
  "soulrnb",
  "folk",
  "country",
  "classical",
  "reggae",
  "latin",
  "world",
  "other",
] as const;
export type GenreFamily = (typeof GENRE_FAMILIES)[number];

const TOKEN_KEY: Record<GenreFamily, keyof typeof tokens.color.genre> = {
  rock: "rock",
  metal: "metal",
  punk: "punk",
  pop: "pop",
  electronic: "electronic",
  hiphop: "hip-hop",
  jazz: "jazz",
  blues: "blues",
  soulrnb: "soul-rnb",
  folk: "folk",
  country: "country",
  classical: "classical",
  reggae: "reggae",
  latin: "latin",
  world: "world",
  other: "other",
};

export function genreFamily(value: string | null | undefined): GenreFamily {
  const v = (value ?? "").toLowerCase();
  return (GENRE_FAMILIES as readonly string[]).includes(v) ? (v as GenreFamily) : "other";
}

export function genreColour(value: string | null | undefined): string {
  return tokens.color.genre[TOKEN_KEY[genreFamily(value)]];
}
