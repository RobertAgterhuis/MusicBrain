// Renderer B — plain three.js: Points (custom shader) for stars, LineSegments for edges, ribbon mesh for aurora,
// GPU-animated particles along ~300 factual edges, UnrealBloomPass, perspective camera with slow orbit + mouse parallax.
import * as THREE from "three";
import { EffectComposer } from "three/examples/jsm/postprocessing/EffectComposer.js";
import { OutputPass } from "three/examples/jsm/postprocessing/OutputPass.js";
import { RenderPass } from "three/examples/jsm/postprocessing/RenderPass.js";
import { UnrealBloomPass } from "three/examples/jsm/postprocessing/UnrealBloomPass.js";
import { GENRE_COLORS, RELATION_TYPES, STYLE_BY_TYPE } from "./fixture";
import { cam, computeLayout, gpuSync, createOverlay, fixture, glRendererName, newApi, prng, SEED, startFrameClock, wireCamera, wireKeyboard } from "./harness";

const api = (window.spike = newApi("three"));
const host = document.getElementById("stage")!;
const { xyz, hash, layoutMs } = await computeLayout();
api.layoutHash = hash; api.layoutMs = layoutMs;
const N = fixture.nodeCount;

const renderer = new THREE.WebGLRenderer({ antialias: false, powerPreference: "high-performance" });
renderer.setPixelRatio(Math.min(devicePixelRatio, 2));
renderer.setSize(host.clientWidth, host.clientHeight);
renderer.setClearColor(0x05070d, 1);
host.appendChild(renderer.domElement);
api.glRenderer = glRendererName(renderer.getContext());

const scene = new THREE.Scene();
const camera = new THREE.PerspectiveCamera(42, host.clientWidth / host.clientHeight, 0.05, 50);
camera.position.set(0, 0, 3.4);
const world = new THREE.Group();
scene.add(world);

// ---------- Stars ----------
const pos = new Float32Array(N * 3), col = new Float32Array(N * 3), size = new Float32Array(N), spike = new Float32Array(N);
const c = new THREE.Color();
for (let i = 0; i < N; i++) {
  pos.set([xyz[i * 3], xyz[i * 3 + 1], xyz[i * 3 + 2]], i * 3);
  c.set(GENRE_COLORS[fixture.genre[i]]); col.set([c.r, c.g, c.b], i * 3);
  size[i] = 3 + fixture.prominence[i] ** 3 * 16;
  spike[i] = fixture.prominence[i] > 0.97 ? 1 : 0;
}
const starGeo = new THREE.BufferGeometry();
starGeo.setAttribute("position", new THREE.BufferAttribute(pos, 3));
starGeo.setAttribute("color", new THREE.BufferAttribute(col, 3));
starGeo.setAttribute("size", new THREE.BufferAttribute(size, 1));
starGeo.setAttribute("spike", new THREE.BufferAttribute(spike, 1));
// Same premultiplied "over" blending as Sigma (ONE, ONE_MINUS_SRC_ALPHA) so both renderers composite stars identically.
const PREMULTIPLIED = { blending: THREE.CustomBlending, blendSrc: THREE.OneFactor, blendDst: THREE.OneMinusSrcAlphaFactor } as const;
const starMat = new THREE.ShaderMaterial({
  transparent: true, depthWrite: false, ...PREMULTIPLIED,
  uniforms: { u_pixelRatio: { value: renderer.getPixelRatio() } },
  vertexShader: /* glsl */ `
    attribute float size; attribute float spike; attribute vec3 color;
    uniform float u_pixelRatio;
    varying vec3 v_color; varying float v_spike; varying float v_depth;
    void main() {
      vec4 mv = modelViewMatrix * vec4(position, 1.0);
      float dist = -mv.z;
      v_depth = clamp((4.0 - dist) / 1.2, 0.0, 1.0);          // near = 1, far = 0 (depth fade + depth of field)
      v_color = color; v_spike = spike;
      gl_PointSize = size * (spike > 0.5 ? 4.5 : 2.6) * u_pixelRatio * (3.4 / dist) * 0.55;
      gl_Position = projectionMatrix * mv;
    }`,
  fragmentShader: /* glsl */ `
    varying vec3 v_color; varying float v_spike; varying float v_depth;
    void main() {
      vec2 uv = (gl_PointCoord - 0.5) * 2.0;
      float k = v_spike > 0.5 ? 4.5 : 2.6;
      vec2 q = uv * k;                                            // q in core radii
      float d = length(q);
      float blur = mix(0.9, 0.15, v_depth);
      float core = 1.0 - smoothstep(1.0 - blur, 1.0, d);
      float halo = exp(-d * 1.1) * 0.55;
      float spikes = v_spike * (exp(-abs(q.y) * 7.0) * exp(-abs(q.x) * 0.45) + exp(-abs(q.x) * 7.0) * exp(-abs(q.y) * 0.45)) * 0.8;
      float a = clamp(core + halo + spikes, 0.0, 1.0) * mix(0.3, 1.0, v_depth);
      vec3 colr = mix(v_color, vec3(1.0), (1.0 - smoothstep(0.0, 0.7, d)) * 0.85);
      gl_FragColor = vec4(colr * a, a);
    }`,
});
world.add(new THREE.Points(starGeo, starMat));

// ---------- Edges: solid + thin (LineSegments), dashed (LineDashedMaterial), aurora (ribbon mesh) ----------
const solid: number[] = [], thin: number[] = [], dashed: number[] = [], aurora: number[] = [], factual: number[] = [];
for (let e = 0; e < fixture.edgeSource.length; e++) {
  const style = STYLE_BY_TYPE[RELATION_TYPES[fixture.edgeType[e]]];
  (style === 0 ? solid : style === 1 ? dashed : style === 2 ? aurora : thin).push(e);
  if (style !== 2) factual.push(e);
}
function lineGeo(edges: number[]): THREE.BufferGeometry {
  const p = new Float32Array(edges.length * 6);
  edges.forEach((e, k) => {
    const a = fixture.edgeSource[e], b = fixture.edgeTarget[e];
    p.set([xyz[a * 3], xyz[a * 3 + 1], xyz[a * 3 + 2], xyz[b * 3], xyz[b * 3 + 1], xyz[b * 3 + 2]], k * 6);
  });
  return new THREE.BufferGeometry().setAttribute("position", new THREE.BufferAttribute(p, 3));
}
const lineMat = (hex: number, opacity: number) =>
  new THREE.LineBasicMaterial({ color: hex, transparent: true, opacity, blending: THREE.AdditiveBlending, depthWrite: false });
world.add(new THREE.LineSegments(lineGeo(solid), lineMat(0xf5c66b, 0.32)));
world.add(new THREE.LineSegments(lineGeo(thin), lineMat(0x9aa3b8, 0.12)));
const dashedLines = new THREE.LineSegments(lineGeo(dashed),
  new THREE.LineDashedMaterial({ color: 0x8fa8ff, dashSize: 0.012, gapSize: 0.01, transparent: true, opacity: 0.35, blending: THREE.AdditiveBlending, depthWrite: false }));
dashedLines.computeLineDistances();
world.add(dashedLines);

// Aurora ribbons for similar_to: quads oriented in the XY plane, soft gaussian across, shimmering along (opinion ≠ fact, FR-011).
const ribbonPos = new Float32Array(aurora.length * 4 * 3), ribbonUv = new Float32Array(aurora.length * 4 * 2), ribbonIdx: number[] = [];
aurora.forEach((e, k) => {
  const a = fixture.edgeSource[e], b = fixture.edgeTarget[e];
  const ax = xyz[a * 3], ay = xyz[a * 3 + 1], az = xyz[a * 3 + 2], bx = xyz[b * 3], by = xyz[b * 3 + 1], bz = xyz[b * 3 + 2];
  const dx = bx - ax, dy = by - ay, l = Math.hypot(dx, dy) || 1, w = 0.012, nx = (-dy / l) * w, ny = (dx / l) * w;
  ribbonPos.set([ax + nx, ay + ny, az, ax - nx, ay - ny, az, bx + nx, by + ny, bz, bx - nx, by - ny, bz], k * 12);
  ribbonUv.set([0, 1, 0, -1, 1, 1, 1, -1], k * 8);
  const o = k * 4; ribbonIdx.push(o, o + 1, o + 2, o + 2, o + 1, o + 3);
});
const ribbonGeo = new THREE.BufferGeometry();
ribbonGeo.setAttribute("position", new THREE.BufferAttribute(ribbonPos, 3));
ribbonGeo.setAttribute("uv", new THREE.BufferAttribute(ribbonUv, 2));
ribbonGeo.setIndex(ribbonIdx);
const ribbonMat = new THREE.ShaderMaterial({
  transparent: true, depthWrite: false, blending: THREE.AdditiveBlending, side: THREE.DoubleSide, uniforms: { u_time: { value: 0 } },
  vertexShader: `varying vec2 v_uv; void main(){ v_uv = uv; gl_Position = projectionMatrix * modelViewMatrix * vec4(position,1.0); }`,
  fragmentShader: `uniform float u_time; varying vec2 v_uv;
    void main(){ float a = exp(-v_uv.y*v_uv.y*3.0) * 0.22 * (0.65 + 0.35*sin(v_uv.x*18.0 - u_time*1.6));
      vec3 c = mix(vec3(1.0,0.48,0.78), vec3(0.36,0.88,0.9), v_uv.x); gl_FragColor = vec4(c*a, a); }`,
});
world.add(new THREE.Mesh(ribbonGeo, ribbonMat));

// ---------- Photons: 4 particles on each of ~300 factual edges, positions computed on the GPU from time ----------
const rnd = prng(SEED ^ 0xf00d);
const photonEdges = factual.filter(() => rnd() < 300 / factual.length);
const P = photonEdges.length * 4;
const pStart = new Float32Array(P * 3), pEnd = new Float32Array(P * 3), pPhase = new Float32Array(P);
photonEdges.forEach((e, k) => {
  const a = fixture.edgeSource[e], b = fixture.edgeTarget[e];
  for (let j = 0; j < 4; j++) {
    const idx = k * 4 + j;
    pStart.set([xyz[a * 3], xyz[a * 3 + 1], xyz[a * 3 + 2]], idx * 3);
    pEnd.set([xyz[b * 3], xyz[b * 3 + 1], xyz[b * 3 + 2]], idx * 3);
    pPhase[idx] = j / 4 + rnd() * 0.1;
  }
});
const photonGeo = new THREE.BufferGeometry();
photonGeo.setAttribute("position", new THREE.BufferAttribute(pStart, 3)); // bounding volume only
photonGeo.setAttribute("a_end", new THREE.BufferAttribute(pEnd, 3));
photonGeo.setAttribute("a_phase", new THREE.BufferAttribute(pPhase, 1));
const photonMat = new THREE.ShaderMaterial({
  transparent: true, depthWrite: false, blending: THREE.AdditiveBlending, uniforms: { u_time: { value: 0 }, u_pixelRatio: { value: renderer.getPixelRatio() } },
  vertexShader: `attribute vec3 a_end; attribute float a_phase; uniform float u_time; uniform float u_pixelRatio;
    void main(){ float f = fract(a_phase + u_time*0.18); vec4 mv = modelViewMatrix * vec4(mix(position, a_end, f), 1.0);
      gl_PointSize = 5.0 * u_pixelRatio * (3.4 / -mv.z); gl_Position = projectionMatrix * mv; }`,
  fragmentShader: `void main(){ float d = length(gl_PointCoord - 0.5) * 2.0; float a = exp(-d*d*4.0); gl_FragColor = vec4(vec3(1.0,0.93,0.78)*a, a); }`,
});
world.add(new THREE.Points(photonGeo, photonMat));
photonGeo.computeBoundingSphere();

// ---------- Post-processing: bloom ----------
const composer = new EffectComposer(renderer);
composer.addPass(new RenderPass(scene, camera));
// Threshold keeps bloom on the bright cores only (a v3 'glow', not a white-out).
const bloom = new UnrealBloomPass(new THREE.Vector2(host.clientWidth, host.clientHeight), 0.55, 0.4, 0.72);
composer.addPass(bloom);
composer.addPass(new OutputPass());

// ---------- Hit testing: CPU screen-space nearest within 12 px (2,000 points, on pointer move only) ----------
const v = new THREE.Vector3();
function project(i: number): [number, number, number] {
  v.set(xyz[i * 3], xyz[i * 3 + 1], xyz[i * 3 + 2]).applyMatrix4(world.matrixWorld);
  const dist = v.distanceTo(camera.position);
  v.project(camera);
  return [(v.x * 0.5 + 0.5) * host.clientWidth, (-v.y * 0.5 + 0.5) * host.clientHeight, (4 - dist) / 1.2];
}
let pointer: [number, number] | null = null;
host.addEventListener("pointermove", (e) => { const r = host.getBoundingClientRect(); pointer = [e.clientX - r.left, e.clientY - r.top]; });
function pick(): number {
  if (!pointer) return -1;
  let best = -1, bestD = 12 * 12;
  for (let i = 0; i < N; i++) {
    const [x, y] = project(i);
    const d = (x - pointer[0]) ** 2 + (y - pointer[1]) ** 2;
    if (d < bestD) { bestD = d; best = i; }
  }
  return best;
}
api.screenOf = (i) => { const [x, y] = project(i); return [x, y]; };

const overlay = createOverlay(host);
wireKeyboard(host, api, document.getElementById("live")!);
const updateCam = wireCamera(host);
let pickedFor: [number, number] | null = null;

function frame(t: number) {
  const work0 = performance.now();
  updateCam(t);
  world.rotation.set(cam.pitch, cam.yaw, 0, "YXZ");
  world.updateMatrixWorld();
  ribbonMat.uniforms.u_time.value = t / 1000;
  photonMat.uniforms.u_time.value = t / 1000;
  composer.render();
  gpuSync(renderer.getContext());
  if (pointer && pointer !== pickedFor) { api.lastHover = pick(); pickedFor = pointer; }
  overlay.draw(project, api.focused, api.lastHover);
  api.workTimes.push(performance.now() - work0);
  requestAnimationFrame(frame);
}
requestAnimationFrame(frame);
startFrameClock(api);
api.ready = true;
