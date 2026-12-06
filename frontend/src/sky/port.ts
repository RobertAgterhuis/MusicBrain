// The SkyRenderer port (ADR 0016): pages and state never import three.js; they talk to this interface. A renderer only draws the
// positions it is given (the layout is computed elsewhere, seeded, NFR-02) and reports what the user points at.

export type SkyTier = "full" | "reduced" | "flat" | "static";
export const SKY_TIERS: readonly SkyTier[] = ["full", "reduced", "flat", "static"];

export type SkyNodeRole = "centre" | "previous" | "neighbour" | "cluster";

/** Edge styles of FR-011 plus the golden "you came from here" trail (FR-010) and the user's own links (FR-093: aurora, dotted). */
export type SkyEdgeStyle = "solid" | "branching" | "dashed" | "thin" | "glow" | "arrow" | "trail" | "personal" | "route";

export interface SkyNode {
  id: string;
  label: string;
  role: SkyNodeRole;
  kind: string;
  genreFamily: string | null;
  /** 0..1 (FR-012): star size. */
  prominence: number;
  /** For cluster nodes: the relation type and how many artists are hidden behind "+N more" (FR-013). */
  cluster?: { relationType: string; hiddenCount: number };
  /** FR-030/FR-031, design 05: this member joins or leaves the group in the chosen year — a ring with a word in the sky. */
  mark?: "joins" | "leaves";
}

export interface SkyEdge {
  id: string;
  from: string;
  to: string;
  type: string;
  style: SkyEdgeStyle;
  role: string | null;
  period: { begin: string | null; end: string | null; ended: boolean };
  source: string;
  license: string;
  confidence: number;
  derived: boolean;
  /** FR-093: a personal link (type "personal", `role` holds the owner's label) — never a sourced relation. */
  personal?: boolean;
  /** FR-030: kept under the time slider although its dates cannot prove the year (time-filter-v1): drawn dimmed. */
  dateUnknown?: boolean;
}

export interface SkyGraph {
  centre: string;
  centreGenreFamily: string | null;
  nodes: SkyNode[];
  edges: SkyEdge[];
}

/** Positions per node id, unit-radius scene coordinates; `hash` identifies the layout (test hook, NFR-02). */
export interface SkyLayout {
  ids: string[];
  xyz: Float32Array;
  hash: string;
}

export type SkyHoverTarget = { kind: "node"; id: string; x: number; y: number } | { kind: "edge"; id: string; x: number; y: number } | null;

export interface SkyEvents {
  select: { nodeId: string };
  hover: { target: SkyHoverTarget };
  focusChange: { nodeId: string | null };
}

export type SkyEventName = keyof SkyEvents;
export type SkyListener<K extends SkyEventName> = (event: SkyEvents[K]) => void;

export interface SkyRenderer {
  /** Replace the scene. The layout must contain every node of the graph. */
  setGraph(graph: SkyGraph, layout: SkyLayout): void;
  /** Keyboard focus (focus ring); null clears it. Unknown ids are ignored. Emits `focusChange` when the focus changes. */
  focus(nodeId: string | null): void;
  /** Glide towards a node before the page travels there; resolves at once in the static tier. */
  travelTo(nodeId: string): Promise<void>;
  setTier(tier: SkyTier): void;
  /**
   * CSS pixels covered by panels on the right and (design 08) the left (D-47, design 03): the centre is drawn in the middle of what stays
   * visible.
   */
  setViewInset(right: number, left?: number): void;
  on<K extends SkyEventName>(event: K, listener: SkyListener<K>): () => void;
  dispose(): void;
}

/** Shared state and semantics every renderer implementation inherits (contract-tested in test/sky-port.test.ts). */
export abstract class SkyRendererBase implements SkyRenderer {
  protected graph: SkyGraph | null = null;
  protected layout: SkyLayout | null = null;
  protected positions = new Map<string, [number, number, number]>();
  protected focused: string | null = null;
  protected tier: SkyTier;
  private readonly listeners: { [K in SkyEventName]: Set<SkyListener<K>> } = {
    select: new Set(),
    hover: new Set(),
    focusChange: new Set(),
  };

  protected constructor(tier: SkyTier) {
    this.tier = tier;
  }

  setGraph(graph: SkyGraph, layout: SkyLayout): void {
    const positions = new Map<string, [number, number, number]>();
    layout.ids.forEach((id, i) => positions.set(id, [layout.xyz[i * 3] ?? 0, layout.xyz[i * 3 + 1] ?? 0, layout.xyz[i * 3 + 2] ?? 0]));
    const missing = graph.nodes.find((n) => !positions.has(n.id));
    if (missing) throw new Error(`Layout has no position for node ${missing.id}`);
    this.graph = graph;
    this.layout = layout;
    this.positions = positions;
    if (this.focused && !positions.has(this.focused)) this.focus(null);
    this.onGraph();
  }

  focus(nodeId: string | null): void {
    if (nodeId !== null && !this.positions.has(nodeId)) return;
    if (nodeId === this.focused) return;
    this.focused = nodeId;
    this.onFocus();
    this.emit("focusChange", { nodeId });
  }

  travelTo(nodeId: string): Promise<void> {
    if (!this.positions.has(nodeId) || this.tier === "static") return Promise.resolve();
    return this.animateTravel(nodeId);
  }

  setTier(tier: SkyTier): void {
    if (tier === this.tier) return;
    this.tier = tier;
    this.onTier();
  }

  getTier(): SkyTier {
    return this.tier;
  }

  protected viewInsetRight = 0;
  protected viewInsetLeft = 0;

  setViewInset(right: number, left = 0): void {
    const clean = (v: number) => (Number.isFinite(v) ? Math.max(0, Math.round(v)) : 0);
    const r = clean(right);
    const l = clean(left);
    if (r === this.viewInsetRight && l === this.viewInsetLeft) return;
    this.viewInsetRight = r;
    this.viewInsetLeft = l;
    this.onViewInset();
  }

  /** Renderers that draw re-project here; the default does nothing. */
  protected onViewInset(): void {}

  on<K extends SkyEventName>(event: K, listener: SkyListener<K>): () => void {
    const set = this.listeners[event] as Set<SkyListener<K>>;
    set.add(listener);
    return () => set.delete(listener);
  }

  protected emit<K extends SkyEventName>(event: K, payload: SkyEvents[K]): void {
    for (const l of this.listeners[event] as Set<SkyListener<K>>) l(payload);
  }

  dispose(): void {
    for (const set of Object.values(this.listeners)) set.clear();
    this.onDispose();
  }

  protected abstract onGraph(): void;
  protected abstract onFocus(): void;
  protected abstract onTier(): void;
  protected abstract animateTravel(nodeId: string): Promise<void>;
  protected abstract onDispose(): void;
}

/**
 * Keyboard order (FR-100, ADR 0016): the centre first, then the other stars clockwise from twelve o'clock, ties by id.
 * Pure function of graph + layout, so the same URL gives the same order.
 */
export function keyboardOrder(graph: SkyGraph, layout: SkyLayout): string[] {
  const index = new Map(layout.ids.map((id, i) => [id, i]));
  const angle = (id: string): number => {
    const i = index.get(id) ?? 0;
    const x = layout.xyz[i * 3] ?? 0;
    const y = layout.xyz[i * 3 + 1] ?? 0;
    const a = Math.atan2(x, y); // 0 at twelve o'clock, increasing clockwise
    return a < 0 ? a + 2 * Math.PI : a;
  };
  const others = graph.nodes
    .filter((n) => n.id !== graph.centre)
    .map((n) => ({ id: n.id, a: Math.round(angle(n.id) * 1e6) }))
    .sort((p, q) => p.a - q.a || (p.id < q.id ? -1 : p.id > q.id ? 1 : 0))
    .map((p) => p.id);
  return [graph.centre, ...others];
}

/** WebGL availability check without keeping a context alive. */
export function webglAvailable(): boolean {
  try {
    const canvas = document.createElement("canvas");
    const gl = canvas.getContext("webgl2") ?? canvas.getContext("webgl");
    if (!gl) return false;
    gl.getExtension("WEBGL_lose_context")?.loseContext();
    return true;
  } catch {
    return false;
  }
}
