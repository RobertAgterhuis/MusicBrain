// Deterministic fixture shared by both renderers: 2,000 nodes, ~3,000 edges, 8 relation types (FR-011).
export const RELATION_TYPES = [
  "member_of", "side_project", "solo_project", "collaboration", "featured_on", "credit", "similar_to", "influenced_by",
] as const;
export type RelationType = (typeof RELATION_TYPES)[number];

/** Depth layer per relation type, as in the v3 prototype: members closest, sound-alikes furthest. */
export const DEPTH_BY_TYPE: Record<RelationType, number> = {
  member_of: 0.22, side_project: 0.12, solo_project: 0.1, collaboration: 0.0, featured_on: -0.05, credit: -0.12, similar_to: -0.25, influenced_by: -0.18,
};

/** Edge style per type: 0 solid, 1 dashed, 2 aurora (soft, opinion), 3 thin (credit). */
export const STYLE_BY_TYPE: Record<RelationType, number> = {
  member_of: 0, side_project: 0, solo_project: 0, collaboration: 1, featured_on: 1, credit: 3, similar_to: 2, influenced_by: 0,
};

export const GENRE_COLORS = ["#FF8A5B", "#8FA8FF", "#FF5D73", "#F5C66B", "#5CE1E6", "#B48CFF", "#7BE495", "#FF7AC6"];

export interface Fixture {
  readonly nodeCount: number;
  readonly genre: Uint8Array;
  readonly prominence: Float32Array; // 0..1 percentile of degree
  readonly isGroup: Uint8Array;
  readonly labels: string[];
  readonly edgeSource: Uint16Array;
  readonly edgeTarget: Uint16Array;
  readonly edgeType: Uint8Array;
  readonly dominantType: Uint8Array; // per node, index into RELATION_TYPES
}

/** mulberry32: small, documented, platform-independent seeded PRNG. */
export function prng(seed: number): () => number {
  let a = seed >>> 0;
  return () => {
    a = (a + 0x6d2b79f5) >>> 0;
    let t = a;
    t = Math.imul(t ^ (t >>> 15), t | 1);
    t ^= t + Math.imul(t ^ (t >>> 7), t | 61);
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

const TYPE_WEIGHTS: [RelationType, number][] = [
  ["member_of", 0.35], ["side_project", 0.08], ["solo_project", 0.04], ["collaboration", 0.15],
  ["featured_on", 0.08], ["credit", 0.15], ["similar_to", 0.1], ["influenced_by", 0.05],
];

export function buildFixture(seed = 1979, nodeCount = 2000, edgeCount = 3000): Fixture {
  const rnd = prng(seed);
  const genre = new Uint8Array(nodeCount);
  const isGroup = new Uint8Array(nodeCount);
  const labels: string[] = [];
  for (let i = 0; i < nodeCount; i++) {
    genre[i] = Math.floor(rnd() * GENRE_COLORS.length);
    isGroup[i] = rnd() < 0.3 ? 1 : 0;
    labels.push(`${isGroup[i] ? "Band" : "Artist"} ${i.toString(36).toUpperCase()}`);
  }
  const degree = new Uint32Array(nodeCount);
  const typeCount = new Uint16Array(nodeCount * RELATION_TYPES.length);
  const seen = new Set<number>();
  const src = new Uint16Array(edgeCount), dst = new Uint16Array(edgeCount), typ = new Uint8Array(edgeCount);
  let e = 0;
  // Preferential attachment within genre-ish communities gives hubs and clusters like real music graphs.
  while (e < edgeCount) {
    const a = Math.floor(rnd() * nodeCount);
    let b: number;
    if (e > 0 && rnd() < 0.55) {
      const pick = Math.floor(rnd() * e);
      b = rnd() < 0.5 ? src[pick] : dst[pick];
    } else {
      b = Math.floor(rnd() * nodeCount);
    }
    if (a === b) continue;
    const key = a < b ? a * nodeCount + b : b * nodeCount + a;
    if (seen.has(key)) continue;
    seen.add(key);
    let r = rnd(), t: RelationType = "member_of";
    for (const [name, w] of TYPE_WEIGHTS) { if (r < w) { t = name; break; } r -= w; }
    src[e] = a; dst[e] = b; typ[e] = RELATION_TYPES.indexOf(t);
    degree[a]++; degree[b]++;
    typeCount[a * RELATION_TYPES.length + typ[e]]++; typeCount[b * RELATION_TYPES.length + typ[e]]++;
    e++;
  }
  const order = Array.from(degree.keys()).sort((x, y) => degree[x] - degree[y] || x - y);
  const prominence = new Float32Array(nodeCount);
  order.forEach((node, rank) => { prominence[node] = rank / (nodeCount - 1); });
  const dominantType = new Uint8Array(nodeCount);
  for (let i = 0; i < nodeCount; i++) {
    let best = 0;
    for (let t = 1; t < RELATION_TYPES.length; t++) if (typeCount[i * RELATION_TYPES.length + t] > typeCount[i * RELATION_TYPES.length + best]) best = t;
    dominantType[i] = best;
  }
  return { nodeCount, genre, prominence, isGroup, labels, edgeSource: src, edgeTarget: dst, edgeType: typ, dominantType };
}
