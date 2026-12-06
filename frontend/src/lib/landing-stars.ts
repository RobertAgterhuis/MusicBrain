// Design 01 (D-47): the well-known artists drawn as named stars around the landing hero. Real catalogue ids (checked against the full
// dump on 2026-12-06), so clicking a star travels to that artist. Positions are percentages of the viewport, kept clear of the hero.

export interface LandingStar {
  mbid: string;
  name: string;
  genreFamily: string;
  /** Percent of width / height. */
  x: number;
  y: number;
  /** 0 … 1: size and brightness. */
  mag: number;
}

export const LANDING_STARS: readonly LandingStar[] = [
  { mbid: "2f9ecbed-27be-40e6-abca-6de49d50299e", name: "Aretha Franklin", genreFamily: "soulrnb", x: 8.5, y: 37.5, mag: 0.9 },
  { mbid: "056e4f3e-d505-4dad-8ec1-d04f521cbb56", name: "Daft Punk", genreFamily: "electronic", x: 15.5, y: 44, mag: 0.55 },
  { mbid: "5700dcd4-c139-4f31-aa3e-6382b9af9032", name: "Kraftwerk", genreFamily: "electronic", x: 1.5, y: 66, mag: 0.8 },
  { mbid: "ed2ac1e9-d51d-4eff-a2c2-85e81abd6360", name: "Bob Marley", genreFamily: "reggae", x: 19, y: 70, mag: 0.45 },
  { mbid: "a6de8ef9-b1a1-4756-97aa-481bbb8a4069", name: "Joni Mitchell", genreFamily: "folk", x: 16, y: 84.5, mag: 0.85 },
  { mbid: "5441c29d-3602-4898-b1a1-b77fa23b8e50", name: "David Bowie", genreFamily: "rock", x: 84, y: 35.5, mag: 0.7 },
  { mbid: "bf2e15d0-4b77-469e-bfb4-f8414415baca", name: "Public Enemy", genreFamily: "hiphop", x: 73, y: 79, mag: 0.4 },
  { mbid: "381086ea-f511-4aba-bdf9-71c753dc5077", name: "Kendrick Lamar", genreFamily: "hiphop", x: 81.5, y: 73, mag: 0.9 },
  { mbid: "d43d12a1-2dc9-4257-a2fd-0a3bb1081b86", name: "Johnny Cash", genreFamily: "country", x: 87, y: 63, mag: 0.5 },
  { mbid: "2944824d-4c26-476f-a981-be849081942f", name: "Nina Simone", genreFamily: "jazz", x: 91, y: 52, mag: 0.6 },
  { mbid: "a74b1b7f-71a5-4011-9441-d0b5e4122711", name: "Radiohead", genreFamily: "rock", x: 88, y: 18, mag: 0.5 },
  { mbid: "6514cffa-fbe0-4965-ad88-e998ead8a82a", name: "Fela Kuti", genreFamily: "world", x: 6, y: 14, mag: 0.45 },
];

/** Faint constellation lines between stars (indices into LANDING_STARS) and two long ones crossing the sky. */
export const LANDING_LINES: readonly [number, number][] = [
  [0, 1],
  [1, 2],
  [1, 4],
  [6, 7],
  [7, 8],
  [5, 9],
  [5, 10],
  [11, 0],
];

/** The "Try" chips under the hero search (design 01). */
export const TRY_ARTISTS = {
  kingsX: { mbid: "c8f5272e-8a94-4807-9099-70181e92fc46", name: "King’s X", genreFamily: "rock" },
  boDiddley: { mbid: "bf659d74-0b61-488c-8a7d-594f43bed9e0", name: "Bo Diddley", genreFamily: "rock" },
  qotsa: { mbid: "7dc8f5bd-9d0b-4087-9f73-dc164950bbd8", name: "Queens of the Stone Age", genreFamily: "rock" },
  bjork: { mbid: "87c5dedd-371d-4a53-9f7f-80522fb7f3cb", name: "Björk", genreFamily: "other" },
} as const;
