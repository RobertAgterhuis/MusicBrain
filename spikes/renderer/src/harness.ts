// Shared measurement harness: layout via the worker, frame times, focus ring, label overlay. Read by scripts/measure.mjs.
import { buildFixture, type Fixture } from "./fixture";
export { prng } from "./fixture";

export interface Layout { xyz: Float32Array; hash: string; layoutMs: number }

export interface SpikeApi {
  renderer: string;
  ready: boolean;
  layoutHash: string;
  layoutMs: number;
  glRenderer: string;
  frameTimes: number[];
  /** JS time spent inside the renderer's frame callback (scripting cost, excludes GPU). */
  workTimes: number[];
  resetFrames(): void;
  /** Screen position (CSS px) of a node in the current frame. */
  screenOf(node: number): [number, number];
  /** Node under a screen position as the renderer's own hit-testing sees it, or -1. */
  lastHover: number;
  focused: number;
}

declare global { interface Window { spike: SpikeApi } }

/** ?sync=1: wait for the GPU at the end of each frame (1-px readPixels), so frame time includes GPU work (upper bound). */
export const GPU_SYNC = new URLSearchParams(location.search).get("sync") === "1";
const px = new Uint8Array(4);
export function gpuSync(...contexts: (WebGLRenderingContext | WebGL2RenderingContext)[]): void {
  if (!GPU_SYNC) return;
  for (const gl of contexts) gl.readPixels(0, 0, 1, 1, gl.RGBA, gl.UNSIGNED_BYTE, px);
}

export const SEED = Number(new URLSearchParams(location.search).get("seed") ?? 1979);
export const fixture: Fixture = buildFixture(SEED);

export function computeLayout(): Promise<Layout> {
  return new Promise((resolve) => {
    const worker = new Worker(new URL("./layout.worker.ts", import.meta.url), { type: "module" });
    worker.onmessage = (e: MessageEvent<Layout>) => { resolve(e.data); worker.terminate(); };
    worker.postMessage({ seed: SEED });
  });
}

export function glRendererName(gl: WebGLRenderingContext | WebGL2RenderingContext): string {
  const ext = gl.getExtension("WEBGL_debug_renderer_info");
  return ext ? String(gl.getParameter(ext.UNMASKED_RENDERER_WEBGL)) : String(gl.getParameter(gl.RENDERER));
}

export function startFrameClock(api: SpikeApi): void {
  let last = performance.now();
  const tick = (now: number) => { api.frameTimes.push(now - last); last = now; requestAnimationFrame(tick); };
  requestAnimationFrame(tick);
  api.resetFrames = () => { api.frameTimes = []; api.workTimes = []; };
}

/** Labels for the most prominent nodes + the focus ring, drawn on a 2D overlay in both renderers (parity). */
export function createOverlay(host: HTMLElement): { draw(project: (i: number) => [number, number, number] | null, focused: number, hover: number): void } {
  const canvas = document.createElement("canvas");
  canvas.className = "overlay";
  host.appendChild(canvas);
  const ctx = canvas.getContext("2d")!;
  const top = Array.from(fixture.prominence.keys()).sort((a, b) => fixture.prominence[b] - fixture.prominence[a]).slice(0, 40);
  return {
    draw(project, focused, hover) {
      const dpr = devicePixelRatio, w = host.clientWidth, h = host.clientHeight;
      if (canvas.width !== w * dpr) { canvas.width = w * dpr; canvas.height = h * dpr; }
      ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
      ctx.clearRect(0, 0, w, h);
      ctx.font = "500 12px Inter, system-ui, sans-serif";
      for (const i of top) {
        const p = project(i);
        if (!p) continue;
        ctx.globalAlpha = Math.max(0.25, Math.min(1, p[2]));
        ctx.fillStyle = "#F5F0E6";
        ctx.fillText(fixture.labels[i], p[0] + 10, p[1] + 4);
      }
      ctx.globalAlpha = 1;
      for (const [node, colour] of [[hover, "#5CE1E6"], [focused, "#F5C66B"]] as const) {
        if (node < 0) continue;
        const p = project(node);
        if (!p) continue;
        ctx.strokeStyle = colour; ctx.lineWidth = 2;
        ctx.beginPath(); ctx.arc(p[0], p[1], 14, 0, Math.PI * 2); ctx.stroke();
      }
    },
  };
}

/** Keyboard focus parity: Tab into the canvas, arrows cycle through nodes by prominence, Enter would travel. */
export function wireKeyboard(el: HTMLElement, api: SpikeApi, live: HTMLElement): void {
  const order = Array.from(fixture.prominence.keys()).sort((a, b) => fixture.prominence[b] - fixture.prominence[a]);
  let idx = -1;
  el.tabIndex = 0;
  el.setAttribute("role", "application");
  el.setAttribute("aria-label", "Constellation. Use arrow keys to move between artists.");
  el.addEventListener("keydown", (e) => {
    if (e.key !== "ArrowRight" && e.key !== "ArrowLeft") return;
    idx = (idx + (e.key === "ArrowRight" ? 1 : order.length - 1)) % order.length;
    api.focused = order[idx];
    live.textContent = fixture.labels[api.focused];
    e.preventDefault();
  });
}

export function newApi(renderer: string): SpikeApi {
  return { renderer, ready: false, layoutHash: "", layoutMs: 0, glRenderer: "", frameTimes: [], workTimes: [], resetFrames() {}, screenOf: () => [0, 0], lastHover: -1, focused: -1 };
}

/** Camera shared by both: slow orbit + mouse parallax (v3). */
export const cam = { yaw: 0, pitch: 0.18, mx: 0, my: 0 };
export function wireCamera(host: HTMLElement): (t: number) => void {
  host.addEventListener("pointermove", (e) => {
    const r = host.getBoundingClientRect();
    cam.mx = (e.clientX - r.left) / r.width - 0.5;
    cam.my = (e.clientY - r.top) / r.height - 0.5;
  });
  // Bounded sway (±0.35 rad, ~52 s period) like the v3 prototype; an unbounded orbit turns the flat constellation edge-on.
  return (t) => { cam.yaw = 0.35 * Math.sin(t * 0.00012) + cam.mx * 0.5; cam.pitch = 0.18 + cam.my * 0.3; };
}
