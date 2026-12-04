// Renderer A — Sigma.js v3 + graphology with custom WebGL programs.
// ?mode=gpu (default): the 3D projection (orbit, parallax, perspective) runs in the vertex shaders; per frame only uniforms change and
//   Sigma re-renders without re-indexing. ?mode=cpu: positions are re-projected on the CPU and written back into the graph every frame.
import Graph from "graphology";
import Sigma from "sigma";
import { EdgeProgram, NodeProgram } from "sigma/rendering";
import type { NodeDisplayData, EdgeDisplayData, RenderParams } from "sigma/types";
import { floatColor } from "sigma/utils";
import { GENRE_COLORS, RELATION_TYPES, STYLE_BY_TYPE } from "./fixture";
import { cam, computeLayout, gpuSync, createOverlay, fixture, glRendererName, newApi, startFrameClock, wireCamera, wireKeyboard } from "./harness";

const MODE = new URLSearchParams(location.search).get("mode") === "cpu" ? "cpu" : "gpu";
const EXTENT = 2.6; // custom bbox [-1.3, 1.3] → Sigma normalises with ratio 2.6
const FOCAL = 2.5 / EXTENT; // perspective focal length in normalised units
const state = { project: MODE === "gpu" ? 1 : 0, time: 0 };

const PROJECT_GLSL = /* glsl */ `
uniform float u_yaw; uniform float u_pitch; uniform float u_project;
vec3 rot(vec3 c) {
  float cy = cos(u_yaw), sy = sin(u_yaw), cp = cos(u_pitch), sp = sin(u_pitch);
  vec3 r = vec3(c.x * cy - c.z * sy, c.y, c.x * sy + c.z * cy);
  return vec3(r.x, r.y * cp - r.z * sp, r.y * sp + r.z * cp);
}
// Returns projected normalised position (xy) and the perspective scale (z).
vec3 project3(vec2 pos, float z) {
  vec3 c = vec3(pos - 0.5, z);
  if (u_project > 0.5) c = rot(c);
  float s = ${FOCAL.toFixed(4)} / (${FOCAL.toFixed(4)} - c.z);
  vec2 p = u_project > 0.5 ? 0.5 + c.xy * s : pos;
  return vec3(p, s);
}`;

// ---------- Node program: white-hot core, halo, diffraction spikes, depth fade / depth of field ----------
const NODE_VERT = /* glsl */ `
attribute vec4 a_id; attribute vec4 a_color; attribute vec2 a_position; attribute float a_size; attribute float a_z;
attribute float a_spike; attribute float a_angle;
uniform mat3 u_matrix; uniform float u_sizeRatio; uniform float u_correctionRatio;
varying vec4 v_color; varying vec2 v_uv; varying float v_spike; varying float v_depth;
${PROJECT_GLSL}
void main() {
  vec3 pr = project3(a_position, a_z);
  float s = pr.z;
  float r0 = a_size * (u_project > 0.5 ? s : 1.0) * u_correctionRatio / u_sizeRatio * 2.0;
  float k = a_spike > 0.5 ? 7.0 : 3.2;
  #ifdef PICKING_MODE
  k = 2.0;
  #endif
  vec2 diff = r0 * k * 2.0 * vec2(cos(a_angle), sin(a_angle));
  gl_Position = vec4((u_matrix * vec3(pr.xy + diff, 1.0)).xy, 0.0, 1.0);
  v_uv = diff / r0;
  v_spike = a_spike;
  v_depth = clamp((s - 0.8) / 0.45, 0.0, 1.0);
  #ifdef PICKING_MODE
  v_color = a_id;
  #else
  v_color = a_color;
  #endif
}`;
const NODE_FRAG = /* glsl */ `
precision highp float;
varying vec4 v_color; varying vec2 v_uv; varying float v_spike; varying float v_depth;
void main() {
  float d = length(v_uv);
  #ifdef PICKING_MODE
  if (d > 1.0) discard;
  gl_FragColor = v_color;
  #else
  float blur = mix(0.9, 0.15, v_depth);              // depth of field: far stars have soft edges
  float core = 1.0 - smoothstep(1.0 - blur, 1.0, d);
  float halo = exp(-d * 1.1) * 0.55;
  float spikes = v_spike * (exp(-abs(v_uv.y) * 7.0) * exp(-abs(v_uv.x) * 0.45) + exp(-abs(v_uv.x) * 7.0) * exp(-abs(v_uv.y) * 0.45)) * 0.8;
  vec3 col = mix(v_color.rgb, vec3(1.0), (1.0 - smoothstep(0.0, 0.7, d)) * 0.85);
  float a = clamp(core + halo + spikes, 0.0, 1.0) * mix(0.3, 1.0, v_depth);
  gl_FragColor = vec4(col * a, a);
  #endif
}`;

type NodeUniform = "u_matrix" | "u_sizeRatio" | "u_correctionRatio" | "u_yaw" | "u_pitch" | "u_project";
class GlowNodeProgram extends NodeProgram<NodeUniform> {
  getDefinition() {
    const { FLOAT, UNSIGNED_BYTE, TRIANGLES } = WebGLRenderingContext;
    return {
      VERTICES: 3, VERTEX_SHADER_SOURCE: NODE_VERT, FRAGMENT_SHADER_SOURCE: NODE_FRAG, METHOD: TRIANGLES,
      UNIFORMS: ["u_matrix", "u_sizeRatio", "u_correctionRatio", "u_yaw", "u_pitch", "u_project"] as NodeUniform[],
      ATTRIBUTES: [
        { name: "a_position", size: 2, type: FLOAT }, { name: "a_size", size: 1, type: FLOAT }, { name: "a_z", size: 1, type: FLOAT },
        { name: "a_spike", size: 1, type: FLOAT },
        { name: "a_color", size: 4, type: UNSIGNED_BYTE, normalized: true }, { name: "a_id", size: 4, type: UNSIGNED_BYTE, normalized: true },
      ],
      CONSTANT_ATTRIBUTES: [{ name: "a_angle", size: 1, type: FLOAT }],
      CONSTANT_DATA: [[0], [(2 * Math.PI) / 3], [(4 * Math.PI) / 3]],
    };
  }
  processVisibleItem(nodeIndex: number, i: number, data: NodeDisplayData) {
    const d = data as NodeDisplayData & { zn: number; spike: number };
    const a = this.array;
    a[i++] = d.x; a[i++] = d.y; a[i++] = d.size; a[i++] = d.zn; a[i++] = d.spike; a[i++] = floatColor(d.color); a[i++] = nodeIndex;
  }
  setUniforms(p: RenderParams, { gl, uniformLocations: u }: { gl: WebGLRenderingContext; uniformLocations: Record<NodeUniform, WebGLUniformLocation> }) {
    gl.uniformMatrix3fv(u.u_matrix, false, p.matrix);
    gl.uniform1f(u.u_sizeRatio, p.sizeRatio); gl.uniform1f(u.u_correctionRatio, p.correctionRatio);
    gl.uniform1f(u.u_yaw, cam.yaw); gl.uniform1f(u.u_pitch, cam.pitch); gl.uniform1f(u.u_project, state.project);
  }
}

// ---------- Edge program: solid / dashed / aurora / thin, photons flowing along factual edges ----------
const EDGE_VERT = /* glsl */ `
attribute vec4 a_id; attribute vec4 a_color; attribute vec2 a_positionStart; attribute vec2 a_positionEnd;
attribute float a_zStart; attribute float a_zEnd; attribute float a_thickness; attribute float a_style;
attribute float a_positionCoef; attribute float a_normalCoef;
uniform mat3 u_matrix; uniform float u_sizeRatio; uniform float u_correctionRatio;
varying vec4 v_color; varying float v_along; varying float v_len; varying float v_n; varying float v_style; varying float v_depth;
${PROJECT_GLSL}
void main() {
  vec3 ps = project3(a_positionStart, a_zStart);
  vec3 pe = project3(a_positionEnd, a_zEnd);
  vec2 dir = pe.xy - ps.xy;
  float len = max(length(dir), 1e-6);
  vec2 n = vec2(-dir.y, dir.x) / len;
  float w = a_thickness * (a_style > 1.5 && a_style < 2.5 ? 7.0 : 1.0) * u_correctionRatio / u_sizeRatio;
  vec2 pos = mix(ps.xy, pe.xy, a_positionCoef) + n * w * a_normalCoef;
  gl_Position = vec4((u_matrix * vec3(pos, 1.0)).xy, 0.0, 1.0);
  v_along = a_positionCoef; v_len = len; v_n = a_normalCoef; v_style = a_style;
  v_depth = clamp((mix(ps.z, pe.z, a_positionCoef) - 0.8) / 0.45, 0.0, 1.0);
  #ifdef PICKING_MODE
  v_color = a_id;
  #else
  v_color = a_color;
  #endif
}`;
const EDGE_FRAG = /* glsl */ `
precision highp float;
uniform float u_time;
varying vec4 v_color; varying float v_along; varying float v_len; varying float v_n; varying float v_style; varying float v_depth;
void main() {
  #ifdef PICKING_MODE
  gl_FragColor = v_color;
  #else
  float edge = 1.0 - smoothstep(0.5, 1.0, abs(v_n));
  float a = 0.38 * edge;
  if (v_style > 2.5) a = 0.16 * edge;                                         // credit: thin
  else if (v_style > 1.5) a = exp(-v_n * v_n * 3.0) * 0.28 * (0.65 + 0.35 * sin(v_along * 18.0 - u_time * 1.6)); // aurora
  else if (v_style > 0.5) a *= step(0.45, fract(v_along * v_len * 140.0));    // dashed
  float photon = v_style > 1.5 && v_style < 2.5 ? 0.0 : exp(-pow((fract(v_along - u_time * 0.18) - 0.5) * 18.0, 2.0)) * 0.9 * edge;
  a = clamp(a + photon, 0.0, 1.0) * mix(0.35, 1.0, v_depth);
  vec3 col = mix(v_color.rgb, vec3(1.0), photon * 0.6);
  gl_FragColor = vec4(col * a, a);
  #endif
}`;

type EdgeUniform = "u_matrix" | "u_sizeRatio" | "u_correctionRatio" | "u_yaw" | "u_pitch" | "u_project" | "u_time";
class FxEdgeProgram extends EdgeProgram<EdgeUniform> {
  getDefinition() {
    const { FLOAT, UNSIGNED_BYTE, TRIANGLES } = WebGLRenderingContext;
    return {
      VERTICES: 6, VERTEX_SHADER_SOURCE: EDGE_VERT, FRAGMENT_SHADER_SOURCE: EDGE_FRAG, METHOD: TRIANGLES,
      UNIFORMS: ["u_matrix", "u_sizeRatio", "u_correctionRatio", "u_yaw", "u_pitch", "u_project", "u_time"] as EdgeUniform[],
      ATTRIBUTES: [
        { name: "a_positionStart", size: 2, type: FLOAT }, { name: "a_positionEnd", size: 2, type: FLOAT },
        { name: "a_zStart", size: 1, type: FLOAT }, { name: "a_zEnd", size: 1, type: FLOAT },
        { name: "a_thickness", size: 1, type: FLOAT }, { name: "a_style", size: 1, type: FLOAT },
        { name: "a_color", size: 4, type: UNSIGNED_BYTE, normalized: true }, { name: "a_id", size: 4, type: UNSIGNED_BYTE, normalized: true },
      ],
      CONSTANT_ATTRIBUTES: [{ name: "a_positionCoef", size: 1, type: FLOAT }, { name: "a_normalCoef", size: 1, type: FLOAT }],
      CONSTANT_DATA: [[0, 1], [0, -1], [1, 1], [1, 1], [0, -1], [1, -1]],
    };
  }
  processVisibleItem(edgeIndex: number, i: number, s: NodeDisplayData, t: NodeDisplayData, data: EdgeDisplayData) {
    const sz = (s as NodeDisplayData & { zn: number }).zn, tz = (t as NodeDisplayData & { zn: number }).zn;
    const a = this.array;
    a[i++] = s.x; a[i++] = s.y; a[i++] = t.x; a[i++] = t.y; a[i++] = sz; a[i++] = tz;
    a[i++] = data.size; a[i++] = (data as EdgeDisplayData & { style: number }).style; a[i++] = floatColor(data.color); a[i++] = edgeIndex;
  }
  setUniforms(p: RenderParams, { gl, uniformLocations: u }: { gl: WebGLRenderingContext; uniformLocations: Record<EdgeUniform, WebGLUniformLocation> }) {
    gl.uniformMatrix3fv(u.u_matrix, false, p.matrix);
    gl.uniform1f(u.u_sizeRatio, p.sizeRatio); gl.uniform1f(u.u_correctionRatio, p.correctionRatio);
    gl.uniform1f(u.u_yaw, cam.yaw); gl.uniform1f(u.u_pitch, cam.pitch); gl.uniform1f(u.u_project, state.project);
    gl.uniform1f(u.u_time, state.time);
  }
}

// ---------- Scene ----------
const api = (window.spike = newApi(`sigma-${MODE}`));
const host = document.getElementById("stage")!;
const { xyz, hash, layoutMs } = await computeLayout();
api.layoutHash = hash; api.layoutMs = layoutMs;

const graph = new Graph({ type: "undirected" });
const EDGE_COLOURS: Record<number, string> = { 0: "#F5C66B", 1: "#8FA8FF", 2: "#FF7AC6", 3: "#9AA3B8" };
for (let i = 0; i < fixture.nodeCount; i++) {
  graph.addNode(i, {
    x: xyz[i * 3], y: xyz[i * 3 + 1], zn: xyz[i * 3 + 2] / EXTENT,
    size: 1.6 + fixture.prominence[i] ** 3 * 7, color: GENRE_COLORS[fixture.genre[i]], spike: fixture.prominence[i] > 0.97 ? 1 : 0,
  });
}
for (let e = 0; e < fixture.edgeSource.length; e++) {
  const style = STYLE_BY_TYPE[RELATION_TYPES[fixture.edgeType[e]]];
  graph.addEdge(fixture.edgeSource[e], fixture.edgeTarget[e], { size: style === 3 ? 0.6 : 1, style, color: EDGE_COLOURS[style] });
}

const renderer = new Sigma(graph, host, {
  defaultNodeType: "glow", defaultEdgeType: "fx",
  nodeProgramClasses: { glow: GlowNodeProgram }, edgeProgramClasses: { fx: FxEdgeProgram },
  renderLabels: false, renderEdgeLabels: false, enableEdgeEvents: false, zIndex: false,
});
renderer.setCustomBBox({ x: [-EXTENT / 2, EXTENT / 2], y: [-EXTENT / 2, EXTENT / 2] });
// Sigma keeps one WebGL2 (fallback WebGL1) context per layer in a private map; the nodes layer tells us which GPU renders.
const contexts = (renderer as unknown as { webGLContexts: Record<string, WebGLRenderingContext> }).webGLContexts;
const gl = contexts.nodes;
const GPU_SYNC_ON = new URLSearchParams(location.search).get("sync") === "1";
api.glRenderer = glRendererName(gl);
renderer.on("enterNode", ({ node }) => { api.lastHover = Number(node); });
renderer.on("leaveNode", () => { api.lastHover = -1; });

// CPU projection: used by the overlay (labels, focus ring) in both modes, and for the graph itself in cpu mode.
function projectWorld(i: number): [number, number, number] {
  const x = xyz[i * 3], y = xyz[i * 3 + 1], z = xyz[i * 3 + 2];
  const cy = Math.cos(cam.yaw), sy = Math.sin(cam.yaw), cp = Math.cos(cam.pitch), sp = Math.sin(cam.pitch);
  const rx = x * cy - z * sy, rz0 = x * sy + z * cy;
  const ry = y * cp - rz0 * sp, rz = y * sp + rz0 * cp;
  const s = 2.5 / (2.5 - rz);
  return [rx * s, ry * s, s];
}
api.screenOf = (i) => { const [x, y] = projectWorld(i); const v = renderer.graphToViewport({ x, y }); return [v.x, v.y]; };
const overlay = createOverlay(host);
const live = document.getElementById("live")!;
wireKeyboard(host, api, live);
const updateCam = wireCamera(host);

function frame(t: number) {
  const work0 = performance.now();
  updateCam(t);
  state.time = t / 1000;
  if (MODE === "cpu") {
    graph.updateEachNodeAttributes((key, attr) => {
      const i = Number(key);
      const [x, y, s] = projectWorld(i);
      attr.x = x; attr.y = y; attr.size = (1.6 + fixture.prominence[i] ** 3 * 7) * s;
      attr.zn = (2.5 - 2.5 / s) / EXTENT; // keep shader depth fade consistent (rotated z)
      return attr;
    }, { attributes: ["x", "y", "size", "zn"] });
  } else {
    renderer.scheduleRender();
  }
  // Sigma renders on its own scheduled animation frame; with ?sync=1 we render now so the GPU wait covers this frame's work.
  if (GPU_SYNC_ON) { renderer.refresh({ partialGraph: { nodes: [], edges: [] }, skipIndexation: MODE === "gpu" }); gpuSync(...Object.values(contexts)); }
  overlay.draw((i) => { const [x, y, s] = projectWorld(i); const v = renderer.graphToViewport({ x, y }); return [v.x, v.y, (s - 0.8) / 0.45]; }, api.focused, api.lastHover);
  api.workTimes.push(performance.now() - work0);
  requestAnimationFrame(frame);
}
requestAnimationFrame(frame);
startFrameClock(api);
api.ready = true;
