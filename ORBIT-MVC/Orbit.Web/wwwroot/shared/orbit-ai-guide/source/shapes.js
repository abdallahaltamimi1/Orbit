// The workshop's tools: small functions that turn a profile or a formula into a mesh. They know nothing about the robot.
import * as THREE from "three";

export const TAU = Math.PI * 2;
export const clamp = (x, low = 0, high = 1) => Math.min(high, Math.max(low, x));
export const mix = (a, b, t) => a + (b - a) * t;
/** 0 below "from", 1 above "to", with a soft start and a soft end (no jump in speed or in acceleration). */
export const smooth = (from, to, x) => { const t = clamp((x - from) / (to - from)); return t * t * t * (t * (t * 6 - 15) + 10); };

/** Finds where f changes its sign between low and high. */
export const solve = (f, low, high, steps = 26) => {
  const start = f(low) < 0;
  for (let i = 0; i < steps; i++) { const middle = (low + high) / 2; if (f(middle) < 0 === start) low = middle; else high = middle; }
  return (low + high) / 2;
};

/** A sheet: point(i, j) gives the position for column i of nu and row j of nv. A closed sheet joins its last column with its first. */
export function sheet(nu, nv, point, { closed = false, flip = false, uv = () => [0, 0], normal: exact = null } = {}) {
  const positions = [], uvs = [], indices = [], at = (i, j) => j * (nu + 1) + i;
  for (let j = 0; j <= nv; j++) for (let i = 0; i <= nu; i++) { const p = point(closed && i === nu ? 0 : i, j); positions.push(...p); uvs.push(...uv(i, j, p)); }
  for (let j = 0; j < nv; j++) for (let i = 0; i < nu; i++) {
    const [a, b, c, d] = [at(i, j), at(i + 1, j), at(i + 1, j + 1), at(i, j + 1)];
    indices.push(...(flip ? [a, c, b, a, d, c] : [a, b, c, a, c, d]));
  }
  const geometry = new THREE.BufferGeometry();
  geometry.setAttribute("position", new THREE.Float32BufferAttribute(positions, 3));
  geometry.setAttribute("uv", new THREE.Float32BufferAttribute(uvs, 2));
  geometry.setIndex(indices);
  geometry.computeVertexNormals();
  const normal = geometry.attributes.normal, n = new THREE.Vector3(), m = new THREE.Vector3();
  if (closed) for (let j = 0; j <= nv; j++) {                       // both sides of the seam share one normal, so nobody sees the seam
    n.fromBufferAttribute(normal, at(0, j)).add(m.fromBufferAttribute(normal, at(nu, j))).normalize();
    normal.setXYZ(at(0, j), n.x, n.y, n.z); normal.setXYZ(at(nu, j), n.x, n.y, n.z);
  }
  for (const j of [0, nv]) {                                         // a row that is one point (a pole) also has one normal
    const p = at(0, j), q = at(nu >> 1, j), same = [0, 1, 2].every((k) => Math.abs(positions[p * 3 + k] - positions[q * 3 + k]) < 1e-6);
    if (!same || !closed) continue;
    n.set(0, 0, 0); for (let i = 0; i < nu; i++) n.add(m.fromBufferAttribute(normal, at(i, j)));
    n.normalize(); for (let i = 0; i <= nu; i++) normal.setXYZ(at(i, j), n.x, n.y, n.z);
  }
  // Where the formula of the surface is known, it gives the normals: ceramic shows the smallest dent in a reflection
  if (exact) for (let j = 0; j <= nv; j++) for (let i = 0; i <= nu; i++) { const e = exact(closed && i === nu ? 0 : i, j, positions.slice(at(i, j) * 3, at(i, j) * 3 + 3)); if (e) normal.setXYZ(at(i, j), ...e); }
  return geometry;
}
/** The normal of a distance formula at a point. */
export const slopeOf = (distance, p) => { const e = 1e-4, d = [0, 1, 2].map((x) => { const a = [...p], b = [...p]; a[x] += e; b[x] -= e; return distance(a) - distance(b); }), l = Math.hypot(...d) || 1; return d.map((v) => v / l); };

/** Rounds the corners of a profile. Every corner is [radius, height, how round]. */
function rounded(corners, steps = 5) {
  const points = [];
  corners.forEach(([x, y, r = 0], i) => {
    const before = corners[i - 1], after = corners[i + 1];
    if (!r || !before || !after) return points.push([x, y]);
    const a = new THREE.Vector2(before[0] - x, before[1] - y), b = new THREE.Vector2(after[0] - x, after[1] - y);
    const cut = Math.min(r, a.length() * 0.49, b.length() * 0.49); a.setLength(cut); b.setLength(cut);
    for (let k = 0; k <= steps; k++) { const t = k / steps, s = 1 - t; points.push([x + a.x * s * s + b.x * t * t, y + a.y * s * s + b.y * t * t]); }
  });
  return points;
}
/** Turns a profile round the y axis, like a piece of wood on a lathe. The profile runs from top to bottom. */
export const turned = (corners, { around = 32, steps = 4 } = {}) => {
  const line = rounded(corners, steps);
  return sheet(around, line.length - 1, (i, j) => { const a = i / around * TAU; return [Math.sin(a) * line[j][0], line[j][1], Math.cos(a) * line[j][0]]; }, { closed: true, flip: true });
};
export const disc = (r, half, edge, options) => turned([[0, half], [r, half, edge * 1.6], [r, -half, edge * 1.6], [0, -half]], options);
/** A stick with round ends from y = 0 to y = length, with a radius for each end. */
export const stick = (length, r0, r1 = r0, { around = 16, ring = 4 } = {}) => {
  const line = [];
  for (let k = 0; k <= ring; k++) { const a = k / ring * Math.PI / 2; line.push([Math.sin(a) * r1, length + Math.cos(a) * r1]); }
  for (let k = 0; k <= ring; k++) { const a = k / ring * Math.PI / 2; line.push([Math.cos(a) * r0, -Math.sin(a) * r0]); }
  return sheet(around, line.length - 1, (i, j) => { const a = i / around * TAU; return [Math.sin(a) * line[j][0], line[j][1], Math.cos(a) * line[j][0]]; }, { closed: true, flip: true });
};
/** A wire along a closed line. line(t) with t from 0 to 1 gives a point; out(point) looks away from the surface it lies on. */
export function wire(line, radius, { along = 96, around = 8, out = (p) => p.clone(), uv } = {}) {
  const points = Array.from({ length: along }, (_, i) => line(i / along));
  const frames = points.map((p, i) => {
    const tangent = points[(i + 1) % along].clone().sub(points[(i + along - 1) % along]).normalize(), n = out(p); n.addScaledVector(tangent, -n.dot(tangent)).normalize();
    return { p, n, side: n.clone().cross(tangent) };
  });
  return sheet(along, around, (i, j) => { const { p, n, side } = frames[i % along], a = (j % around) / around * TAU; return p.clone().addScaledVector(n, Math.cos(a) * radius).addScaledVector(side, Math.sin(a) * radius).toArray(); }, { closed: true, uv });
}
export const ring = (radius, thick, options) => wire((t) => new THREE.Vector3(Math.sin(t * TAU) * radius, 0, Math.cos(t * TAU) * radius), thick, options);

/** The surface of a distance formula as a mesh ("surface nets"); every point is then moved exactly onto the surface. */
export function sculpt(distance, low, high, cell) {
  const n = low.map((v, i) => Math.ceil((high[i] - v) / cell) + 1), at = (i, j, k) => (k * n[1] + j) * n[0] + i, field = new Float32Array(n[0] * n[1] * n[2]);
  for (let k = 0; k < n[2]; k++) for (let j = 0; j < n[1]; j++) for (let i = 0; i < n[0]; i++) field[at(i, j, k)] = distance([low[0] + i * cell, low[1] + j * cell, low[2] + k * cell]);
  const slope = (p) => slopeOf(distance, p);
  const positions = [], normals = [], indices = [], vertex = new Map(), corners = [0, 1, 2, 3, 4, 5, 6, 7].map((c) => [c & 1, c >> 1 & 1, c >> 2 & 1]);
  for (let k = 0; k < n[2] - 1; k++) for (let j = 0; j < n[1] - 1; j++) for (let i = 0; i < n[0] - 1; i++) {
    const values = corners.map(([a, b, c]) => field[at(i + a, j + b, k + c)]), inside = values.filter((v) => v < 0).length;
    if (!inside || inside === 8) continue;
    const sum = [0, 0, 0]; let count = 0;
    for (let a = 0; a < 8; a++) for (const bit of [1, 2, 4]) { const b = a | bit; if (a === b || values[a] < 0 === values[b] < 0) continue; const t = values[a] / (values[a] - values[b]); for (let x = 0; x < 3; x++) sum[x] += mix(corners[a][x], corners[b][x], t); count++; }
    let p = [i, j, k].map((v, x) => low[x] + (v + sum[x] / count) * cell);
    for (let step = 0; step < 4; step++) { const s = slope(p), d = distance(p); p = p.map((v, x) => v - s[x] * d); }
    vertex.set(at(i, j, k), positions.length / 3); positions.push(...p); normals.push(...slope(p));
  }
  const quad = (a, b, c, d, flip) => indices.push(...(flip ? [a, c, b, a, d, c] : [a, b, c, a, c, d])), v = (a, b, c) => vertex.get(at(a, b, c));
  for (let k = 1; k < n[2] - 1; k++) for (let j = 1; j < n[1] - 1; j++) for (let i = 1; i < n[0] - 1; i++) {
    const here = field[at(i, j, k)] < 0;
    if (here !== field[at(i + 1, j, k)] < 0) quad(v(i, j - 1, k - 1), v(i, j, k - 1), v(i, j, k), v(i, j - 1, k), !here);
    if (here !== field[at(i, j + 1, k)] < 0) quad(v(i - 1, j, k - 1), v(i - 1, j, k), v(i, j, k), v(i, j, k - 1), !here);
    if (here !== field[at(i, j, k + 1)] < 0) quad(v(i - 1, j - 1, k), v(i, j - 1, k), v(i, j, k), v(i - 1, j, k), !here);
  }
  const geometry = new THREE.BufferGeometry();
  geometry.setAttribute("position", new THREE.Float32BufferAttribute(positions, 3));
  geometry.setAttribute("normal", new THREE.Float32BufferAttribute(normals, 3));
  geometry.setAttribute("uv", new THREE.Float32BufferAttribute(new Float32Array(positions.length / 3 * 2), 2));
  return geometry.setIndex(indices);
}
