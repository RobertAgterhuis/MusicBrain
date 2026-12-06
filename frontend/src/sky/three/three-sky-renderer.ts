// three.js implementation of the SkyRenderer port (ADR 0016), adapted from spikes/renderer/src/b-three.ts.
// Stars are Points with a custom shader (white-hot core, genre halo, diffraction spikes, group ring), edges are typed per FR-011,
// similar_to is an aurora ribbon, photons flow along factual edges, UnrealBloomPass gives the full-screen glow. Picking, labels,
// focus ring and the "you came from here" caption are our own code on a 2D overlay canvas. Loaded as a lazy chunk only.
import * as THREE from "three";
import { EffectComposer } from "three/examples/jsm/postprocessing/EffectComposer.js";
import { OutputPass } from "three/examples/jsm/postprocessing/OutputPass.js";
import { RenderPass } from "three/examples/jsm/postprocessing/RenderPass.js";
import { UnrealBloomPass } from "three/examples/jsm/postprocessing/UnrealBloomPass.js";
import { tokens } from "@sonstellation/design-tokens";
import { genreColour } from "@/lib/genre";
import { prng } from "../prng";
import { SkyRendererBase, type SkyEdge, type SkyGraph, type SkyHoverTarget, type SkyRenderer, type SkyTier } from "../port";

export interface ThreeSkyOptions {
  tier: SkyTier;
  /** Localised overlay texts (the renderer holds no strings of its own). */
  labels: {
    cameFrom: string;
    more: (relationType: string, count: number) => string;
    /** Words on the joins/leaves rings of the time view (design 05). */
    joins?: string;
    leaves?: string;
    /** Label the centre too (the path page has no heading on the star). */ centre?: boolean;
  };
}

export function createThreeSkyRenderer(host: HTMLElement, options: ThreeSkyOptions): SkyRenderer {
  return new ThreeSkyRenderer(host, options);
}

const BLOOM_MS = tokens.motion.duration.bloom;
const BLOOM_STAGGER_MS = tokens.motion.duration["bloom-stagger"];
const TRAVEL_MS = tokens.motion.duration.recentre;
const BREATH_MS = tokens.motion.duration.breath;
const CAMERA_Z = 3.4;
const WORLD_SCALE = 1.15;
const PICK_NODE_PX = 14;
const PICK_EDGE_PX = 6;
const STARLIGHT = tokens.color.accent.starlight;
/** FR-093: user-made content only (design system: aurora pink, dotted). */
const AURORA = tokens.color.personal.aurora;
/** Half-width of the soft band under the centre's rays and under a route (world units; the sky spans about ±1). */
const RAY_WIDTH = 0.016;
const MARK_JOINS = "#6EE7B7";
const MARK_LEAVES = "#F27A93";
const ROUTE_WIDTH = 0.05;

type Ribbon = { a: number[]; b: number[]; col: THREE.Color; tint?: number; width?: number };
const SKY_950 = tokens.color.sky["950"];

const easeOutExpo = (x: number) => (x >= 1 ? 1 : 1 - Math.pow(2, -10 * x));
const PREMULTIPLIED = { blending: THREE.CustomBlending, blendSrc: THREE.OneFactor, blendDst: THREE.OneMinusSrcAlphaFactor } as const;
const additive = (opacity: number, extra: Partial<THREE.LineBasicMaterialParameters> = {}) =>
  new THREE.LineBasicMaterial({
    vertexColors: true,
    transparent: true,
    opacity,
    blending: THREE.AdditiveBlending,
    depthWrite: false,
    ...extra,
  });

class ThreeSkyRenderer extends SkyRendererBase {
  private readonly host: HTMLElement;
  private readonly labels: ThreeSkyOptions["labels"];
  private readonly renderer: THREE.WebGLRenderer;
  private readonly scene = new THREE.Scene();
  private readonly camera: THREE.PerspectiveCamera;
  private readonly world = new THREE.Group();
  private readonly backdrop = new THREE.Group();
  private content = new THREE.Group();
  private composer: EffectComposer | null = null;
  // NFR-01 (≥ 50 fps at 2,000 nodes): CSS size cached on resize (no DOM reads per node per frame), label order and text widths cached
  // per graph, and an adaptive pixel ratio that steps down (never up) while frames are slow. Pixels only: layout and hash are unaffected.
  private cssW = 1;
  private cssH = 1;
  private labelOrder: SkyGraph["nodes"] = [];
  private readonly textWidths = new Map<string, number>();
  private pixelRatio = 1;
  private lastFrameAt = 0;
  private readonly frameTimes: number[] = [];
  private readonly overlay: HTMLCanvasElement;
  private readonly ctx: CanvasRenderingContext2D;
  private readonly nebulaMat: THREE.ShaderMaterial;
  private starMat: THREE.ShaderMaterial | null = null;
  private ribbonMat: THREE.ShaderMaterial | null = null;
  private photonMat: THREE.ShaderMaterial | null = null;
  private photons: THREE.Points | null = null;
  private edgeMats: { mat: THREE.Material & { opacity: number }; opacity: number }[] = [];
  private raf = 0;
  private needsRender = true;
  private hover: SkyHoverTarget = null;
  private bloomStart = 0;
  private travel: { to: THREE.Vector3; from: THREE.Vector3; start: number; resolve: () => void } | null = null;
  private readonly cam = { yaw: 0, pitch: 0.12, mx: 0, my: 0 };
  private readonly ro: ResizeObserver;
  private readonly v = new THREE.Vector3();
  private readonly onMove = (e: PointerEvent) => this.handleMove(e);
  private readonly onLeave = () => this.handleLeave();
  private readonly onClick = () => this.handleClick();

  constructor(host: HTMLElement, options: ThreeSkyOptions) {
    super(options.tier);
    this.host = host;
    this.labels = options.labels;
    this.renderer = new THREE.WebGLRenderer({ antialias: true, powerPreference: "high-performance", preserveDrawingBuffer: false });
    this.pixelRatio = Math.min(window.devicePixelRatio || 1, 2);
    this.renderer.setPixelRatio(this.pixelRatio);
    host.dataset.skyPixelRatio = this.pixelRatio.toFixed(2);
    this.renderer.setClearColor(new THREE.Color(SKY_950), 1);
    const canvas = this.renderer.domElement;
    canvas.setAttribute("aria-hidden", "true");
    canvas.className = "sky-canvas";
    host.appendChild(canvas);

    this.overlay = document.createElement("canvas");
    this.overlay.className = "sky-overlay";
    this.overlay.setAttribute("aria-hidden", "true");
    host.appendChild(this.overlay);
    const ctx = this.overlay.getContext("2d");
    if (!ctx) throw new Error("2D canvas unavailable");
    this.ctx = ctx;

    this.camera = new THREE.PerspectiveCamera(42, 1, 0.05, 50);
    this.camera.position.set(0, 0, CAMERA_Z);
    this.world.scale.setScalar(WORLD_SCALE);
    this.world.add(this.content);
    this.scene.add(this.backdrop, this.world);

    this.nebulaMat = this.buildNebula();
    this.buildDust();

    host.addEventListener("pointermove", this.onMove);
    host.addEventListener("pointerleave", this.onLeave);
    host.addEventListener("click", this.onClick);
    this.ro = new ResizeObserver(() => this.resize());
    this.ro.observe(host);
    this.resize();
    this.configureTier();
  }

  // ---------- Port hooks ----------

  protected onGraph(): void {
    this.disposeContent();
    this.content = new THREE.Group();
    this.world.add(this.content);
    this.buildStars();
    this.buildEdges();
    this.labelOrder = [...(this.graph?.nodes ?? [])].sort(
      (a, b) => rank(b.role) - rank(a.role) || b.prominence - a.prominence || (a.id < b.id ? -1 : 1),
    );
    const tint = new THREE.Color(genreColour(this.graph?.centreGenreFamily));
    this.nebulaMat.uniforms.u_tint!.value = tint;
    this.world.position.set(0, 0, 0);
    this.camera.position.set(0, 0, CAMERA_Z);
    this.bloomStart = performance.now();
    this.configureTier();
    this.requestRender();
  }

  protected onFocus(): void {
    this.requestRender();
  }

  protected onTier(): void {
    this.configureTier();
  }

  protected override onViewInset(): void {
    this.resize();
  }

  protected animateTravel(nodeId: string): Promise<void> {
    const p = this.positions.get(nodeId);
    if (!p) return Promise.resolve();
    return new Promise((resolve) => {
      this.travel?.resolve();
      this.travel = {
        from: this.world.position.clone(),
        to: new THREE.Vector3(-p[0] * WORLD_SCALE, -p[1] * WORLD_SCALE, -p[2] * WORLD_SCALE),
        start: performance.now(),
        resolve,
      };
      this.requestRender();
    });
  }

  protected onDispose(): void {
    cancelAnimationFrame(this.raf);
    this.raf = 0;
    this.travel?.resolve();
    this.ro.disconnect();
    this.host.removeEventListener("pointermove", this.onMove);
    this.host.removeEventListener("pointerleave", this.onLeave);
    this.host.removeEventListener("click", this.onClick);
    this.disposeContent();
    this.scene.traverse((o) => {
      const m = o as THREE.Mesh;
      m.geometry?.dispose();
      const mat = m.material as THREE.Material | THREE.Material[] | undefined;
      if (Array.isArray(mat)) mat.forEach((x) => x.dispose());
      else mat?.dispose();
    });
    this.composer?.dispose();
    this.renderer.dispose();
    this.renderer.forceContextLoss();
    this.renderer.domElement.remove();
    this.overlay.remove();
  }

  // ---------- Scene building ----------

  private buildNebula(): THREE.ShaderMaterial {
    const mat = new THREE.ShaderMaterial({
      depthTest: false,
      depthWrite: false,
      uniforms: {
        u_tint: { value: new THREE.Color(genreColour(null)) },
        u_base: { value: new THREE.Color(SKY_950) },
        u_time: { value: 0 },
        u_aspect: { value: 1 },
      },
      vertexShader: /* glsl */ `varying vec2 v_uv; void main(){ v_uv = uv; gl_Position = vec4(position.xy, 0.999, 1.0); }`,
      fragmentShader: /* glsl */ `
        uniform vec3 u_tint; uniform vec3 u_base; uniform float u_time; uniform float u_aspect; varying vec2 v_uv;
        float hash(vec2 p){ return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453); }
        float noise(vec2 p){ vec2 i = floor(p), f = fract(p); vec2 u = f*f*(3.0-2.0*f);
          return mix(mix(hash(i), hash(i+vec2(1,0)), u.x), mix(hash(i+vec2(0,1)), hash(i+vec2(1,1)), u.x), u.y); }
        float fbm(vec2 p){ float v = 0.0, a = 0.5; for (int k = 0; k < 4; k++){ v += a*noise(p); p *= 2.03; a *= 0.5; } return v; }
        void main(){
          vec2 p = (v_uv - vec2(0.5)) * vec2(u_aspect, 1.0);
          float r = length(p);
          float cloud = fbm(p * 2.4 + vec2(u_time * 0.004, -u_time * 0.003));
          float glow = exp(-r * r * 3.2) * (0.35 + 0.65 * cloud);
          vec3 c = u_base + u_tint * glow * 0.16 + vec3(0.05, 0.03, 0.12) * cloud * 0.35;
          c *= 1.0 - smoothstep(0.55, 1.25, r) * 0.55; // vignette
          gl_FragColor = vec4(c, 1.0);
        }`,
    });
    const quad = new THREE.Mesh(new THREE.PlaneGeometry(2, 2), mat);
    quad.frustumCulled = false;
    quad.renderOrder = -10;
    this.scene.add(quad);
    return mat;
  }

  /** Three parallax layers of background stars (v3): fixed seed, so every visit shows the same dust. */
  private buildDust(): void {
    const rnd = prng(0x5eed);
    const count = 700;
    const pos = new Float32Array(count * 3);
    const size = new Float32Array(count);
    for (let i = 0; i < count; i++) {
      const layer = i % 3;
      pos.set([(rnd() - 0.5) * 12, (rnd() - 0.5) * 7, -2 - layer * 1.5 - rnd()], i * 3);
      size[i] = 0.6 + rnd() * (layer === 0 ? 2.2 : 1.4);
    }
    const geo = new THREE.BufferGeometry();
    geo.setAttribute("position", new THREE.BufferAttribute(pos, 3));
    geo.setAttribute("a_size", new THREE.BufferAttribute(size, 1));
    const mat = new THREE.ShaderMaterial({
      transparent: true,
      depthWrite: false,
      ...PREMULTIPLIED,
      uniforms: { u_pixelRatio: { value: this.renderer.getPixelRatio() } },
      vertexShader: /* glsl */ `attribute float a_size; uniform float u_pixelRatio; varying float v_a;
        void main(){ vec4 mv = modelViewMatrix * vec4(position, 1.0); v_a = clamp(a_size / 3.0, 0.15, 0.6);
          gl_PointSize = a_size * u_pixelRatio; gl_Position = projectionMatrix * mv; }`,
      fragmentShader: /* glsl */ `varying float v_a; void main(){ float d = length(gl_PointCoord - 0.5) * 2.0;
          float a = (1.0 - smoothstep(0.2, 1.0, d)) * v_a; gl_FragColor = vec4(vec3(0.85, 0.88, 1.0) * a, a); }`,
    });
    this.backdrop.add(new THREE.Points(geo, mat));
  }

  private buildStars(): void {
    const graph = this.graph;
    if (!graph) return;
    const n = graph.nodes.length;
    const pos = new Float32Array(n * 3);
    const col = new Float32Array(n * 3);
    const size = new Float32Array(n);
    const spike = new Float32Array(n);
    const ring = new Float32Array(n);
    const alpha = new Float32Array(n);
    const delay = new Float32Array(n);
    const breath = new Float32Array(n);
    const c = new THREE.Color();
    // Bloom order (FR-002): by distance from the centre, 20 ms apart.
    const order = graph.nodes
      .map((node) => ({ id: node.id, r: Math.hypot(...(this.positions.get(node.id) ?? [0, 0, 0]).slice(0, 2)) }))
      .sort((a, b) => a.r - b.r || (a.id < b.id ? -1 : 1))
      .map((x) => x.id);
    graph.nodes.forEach((node, i) => {
      const p = this.positions.get(node.id) ?? [0, 0, 0];
      pos.set(p, i * 3);
      c.set(node.role === "cluster" ? tokens.color.text.muted : genreColour(node.genreFamily));
      col.set([c.r, c.g, c.b], i * 3);
      const base = 3 + Math.pow(node.prominence, 2) * 12;
      size[i] = node.role === "centre" ? 42 : node.role === "cluster" ? 2.5 : node.role === "previous" ? base * 0.85 : base;
      spike[i] = node.role === "centre" || node.prominence > 0.92 ? 1 : 0;
      ring[i] = node.kind === "group" || node.kind === "orchestra" || node.kind === "choir" ? 1 : 0;
      alpha[i] = node.role === "previous" ? 0.45 : node.role === "cluster" ? 0.6 : 1;
      delay[i] = node.role === "centre" ? 0 : order.indexOf(node.id) * BLOOM_STAGGER_MS;
      breath[i] = node.role === "centre" ? 1 : 0;
    });
    const geo = new THREE.BufferGeometry();
    geo.setAttribute("position", new THREE.BufferAttribute(pos, 3));
    geo.setAttribute("color", new THREE.BufferAttribute(col, 3));
    geo.setAttribute("a_size", new THREE.BufferAttribute(size, 1));
    geo.setAttribute("a_spike", new THREE.BufferAttribute(spike, 1));
    geo.setAttribute("a_ring", new THREE.BufferAttribute(ring, 1));
    geo.setAttribute("a_alpha", new THREE.BufferAttribute(alpha, 1));
    geo.setAttribute("a_delay", new THREE.BufferAttribute(delay, 1));
    geo.setAttribute("a_breath", new THREE.BufferAttribute(breath, 1));
    this.starMat = new THREE.ShaderMaterial({
      transparent: true,
      depthWrite: false,
      ...PREMULTIPLIED,
      uniforms: {
        u_pixelRatio: { value: this.renderer.getPixelRatio() },
        u_t: { value: 1e9 },
        u_time: { value: 0 },
        u_spikes: { value: 1 },
        u_breath: { value: 1 },
        u_bloomMs: { value: BLOOM_MS },
        u_breathMs: { value: BREATH_MS },
      },
      vertexShader: /* glsl */ `
        attribute float a_size; attribute float a_spike; attribute float a_ring; attribute float a_alpha; attribute float a_delay;
        attribute float a_breath; attribute vec3 color;
        uniform float u_pixelRatio; uniform float u_t; uniform float u_time; uniform float u_spikes; uniform float u_breath;
        uniform float u_bloomMs; uniform float u_breathMs;
        varying vec3 v_color; varying float v_spike; varying float v_depth; varying float v_ring; varying float v_alpha; varying float v_k;
        varying float v_centre;
        void main() {
          v_centre = a_breath;
          float k = clamp((u_t - a_delay) / u_bloomMs, 0.0, 1.0);
          float e = k >= 1.0 ? 1.0 : 1.0 - pow(2.0, -10.0 * k);
          vec4 mv = modelViewMatrix * vec4(position * e, 1.0);
          float dist = -mv.z;
          v_depth = clamp((4.0 - dist) / 1.2, 0.0, 1.0);
          v_color = color; v_spike = a_spike * u_spikes; v_ring = a_ring; v_alpha = a_alpha * e;
          float breathe = 1.0 + a_breath * u_breath * 0.06 * sin(u_time * 6.2831853 / u_breathMs);
          v_k = a_breath > 0.5 ? 7.0 : v_spike > 0.5 ? 4.5 : 2.6;
          gl_PointSize = a_size * v_k * u_pixelRatio * (3.4 / dist) * 0.72 * breathe;
          gl_Position = projectionMatrix * mv;
        }`,
      fragmentShader: /* glsl */ `
        varying vec3 v_color; varying float v_spike; varying float v_depth; varying float v_ring; varying float v_alpha; varying float v_k;
        varying float v_centre;
        void main() {
          vec2 q = (gl_PointCoord - 0.5) * 2.0 * v_k;
          float d = length(q);
          float blur = mix(0.9, 0.15, v_depth);
          float core = 1.0 - smoothstep(1.0 - blur, 1.0, d);
          // D-47, design 02: the centre is a sun — a wide warm glow around a white-hot core.
          float halo = exp(-d * 1.1) * 0.55 + v_centre * exp(-d * 0.42) * 0.7;
          float spikes = v_spike * (exp(-abs(q.y) * 7.0) * exp(-abs(q.x) * 0.45) + exp(-abs(q.x) * 7.0) * exp(-abs(q.y) * 0.45)) * 0.8;
          float ring = v_ring * (1.0 - smoothstep(0.0, 0.12, abs(d - 1.55))) * 0.7;
          // Fade everything out before the sprite's edge so a wide glow never shows the square it is drawn in.
          float window = 1.0 - smoothstep(v_k * 0.6, v_k * 0.98, d);
          float a = clamp(core + halo + spikes + ring, 0.0, 1.0) * mix(0.3, 1.0, v_depth) * v_alpha * window;
          vec3 c = mix(v_color, vec3(1.0), (1.0 - smoothstep(0.0, 0.7, d)) * 0.85);
          gl_FragColor = vec4(c * a, a);
        }`,
    });
    const points = new THREE.Points(geo, this.starMat);
    points.renderOrder = 2;
    this.content.add(points);
  }

  private endColour(edge: SkyEdge): THREE.Color {
    const graph = this.graph;
    const otherId = edge.from === graph?.centre ? edge.to : edge.from;
    const other = graph?.nodes.find((n) => n.id === otherId);
    return new THREE.Color(genreColour(other?.genreFamily ?? graph?.centreGenreFamily)).lerp(new THREE.Color(1, 1, 1), 0.45);
  }

  private buildEdges(): void {
    const graph = this.graph;
    if (!graph) return;
    this.edgeMats = [];
    const buckets: Record<string, { p: number[]; c: number[] }> = {};
    const push = (key: string, a: number[], b: number[], col: THREE.Color) => {
      const bucket = (buckets[key] ??= { p: [], c: [] });
      bucket.p.push(...a, ...b);
      bucket.c.push(col.r, col.g, col.b, col.r, col.g, col.b);
    };
    const ribbons: Ribbon[] = [];
    const factual: { a: number[]; b: number[] }[] = [];

    for (const edge of graph.edges) {
      const a = this.positions.get(edge.from);
      const b = this.positions.get(edge.to);
      if (!a || !b) continue;
      // Spokes of the centre are the primary reading; edges between neighbours stay in the background.
      const touchesCentre = edge.from === graph.centre || edge.to === graph.centre || edge.style === "trail";
      // FR-030: a relation the selected year cannot be proven for is drawn at less than half strength ("date unknown").
      const col = this.endColour(edge).multiplyScalar((touchesCentre ? 1 : 0.14) * (edge.dateUnknown ? 0.4 : 1));
      const dx = b[0] - a[0];
      const dy = b[1] - a[1];
      const len = Math.hypot(dx, dy) || 1;
      const ux = dx / len;
      const uy = dy / len;
      switch (edge.style) {
        case "solid":
          push("solid", a, b, col);
          if (touchesCentre) {
            factual.push({ a, b });
            // D-47, design 02: the centre's rays have body — a soft band under the line.
            ribbons.push({ a, b, col: col.clone().multiplyScalar(0.55), tint: 0, width: RAY_WIDTH });
          }
          break;
        case "branching": {
          // Solid stem that forks into two tines near the target: "grew out of" (design system §6).
          const fork = [a[0] + dx * 0.82, a[1] + dy * 0.82, a[2] + (b[2] - a[2]) * 0.82];
          const off = Math.min(0.03, len * 0.08);
          push("branch", a, fork, col);
          push("branch", fork, [b[0] - uy * off, b[1] + ux * off, b[2]], col);
          push("branch", fork, [b[0] + uy * off, b[1] - ux * off, b[2]], col);
          if (touchesCentre) {
            factual.push({ a, b });
            ribbons.push({ a, b: fork, col: col.clone().multiplyScalar(0.4), tint: 0, width: RAY_WIDTH * 0.8 });
          }
          break;
        }
        case "dashed":
          push("dashed", a, b, col);
          if (touchesCentre) factual.push({ a, b });
          break;
        case "thin":
          push("thin", a, b, new THREE.Color(tokens.color.text.secondary).multiplyScalar(touchesCentre ? 1 : 0.3));
          break;
        case "arrow": {
          // Influence flows from `to` (the influence) towards `from` (the influenced artist): arrowhead at `from`.
          push("arrow", a, b, col);
          const tip = [a[0] + ux * 0.045, a[1] + uy * 0.045, a[2]];
          const back = [tip[0]! + ux * 0.035, tip[1]! + uy * 0.035];
          push("arrow", tip, [back[0]! - uy * 0.018, back[1]! + ux * 0.018, a[2]], col);
          push("arrow", tip, [back[0]! + uy * 0.018, back[1]! - ux * 0.018, a[2]], col);
          break;
        }
        case "glow":
          ribbons.push({
            a,
            b,
            col: new THREE.Color(genreColour(graph.nodes.find((x) => x.id === edge.to)?.genreFamily)).multiplyScalar(
              touchesCentre ? 1 : 0.3,
            ),
          });
          break;
        case "trail":
          push("trail", a, b, new THREE.Color(STARLIGHT));
          break;
        case "route": {
          // D-47, design 04: the route is a glowing golden band with a bright core and photons walking it.
          const gold = new THREE.Color(STARLIGHT);
          push("solid", a, b, gold);
          ribbons.push({ a, b, col: gold.clone().multiplyScalar(2.4), tint: 0, width: ROUTE_WIDTH });
          factual.push({ a, b });
          break;
        }
        case "personal":
          push("personal", a, b, new THREE.Color(AURORA));
          break;
      }
    }

    const geometry = (key: string) => {
      const bucket = buckets[key];
      if (!bucket) return null;
      const g = new THREE.BufferGeometry();
      g.setAttribute("position", new THREE.BufferAttribute(new Float32Array(bucket.p), 3));
      g.setAttribute("color", new THREE.BufferAttribute(new Float32Array(bucket.c), 3));
      return g;
    };
    const addLines = (key: string, mat: THREE.LineBasicMaterial | THREE.LineDashedMaterial, opacity: number, dashed = false) => {
      const g = geometry(key);
      if (!g) return;
      const lines = new THREE.LineSegments(g, mat);
      if (dashed) lines.computeLineDistances();
      lines.renderOrder = 1;
      this.content.add(lines);
      this.edgeMats.push({ mat, opacity });
    };
    const e = tokens.edge;
    addLines("solid", additive(e["member-of"].opacity), e["member-of"].opacity);
    addLines("branch", additive(e["side-project"].opacity), e["side-project"].opacity);
    addLines("thin", additive(e.credit.opacity), e.credit.opacity);
    addLines("arrow", additive(e["influenced-by"].opacity), e["influenced-by"].opacity);
    const dashedMat = new THREE.LineDashedMaterial({
      vertexColors: true,
      dashSize: 0.028,
      gapSize: 0.02,
      transparent: true,
      opacity: e.collaboration.opacity,
      blending: THREE.AdditiveBlending,
      depthWrite: false,
    });
    addLines("dashed", dashedMat, e.collaboration.opacity, true);
    const trailMat = new THREE.LineDashedMaterial({
      vertexColors: true,
      dashSize: 0.008,
      gapSize: 0.018,
      transparent: true,
      opacity: 0.95,
      blending: THREE.AdditiveBlending,
      depthWrite: false,
    });
    addLines("trail", trailMat, 0.95, true);
    const personalMat = new THREE.LineDashedMaterial({
      vertexColors: true,
      dashSize: 0.012,
      gapSize: 0.012,
      transparent: true,
      opacity: 0.9,
      blending: THREE.AdditiveBlending,
      depthWrite: false,
    });
    addLines("personal", personalMat, 0.9, true);

    if (ribbons.length > 0) this.buildRibbons(ribbons);
    if (factual.length > 0) this.buildPhotons(factual);
  }

  /** similar_to as an aurora ribbon (FR-011): soft gaussian across, shimmering along — an opinion, never a hard line. */
  private buildRibbons(ribbons: Ribbon[]): void {
    const pos = new Float32Array(ribbons.length * 12);
    const uv = new Float32Array(ribbons.length * 8);
    const col = new Float32Array(ribbons.length * 12);
    const tints = new Float32Array(ribbons.length * 4);
    const idx: number[] = [];
    ribbons.forEach(({ a, b, col: c, tint = 1, width = 0.03 }, k) => {
      const dx = b[0]! - a[0]!;
      const dy = b[1]! - a[1]!;
      const l = Math.hypot(dx, dy) || 1;
      const w = width;
      tints.fill(tint, k * 4, k * 4 + 4);
      const nx = (-dy / l) * w;
      const ny = (dx / l) * w;
      pos.set(
        [a[0]! + nx, a[1]! + ny, a[2]!, a[0]! - nx, a[1]! - ny, a[2]!, b[0]! + nx, b[1]! + ny, b[2]!, b[0]! - nx, b[1]! - ny, b[2]!],
        k * 12,
      );
      uv.set([0, 1, 0, -1, 1, 1, 1, -1], k * 8);
      for (let j = 0; j < 4; j++) col.set([c.r, c.g, c.b], k * 12 + j * 3);
      const o = k * 4;
      idx.push(o, o + 1, o + 2, o + 2, o + 1, o + 3);
    });
    const geo = new THREE.BufferGeometry();
    geo.setAttribute("position", new THREE.BufferAttribute(pos, 3));
    geo.setAttribute("uv", new THREE.BufferAttribute(uv, 2));
    geo.setAttribute("color", new THREE.BufferAttribute(col, 3));
    geo.setAttribute("a_tint", new THREE.BufferAttribute(tints, 1));
    geo.setIndex(idx);
    this.ribbonMat = new THREE.ShaderMaterial({
      transparent: true,
      depthWrite: false,
      blending: THREE.AdditiveBlending,
      side: THREE.DoubleSide,
      uniforms: { u_time: { value: 0 }, u_shimmer: { value: 1 }, u_fade: { value: 1 } },
      vertexShader: /* glsl */ `attribute vec3 color; attribute float a_tint; varying vec2 v_uv; varying vec3 v_color; varying float v_tint;
        void main(){ v_uv = uv; v_color = color; v_tint = a_tint; gl_Position = projectionMatrix * modelViewMatrix * vec4(position, 1.0); }`,
      // a_tint 1: the aurora of "sounds like" (shimmers, drifts to cyan); 0: a ray or the route (steady, keeps its colour).
      fragmentShader: /* glsl */ `uniform float u_time; uniform float u_shimmer; uniform float u_fade; varying vec2 v_uv; varying vec3 v_color;
        varying float v_tint;
        void main(){ float s = mix(1.0, 0.65 + 0.35 * sin(v_uv.x * 18.0 - u_time * 1.6), u_shimmer * v_tint);
          float a = exp(-v_uv.y * v_uv.y * 3.0) * 0.26 * s * u_fade;
          vec3 c = mix(v_color, vec3(0.36, 0.88, 0.9), v_uv.x * 0.5 * v_tint); gl_FragColor = vec4(c * a, a); }`,
    });
    const mesh = new THREE.Mesh(geo, this.ribbonMat);
    mesh.renderOrder = 0;
    this.content.add(mesh);
  }

  /** Photons flowing outward along factual edges (full tier only), positions computed on the GPU from time. */
  private buildPhotons(edges: { a: number[]; b: number[] }[]): void {
    const per = 3;
    const n = edges.length * per;
    const start = new Float32Array(n * 3);
    const end = new Float32Array(n * 3);
    const phase = new Float32Array(n);
    const rnd = prng(0xf00d);
    edges.forEach(({ a, b }, k) => {
      for (let j = 0; j < per; j++) {
        const i = k * per + j;
        start.set(a, i * 3);
        end.set(b, i * 3);
        phase[i] = j / per + rnd() * 0.1;
      }
    });
    const geo = new THREE.BufferGeometry();
    geo.setAttribute("position", new THREE.BufferAttribute(start, 3));
    geo.setAttribute("a_end", new THREE.BufferAttribute(end, 3));
    geo.setAttribute("a_phase", new THREE.BufferAttribute(phase, 1));
    this.photonMat = new THREE.ShaderMaterial({
      transparent: true,
      depthWrite: false,
      blending: THREE.AdditiveBlending,
      uniforms: { u_time: { value: 0 }, u_pixelRatio: { value: this.renderer.getPixelRatio() } },
      vertexShader: /* glsl */ `attribute vec3 a_end; attribute float a_phase; uniform float u_time; uniform float u_pixelRatio;
        void main(){ float f = fract(a_phase + u_time * 0.12); vec4 mv = modelViewMatrix * vec4(mix(position, a_end, f), 1.0);
          gl_PointSize = 4.0 * u_pixelRatio * (3.4 / -mv.z); gl_Position = projectionMatrix * mv; }`,
      fragmentShader: /* glsl */ `void main(){ float d = length(gl_PointCoord - 0.5) * 2.0; float a = exp(-d * d * 4.0) * 0.8;
        gl_FragColor = vec4(vec3(1.0, 0.93, 0.78) * a, a); }`,
    });
    this.photons = new THREE.Points(geo, this.photonMat);
    this.photons.frustumCulled = false;
    this.photons.renderOrder = 1;
    this.content.add(this.photons);
  }

  private disposeContent(): void {
    this.content.traverse((o) => {
      const m = o as THREE.Mesh;
      m.geometry?.dispose();
      (m.material as THREE.Material | undefined)?.dispose?.();
    });
    this.world.remove(this.content);
    this.starMat = null;
    this.ribbonMat = null;
    this.photonMat = null;
    this.photons = null;
    this.edgeMats = [];
  }

  // ---------- Tiers (ADR 0016): full → reduced (no spikes, no photons) → flat (no bloom, no motion) → static (no animation) ----------

  private configureTier(): void {
    const tier = this.tier;
    const bloom = tier === "full" || tier === "reduced";
    if (bloom && !this.composer) {
      this.composer = new EffectComposer(this.renderer);
      this.composer.addPass(new RenderPass(this.scene, this.camera));
      const size = new THREE.Vector2(this.host.clientWidth || 1, this.host.clientHeight || 1);
      this.composer.addPass(new UnrealBloomPass(size, 0.8, 0.45, 0.7));
      this.composer.addPass(new OutputPass());
      this.composer.setSize(size.x, size.y);
    } else if (!bloom && this.composer) {
      this.composer.dispose();
      this.composer = null;
    }
    if (this.starMat) {
      this.starMat.uniforms.u_spikes!.value = tier === "full" ? 1 : 0;
      this.starMat.uniforms.u_breath!.value = tier === "static" || tier === "flat" ? 0 : 1;
    }
    if (this.ribbonMat) this.ribbonMat.uniforms.u_shimmer!.value = tier === "static" || tier === "flat" ? 0 : 1;
    if (this.photons) this.photons.visible = tier === "full";
    if (tier === "static") this.bloomStart = -1e9;
    this.requestRender();
  }

  // ---------- Frame loop ----------

  private requestRender(): void {
    this.needsRender = true;
    if (!this.raf) this.raf = requestAnimationFrame((t) => this.frame(t));
  }

  private frame(now: number): void {
    this.raf = 0;
    this.adaptPixelRatio(now);
    const animated = this.tier !== "static";
    const moving = this.tier === "full" || this.tier === "reduced";
    const t = performance.now();
    const sinceBloom = t - this.bloomStart;

    if (moving) {
      this.cam.yaw = 0.22 * Math.sin(now * 0.00012) + this.cam.mx * 0.4;
      this.cam.pitch = 0.1 + this.cam.my * 0.22;
    } else {
      this.cam.yaw = 0;
      this.cam.pitch = 0;
    }
    this.world.rotation.set(this.cam.pitch, this.cam.yaw, 0, "YXZ");
    this.backdrop.rotation.set(this.cam.pitch * 0.25, this.cam.yaw * 0.25, 0, "YXZ");

    let travelling = false;
    if (this.travel) {
      const k = Math.min(1, (t - this.travel.start) / TRAVEL_MS);
      const e = easeOutExpo(k);
      this.world.position.lerpVectors(this.travel.from, this.travel.to, e);
      this.camera.position.z = CAMERA_Z - 0.9 * e;
      travelling = k < 1;
      if (!travelling) {
        const done = this.travel.resolve;
        this.travel = null;
        done();
      }
    }
    this.world.updateMatrixWorld();

    const graphSize = this.graph?.nodes.length ?? 0;
    const bloomTotal = BLOOM_MS + graphSize * BLOOM_STAGGER_MS;
    const progress = this.tier === "static" ? 1 : Math.min(1, Math.max(0, sinceBloom / bloomTotal));
    if (this.starMat) {
      this.starMat.uniforms.u_t!.value = this.tier === "static" ? 1e9 : sinceBloom;
      this.starMat.uniforms.u_time!.value = moving ? t : 0;
    }
    for (const { mat, opacity } of this.edgeMats) mat.opacity = opacity * progress;
    if (this.ribbonMat) {
      this.ribbonMat.uniforms.u_time!.value = moving ? t / 1000 : 0;
      this.ribbonMat.uniforms.u_fade!.value = progress;
    }
    if (this.photonMat) this.photonMat.uniforms.u_time!.value = t / 1000;
    this.nebulaMat.uniforms.u_time!.value = moving ? t / 1000 : 0;

    if (this.composer) this.composer.render();
    else this.renderer.render(this.scene, this.camera);
    this.drawOverlay(progress);
    this.needsRender = false;

    if (animated && (moving || travelling || progress < 1)) this.raf = requestAnimationFrame((x) => this.frame(x));
  }

  /**
   * Adaptive resolution (NFR-01): over each window of 20 consecutive animated frames, when the 90th-percentile frame interval exceeds
   * 20 ms, lower the pixel ratio in proportion to the overshoot (fill cost scales with ratio², so × √(20 / p90)), by at least 0.25 and
   * not below 1. One-way, so it never oscillates; only sharpness changes, never positions. The current ratio is on the host as
   * data-sky-pixel-ratio (bench and diagnostics).
   */
  private adaptPixelRatio(now: number): void {
    const gap = this.lastFrameAt ? now - this.lastFrameAt : 0;
    this.lastFrameAt = now;
    if (gap <= 0 || gap > 250 || this.pixelRatio <= 1) return; // first frame, or the loop was idle
    this.frameTimes.push(gap);
    if (this.frameTimes.length < 20) return;
    const sorted = [...this.frameTimes].sort((a, b) => a - b);
    this.frameTimes.length = 0;
    const p90 = sorted[Math.floor(sorted.length * 0.9)] ?? 0;
    if (p90 <= 20) return;
    this.pixelRatio = Math.max(1, Math.min(this.pixelRatio - 0.25, this.pixelRatio * Math.sqrt(20 / p90)));
    this.host.dataset.skyPixelRatio = this.pixelRatio.toFixed(2);
    this.renderer.setPixelRatio(this.pixelRatio);
    this.composer?.setPixelRatio(this.pixelRatio);
    this.resize();
  }

  private resize(): void {
    const w = this.host.clientWidth || 1;
    const h = this.host.clientHeight || 1;
    this.cssW = w;
    this.cssH = h;
    this.renderer.setSize(w, h, false);
    this.renderer.domElement.style.width = "100%";
    this.renderer.domElement.style.height = "100%";
    this.camera.aspect = w / h;
    // D-47: with a panel over the right edge, shift the view so the centre sits in the middle of the visible part. Projection, picking
    // and labels all go through the camera, so they follow.
    const right = Math.min(this.viewInsetRight, w * 0.6);
    const left = Math.min(this.viewInsetLeft, w * 0.3);
    const shift = (right - left) / 2;
    if (shift !== 0) this.camera.setViewOffset(w, h, shift, 0, w, h);
    else this.camera.clearViewOffset();
    this.camera.updateProjectionMatrix();
    this.composer?.setSize(w, h);
    this.nebulaMat.uniforms.u_aspect!.value = w / h;
    const dpr = this.pixelRatio;
    this.overlay.width = Math.round(w * dpr);
    this.overlay.height = Math.round(h * dpr);
    this.requestRender();
  }

  // ---------- Projection, picking, overlay (our code, ADR 0016) ----------

  /** Screen position (CSS px) and depth factor (1 near … 0 far) of a node in the current frame. */
  private project(id: string): [number, number, number] | null {
    const p = this.positions.get(id);
    if (!p) return null;
    this.v.set(p[0], p[1], p[2]).applyMatrix4(this.world.matrixWorld);
    const dist = this.v.distanceTo(this.camera.position);
    this.v.project(this.camera);
    return [(this.v.x * 0.5 + 0.5) * this.cssW, (-this.v.y * 0.5 + 0.5) * this.cssH, Math.min(1, Math.max(0, (4 - dist) / 1.2))];
  }

  private pick(x: number, y: number): SkyHoverTarget {
    const graph = this.graph;
    if (!graph) return null;
    let bestNode: string | null = null;
    let best = PICK_NODE_PX * PICK_NODE_PX;
    for (const node of graph.nodes) {
      const s = this.project(node.id);
      if (!s) continue;
      const d = (s[0] - x) ** 2 + (s[1] - y) ** 2;
      if (d < best) {
        best = d;
        bestNode = node.id;
      }
    }
    if (bestNode) return { kind: "node", id: bestNode, x, y };
    let bestEdge: string | null = null;
    let bestE = PICK_EDGE_PX * PICK_EDGE_PX;
    for (const edge of graph.edges) {
      if (edge.style === "trail") continue;
      const a = this.project(edge.from);
      const b = this.project(edge.to);
      if (!a || !b) continue;
      const d = segmentDistanceSq(x, y, a[0], a[1], b[0], b[1]);
      if (d < bestE) {
        bestE = d;
        bestEdge = edge.id;
      }
    }
    return bestEdge ? { kind: "edge", id: bestEdge, x, y } : null;
  }

  private handleMove(e: PointerEvent): void {
    const r = this.host.getBoundingClientRect();
    const x = e.clientX - r.left;
    const y = e.clientY - r.top;
    this.cam.mx = x / r.width - 0.5;
    this.cam.my = y / r.height - 0.5;
    const target = this.pick(x, y);
    const changed = target?.kind !== this.hover?.kind || target?.id !== this.hover?.id;
    this.hover = target;
    const node = target?.kind === "node" ? this.graph?.nodes.find((n) => n.id === target.id) : undefined;
    this.host.style.cursor = node && node.role !== "cluster" && node.id !== this.graph?.centre ? "pointer" : "";
    if (changed || target) this.emit("hover", { target });
    if (changed) this.requestRender();
  }

  private handleLeave(): void {
    this.cam.mx = 0;
    this.cam.my = 0;
    if (this.hover) {
      this.hover = null;
      this.emit("hover", { target: null });
      this.requestRender();
    }
  }

  private handleClick(): void {
    const target = this.hover;
    if (target?.kind !== "node") return;
    const node = this.graph?.nodes.find((n) => n.id === target.id);
    if (!node || node.role === "cluster" || node.id === this.graph?.centre) return;
    this.emit("select", { nodeId: node.id });
  }

  private drawOverlay(progress: number): void {
    const graph = this.graph;
    const ctx = this.ctx;
    const dpr = this.overlay.width / this.cssW;
    ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
    ctx.clearRect(0, 0, this.cssW, this.cssH);
    if (!graph) return;

    // Hovered edge: drawn brighter in starlight on top (FR-014 pairs it with the hover card).
    if (this.hover?.kind === "edge") {
      const edge = graph.edges.find((x) => x.id === this.hover?.id);
      const a = edge && this.project(edge.from);
      const b = edge && this.project(edge.to);
      if (a && b) {
        ctx.strokeStyle = STARLIGHT;
        ctx.globalAlpha = 0.9;
        ctx.lineWidth = 2;
        ctx.beginPath();
        ctx.moveTo(a[0], a[1]);
        ctx.lineTo(b[0], b[1]);
        ctx.stroke();
      }
    }

    // Placed label boxes in a coarse grid: a collision test looks only at the cells a box touches (was a scan over every placed box).
    const CELL = 96;
    const grid = new Map<number, [number, number, number, number][]>();
    const cells = (x: number, y: number, w: number, h: number, visit: (key: number) => boolean | void) => {
      for (let cx = Math.floor(x / CELL); cx <= Math.floor((x + w) / CELL); cx++) {
        for (let cy = Math.floor(y / CELL); cy <= Math.floor((y + h) / CELL); cy++) if (visit(cx * 4096 + cy) === false) return false;
      }
      return true;
    };
    const free = (x: number, y: number, w: number, h: number) =>
      cells(x, y, w, h, (k) => !(grid.get(k) ?? []).some(([px, py, pw, ph]) => x < px + pw && x + w > px && y < py + ph && y + h > py));
    let count = 0;
    const placed = {
      push: (box: [number, number, number, number]) => {
        count++;
        cells(box[0], box[1], box[2], box[3], (k) => {
          const list = grid.get(k);
          if (list) list.push(box);
          else grid.set(k, [box]);
        });
      },
    };
    const width = (font: string, text: string) => {
      const key = `${font}|${text}`;
      let w = this.textWidths.get(key);
      if (w === undefined) {
        ctx.font = font;
        w = ctx.measureText(text).width;
        this.textWidths.set(key, w);
      }
      return w;
    };
    ctx.textBaseline = "middle";
    for (const node of this.labelOrder) {
      if (node.role === "centre" && !this.labels.centre) continue;
      // Label budget: beyond MAX_LABELS the sky is unreadable anyway; focused and hovered stars always get theirs.
      if (count >= MAX_LABELS && node.id !== this.focused && node.id !== this.hover?.id) continue;
      const s = this.project(node.id);
      if (!s) continue;
      const [x, y, depth] = s;
      if (node.role === "cluster" && node.cluster) {
        const text = this.labels.more(node.cluster.relationType, node.cluster.hiddenCount);
        const font = "500 12px Inter, system-ui, sans-serif";
        const w = width(font, text) + 22;
        ctx.font = font;
        const h = 24;
        const bx = x - w / 2;
        const by = y + 10;
        if (!free(bx, by, w, h)) continue;
        placed.push([bx, by, w, h]);
        ctx.globalAlpha = 0.95 * progress;
        ctx.fillStyle = "rgba(18,26,46,0.78)";
        ctx.strokeStyle = tokens.color.glass.border;
        ctx.lineWidth = 1;
        roundRect(ctx, bx, by, w, h, 12);
        ctx.fill();
        ctx.stroke();
        ctx.fillStyle = tokens.color.text.secondary;
        ctx.fillText(text, bx + 11, by + h / 2 + 0.5);
        continue;
      }
      const size = 12 + Math.round(node.prominence * 2);
      const font = `500 ${size}px Inter, system-ui, sans-serif`;
      const w = width(font, node.label);
      ctx.font = font;
      const lx = x + 12;
      const ly = y;
      const isPrev = node.role === "previous";
      const h = isPrev ? 30 : size + 4;
      if (!free(lx, ly - size / 2 - 2, w, h) && node.id !== this.focused && node.id !== this.hover?.id) continue;
      placed.push([lx, ly - size / 2 - 2, w, h]);
      ctx.globalAlpha = (isPrev ? 0.6 : Math.max(0.45, depth)) * progress;
      ctx.lineJoin = "round";
      ctx.lineWidth = 3;
      ctx.strokeStyle = SKY_950;
      ctx.strokeText(node.label, lx, ly);
      ctx.fillStyle = tokens.color.text.primary;
      ctx.fillText(node.label, lx, ly);
      if (isPrev) {
        ctx.font = "600 9px Inter, system-ui, sans-serif";
        ctx.globalAlpha = 0.9 * progress;
        ctx.fillStyle = STARLIGHT;
        ctx.strokeText(this.labels.cameFrom, lx, ly + 14);
        ctx.fillText(this.labels.cameFrom, lx, ly + 14);
      }
    }

    // Design 05: members who join or leave in the chosen year get a ring and a word (the time panel says the same in text).
    ctx.globalAlpha = progress;
    for (const node of graph.nodes) {
      if (!node.mark) continue;
      const s = this.project(node.id);
      if (!s) continue;
      const colour = node.mark === "joins" ? MARK_JOINS : MARK_LEAVES;
      const word = node.mark === "joins" ? this.labels.joins : this.labels.leaves;
      ctx.strokeStyle = colour;
      ctx.lineWidth = 1.5;
      ctx.beginPath();
      ctx.arc(s[0], s[1], 34, 0, Math.PI * 2);
      ctx.stroke();
      if (word) {
        ctx.font = "600 11px Inter, system-ui, sans-serif";
        ctx.textAlign = "center";
        ctx.fillStyle = colour;
        ctx.fillText(word, s[0], s[1] - 22);
        ctx.textAlign = "start";
      }
    }

    ctx.globalAlpha = 1;
    const rings: [string | null, string, number][] = [
      [this.hover?.kind === "node" ? this.hover.id : null, "rgba(238,241,248,0.7)", 1.5],
      [this.focused, STARLIGHT, 2],
    ];
    for (const [id, colour, width] of rings) {
      if (!id) continue;
      const s = this.project(id);
      if (!s) continue;
      const r = id === graph.centre ? 26 : 16;
      ctx.strokeStyle = colour;
      ctx.lineWidth = width;
      ctx.beginPath();
      ctx.arc(s[0], s[1], r, 0, Math.PI * 2);
      ctx.stroke();
      if (colour === STARLIGHT) {
        ctx.globalAlpha = 0.25;
        ctx.lineWidth = 6;
        ctx.stroke();
        ctx.globalAlpha = 1;
      }
    }
  }
}

/** At most this many labels per frame (NFR-01); the list view always carries every name (FR-100). */
const MAX_LABELS = 150;

const rank = (role: string) => (role === "previous" ? 3 : role === "neighbour" ? 2 : role === "cluster" ? 1 : 0);

function segmentDistanceSq(px: number, py: number, ax: number, ay: number, bx: number, by: number): number {
  const dx = bx - ax;
  const dy = by - ay;
  const len = dx * dx + dy * dy;
  const t = len === 0 ? 0 : Math.max(0, Math.min(1, ((px - ax) * dx + (py - ay) * dy) / len));
  const x = ax + t * dx - px;
  const y = ay + t * dy - py;
  return x * x + y * y;
}

function roundRect(ctx: CanvasRenderingContext2D, x: number, y: number, w: number, h: number, r: number): void {
  ctx.beginPath();
  ctx.moveTo(x + r, y);
  ctx.arcTo(x + w, y, x + w, y + h, r);
  ctx.arcTo(x + w, y + h, x, y + h, r);
  ctx.arcTo(x, y + h, x, y, r);
  ctx.arcTo(x, y, x + w, y, r);
  ctx.closePath();
}
