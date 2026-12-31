// The ORBIT robot: its parts and its joints. Colours and light are in look.js, movements in motion.js.
// The owner approved this design on 2026-12-26. What must stay: the white ceramic body, the dark glass face, the jointed arms,
// the proportions, and the teal band with its bead, which repeats ORBIT's mark (a tilted ellipse with a dot).
//
// The same shapes stand as formulas in studio/robot.glsl, which makes the photographs. Change both together.
// Units: the robot is about 2 high. y is up, z is to the viewer, +x is on the right side of the picture.
import * as THREE from "three";
import { TAU, clamp, mix, smooth, solve, sheet, turned, disc, slopeOf, stick, wire, ring, sculpt } from "./shapes.js";

const V = (x, y, z) => new THREE.Vector3(x, y, z);
export const JOINT = { torso: 0.2, neck: 1.33, head: 1.57, headCentre: [0, 1.69, 0.025], shoulder: [0.468, 1.015, 0], upper: 0.352, fore: 0.39, hand: 1.2 };
export const BEAD_HOME = -0.62;

/* ---------- distance formulas that both the parts and the soft shadows use ---------- */
const length = Math.hypot;
// These two run many hundred thousand times while the robot is built, so they are written without lists
const roundBox = (px, py, pz, bx, by, bz, r) => {
  const x = Math.abs(px) - bx + r, y = Math.abs(py) - by + r, z = Math.abs(pz) - bz + r, ox = x > 0 ? x : 0, oy = y > 0 ? y : 0, oz = z > 0 ? z : 0;
  return Math.sqrt(ox * ox + oy * oy + oz * oz) + Math.min(Math.max(x, y, z), 0) - r;
};
const ellipsoid = (px, py, pz, rx, ry, rz) => {
  const x = px / rx, y = py / ry, z = pz / rz, a = Math.sqrt(x * x + y * y + z * z), b = Math.sqrt((x / rx) ** 2 + (y / ry) ** 2 + (z / rz) ** 2);
  return b < 1e-6 ? -Math.min(rx, ry, rz) : a * (a - 1) / b;
};
const headShape = (p) => mix(roundBox(p[0], p[1], p[2], 0.425, 0.302, 0.335, 0.255), ellipsoid(p[0], p[1], p[2], 0.452, 0.328, 0.362), 0.45);
const faceShape = (x, y) => roundBox(x, y + 0.004, 0, 0.338, 0.208, 0.165, 0.165);

/* ---------- body: an egg of two shells with the band between them ---------- */
const EGG = { low: 0.285, high: 0.392, between: 0.435, foot: 0.5, depth: 0.88 };
const EGG_B = (EGG.low - EGG.high) / EGG.between, EGG_A = Math.sqrt(1 - EGG_B ** 2);
const eggWidth = (y) => {
  const h = y - EGG.foot;
  if (h <= EGG.low * EGG_B) return Math.sqrt(Math.max(0, EGG.low ** 2 - h * h));
  if (h >= EGG.between + EGG.high * EGG_B) return Math.sqrt(Math.max(0, EGG.high ** 2 - (h - EGG.between) ** 2));
  return (EGG.low - EGG_B * h) / EGG_A;
};
const eggShape = ([x, y, z]) => { const a = length(x, z / EGG.depth); const h = y - EGG.foot, k = -a * EGG_B + h * EGG_A; return 0.92 * (k < 0 ? length(a, h) - EGG.low : k > EGG_A * EGG.between ? length(a, h - EGG.between) - EGG.high : a * EGG_A + h * EGG_B - EGG.low); };
/** The outline of the egg as a table, evenly spaced along its length: place 0 is the lowest point, 1 the top. */
const outline = (() => {
  const points = Array.from({ length: 401 }, (_, i) => { const y = 0.215 + (1.327 - 0.215) * (0.5 - 0.5 * Math.cos(Math.PI * i / 400)); return [eggWidth(y), y]; }), sums = [0];
  for (let i = 1; i < points.length; i++) sums.push(sums[i - 1] + length(points[i][0] - points[i - 1][0], points[i][1] - points[i - 1][1]));
  return (place) => { const s = clamp(place) * sums.at(-1); let i = 1; while (i < 400 && sums[i] < s) i++; const t = (s - sums[i - 1]) / (sums[i] - sums[i - 1]); return [mix(points[i - 1][0], points[i][0], t), mix(points[i - 1][1], points[i][1], t)]; };
})();
/** A point of the shell; depth moves it along the normal, in or out. */
const onEgg = (angle, place, depth = 0) => {
  const [r, y] = outline(place), p = [Math.sin(angle) * r, y, Math.cos(angle) * r * EGG.depth];
  if (!depth) return p;
  const [r1, y1] = outline(place + 0.002), [r0, y0] = outline(place - 0.002), l = length(r1 - r0, y1 - y0) || 1, up = -(r1 - r0) / l, side = (y1 - y0) / l;
  const n = V(Math.sin(angle) * side, up, Math.cos(angle) * side / EGG.depth).normalize();
  return [p[0] + n.x * depth, p[1] + n.y * depth, p[2] + n.z * depth];
};
const BAND = V(0.36, 1, 0.3).normalize(), BAND_AT = V(0, 0.86, 0);
/** The place of the band on the shell for one angle; aside moves over its width. */
const bandPlace = (angle, aside = 0) => solve((place) => { const p = onEgg(angle, place); return (p[0] - BAND_AT.x) * BAND.x + (p[1] - BAND_AT.y) * BAND.y + (p[2] - BAND_AT.z) * BAND.z - aside; }, 0.05, 0.95);
/** Where the bead is at an angle (0 is the front) and where it looks. */
export const onBand = (() => {
  const STEPS = 128, table = Array.from({ length: STEPS }, (_, i) => { const a = i / STEPS * TAU, place = bandPlace(a), p = V(...onEgg(a, place, -0.008)); return { p, n: V(...onEgg(a, place, 0.02)).sub(p).normalize() }; });
  return (angle, position, facing) => {
    const s = ((angle / TAU) % 1 + 1) % 1 * STEPS, i = Math.floor(s) % STEPS, a = table[i], b = table[(i + 1) % STEPS];
    position.lerpVectors(a.p, b.p, s % 1); facing.lerpVectors(a.n, b.n, s % 1).normalize();
  };
})();

const AROUND = 112;
function bodyShell(upper) {
  const side = upper ? 1 : -1, end = upper ? 0.945 : 0, columns = Array.from({ length: AROUND }, (_, i) => bandPlace(i / AROUND * TAU, side * 0.0165));
  const start = (angle) => columns[Math.round(angle / TAU * AROUND) % AROUND];
  const edge = [[0, -0.016], [0, -0.007], [0.0012, -0.003], [0.0035, -0.0008], [0.0075, 0]].map(([along, depth]) => (a) => onEgg(a, start(a) + side * along, depth));
  const skin = Array.from({ length: 34 }, (_, j) => (a) => onEgg(a, mix(start(a) + side * 0.0075, end, ((j + 1) / 34) ** 1.05)));
  const rows = [...edge, ...skin]; if (!upper) rows.reverse();
  return sheet(AROUND, rows.length - 1, (i, j) => rows[j](i / AROUND * TAU), { closed: true, normal: (i, j, p) => (skin.includes(rows[j]) ? slopeOf(eggShape, p) : null) });
}
/** The band itself. Its uv says how far round the body a point is, so that light can run along it. */
const bandStrip = (half, depth) => {
  const rows = [[-half, depth - 0.008], [-half, depth - 0.0015], [-half * 0.88, depth], [0, depth + 0.0005], [half * 0.88, depth], [half, depth - 0.0015], [half, depth - 0.008]];
  const places = Array.from({ length: AROUND }, (_, i) => rows.map(([aside]) => bandPlace(i / AROUND * TAU, aside)));
  return sheet(AROUND, rows.length - 1, (i, j) => onEgg(i / AROUND * TAU, places[i % AROUND][j], rows[j][1]), { closed: true, uv: (i) => [i / AROUND, 0] });
};
/** A dark seal where the ball of a shoulder sits in the shell. */
const shoulderSeal = (sign) => {
  const [x, y] = JOINT.shoulder, r = 0.113, line = (t) => { const b = t * TAU, at = (o) => [x - Math.cos(o) * r, y + Math.sin(o) * Math.cos(b) * r, Math.sin(o) * Math.sin(b) * r], o = solve((s) => eggShape(at(s)), 0.02, 2.6); const p = at(o); return V(p[0] * sign, p[1], p[2]); };
  return wire(line, 0.0095, { along: 56, around: 8, out: (p) => V(sign, 0, 0) });
};

/* ---------- head ---------- */
const FACE_AROUND = 128;
/** The outline of the face opening: how far from its middle, for an angle, where faceShape has the value "wide". */
const faceEdge = (angle, wide) => { const c = Math.cos(angle), s = Math.sin(angle), r = solve((d) => faceShape(c * d, -0.004 + s * d) - wide, 0.05, 0.6); return [c * r, -0.004 + s * r]; };
const headDepth = (x, y, depth) => solve((z) => headShape([x, y, z]) - depth, 0.02, 0.5);
const headAlong = (d, depth = 0) => { const r = solve((s) => headShape([d.x * s, d.y * s, d.z * s]) - depth, 0.1, 0.7); return [d.x * r, d.y * r, d.z * r]; };
const meridians = Array.from({ length: FACE_AROUND }, (_, i) => { const [x, y] = faceEdge(i / FACE_AROUND * TAU, 0.012); return V(x, y, headDepth(x, y, 0)).normalize(); });
const headRow = (place, depth = 0) => (i) => {              // place 0 is the edge of the face, 1 the middle of the back
  const from = meridians[i % FACE_AROUND], angle = Math.acos(clamp(-from.z, -1, 1)), s = Math.sin(angle);
  const t = typeof place === "function" ? place(i % FACE_AROUND) : place;
  return headAlong(V(0, 0, -1).multiplyScalar(Math.sin(t * angle) / s).addScaledVector(from, Math.sin((1 - t) * angle) / s).normalize(), depth);
};
const SPLIT = meridians.map((_, i) => solve((t) => headRow(t)(i)[2] + 0.075, 0.01, 0.95));   // the fine line where two shells meet
const headShell = (front) => {
  const near = (k) => (i) => SPLIT[i] + k, rows = front
    ? [headRow(0, -0.022), headRow(0, -0.008), headRow(0.003, -0.003), headRow(0.008, -0.0006), ...Array.from({ length: 18 }, (_, j) => headRow((i) => mix(0.013, SPLIT[i] - 0.0045, j / 17))), headRow(near(-0.0018), -0.0014), headRow(near(-0.0012), -0.009)]
    : [headRow(near(0.0012), -0.009), headRow(near(0.0018), -0.0014), ...Array.from({ length: 24 }, (_, j) => headRow((i) => mix(SPLIT[i] + 0.0045, 1, j / 23)))];
  return sheet(FACE_AROUND, rows.length - 1, (i, j) => rows[j](i), { closed: true, flip: true, normal: (i, j, p) => ((front ? j > 3 && j < 22 : j > 1) ? slopeOf(headShape, p) : null) });
};
function faceGlass() {
  const rows = 26;
  return sheet(FACE_AROUND, rows, (i, j) => {
    const [x, y] = faceEdge(i / FACE_AROUND * TAU, -0.001), t = 1 - j / rows, r = t > 0.93 ? mix(0.93, 1, Math.sin((t - 0.93) / 0.07 * Math.PI / 2)) : t, px = x * r, py = -0.004 + (y + 0.004) * r;
    return [px, py, headDepth(px, py, -0.0065 - 0.0085 * (t > 0.93 ? 1 - Math.cos((t - 0.93) / 0.07 * Math.PI / 2) : 0))];
  }, { closed: true, flip: false, uv: (i, j, p) => [p[0], p[1]], normal: (i, j, p) => (j > 2 ? slopeOf(headShape, p) : null) });
}
const faceFrame = () => wire((t) => { const [x, y] = faceEdge(t * TAU, 0.0075); return V(x, y, headDepth(x, y, -0.002)); }, 0.0068, { along: FACE_AROUND, around: 8, out: () => V(0, 0, 1) });
const faceGap = () => sheet(FACE_AROUND, 1, (i, j) => { const [x, y] = faceEdge(i / FACE_AROUND * TAU, j ? -0.01 : 0.013); return [x, y, headDepth(x, y, -0.02)]; }, { closed: true });

/* ---------- hand: a palm, three fingers and a thumb. y runs along the fingers, the palm looks to +z ---------- */
const FINGERS = {
  thumb: { base: [-0.047, 0.05, 0.004], direction: [-0.62, 0.74, 0.26], lengths: [0.041, 0.034, 0.027], radius: 0.0192 },
  index: { base: [-0.0355, 0.133, 0], direction: [-0.11, 1, 0], lengths: [0.048, 0.037, 0.03], radius: 0.0186 },
  middle: { base: [0, 0.138, 0], direction: [0, 1, 0], lengths: [0.053, 0.04, 0.031], radius: 0.019 },
  ring: { base: [0.0355, 0.132, 0], direction: [0.12, 1, 0], lengths: [0.045, 0.034, 0.028], radius: 0.018 }
};
export const FINGER_NAMES = Object.keys(FINGERS);
const palmShape = (p) => { const a = roundBox(p[0], p[1] - 0.078, p[2] + 0.002, 0.052, 0.05, 0.0215, 0.0205), b = roundBox(p[0], p[1] - 0.03, p[2] + 0.002, 0.034, 0.022, 0.018, 0.017), h = Math.max(0.03 - Math.abs(a - b), 0) / 0.03; return Math.min(a, b) - h * h * 0.0075; };
const cutAt = (geometry, z) => { const p = geometry.attributes.position, n = geometry.attributes.normal; for (let i = 0; i < p.count; i++) if (p.getZ(i) > z) { p.setZ(i, z); n.setXYZ(i, 0, 0, 1); } return geometry; };

/* ---------- soft shadows that never change: where a part is close to another one, less light arrives ---------- */
const openness = (p, n, blockers, reach) => {
  let hidden = 0;
  for (let i = 1; i <= 4; i++) { const d = reach * i / 4, q = [p[0] + n[0] * d, p[1] + n[1] * d, p[2] + n[2] * d]; hidden += clamp((d - Math.min(...blockers.map((f) => f(q)))) / d) / 2 ** (i - 1) / 1.875; }
  return 1 - 0.75 * hidden;
};
const headBlock = (p) => headShape([p[0], p[1] - JOINT.headCentre[1], p[2] - JOINT.headCentre[2]]);
const footBlock = ([x, y, z]) => Math.max(length(x, z) - 0.36, y - 0.141);
const shoulderBlock = ([x, y, z]) => length(Math.abs(x) - JOINT.shoulder[0], y - JOINT.shoulder[1], z) - 0.104;

/* ---------- putting it together ---------- */
/**
 * Builds the robot: one mesh for every material, all moved by one skeleton. That keeps the browser fast.
 * breathe() is called between the parts: the page can react to the visitor there, so building never blocks it.
 */
export async function buildRobot(breathe = () => {}) {
  const root = new THREE.Group(); root.name = "orbit-robot";
  const bones = [], index = {};
  const bone = (name, parent, [x, y, z]) => { const b = new THREE.Bone(); b.name = name; b.position.set(x, y, z); parent.add(b); index[name] = bones.push(b) - 1; return b; };
  const parts = {};
  const add = (boneName, material, geometry, move = null, blockers = null, reach = 0.2) => {
    if (move) geometry.applyMatrix4(move);
    (parts[material] ??= []).push({ bone: index[boneName], geometry, blockers, reach });
  };
  const at = (x, y, z) => new THREE.Matrix4().makeTranslation(x, y, z);
  const sideways = (sign, x, y, z) => at(x * sign, y, z).multiply(new THREE.Matrix4().makeRotationZ(-Math.PI / 2 * sign));   // a turned part whose top looks outwards

  const foot = bone("foot", root, [0, 0, 0]), torso = bone("torso", foot, [0, JOINT.torso, 0]);
  const neck = bone("neck", torso, [0, JOINT.neck - JOINT.torso, 0]), head = bone("head", neck, [0, JOINT.head - JOINT.neck, 0]);
  const bead = bone("bead", torso, [0, 0, 0]);

  // Foot. The dark column is longer than it looks, so the body can rise a little.
  add("foot", "ceramic", disc(0.365, 0.058, 0.034, { around: 72, steps: 8 }), at(0, 0.083, 0), [(p) => eggShape(p), ([x, y, z]) => Math.max(length(x, z) - 0.185, 0)], 0.16);
  add("foot", "dark", disc(0.335, 0.018, 0.006, { around: 64 }), at(0, 0.018, 0));
  add("foot", "band-light", ring(0.262, 0.005, { along: 90, around: 6 }), at(0, 0.1405, 0));
  const inTorso = at(0, -JOINT.torso, 0), torsoAt = (x, y, z) => at(x, y - JOINT.torso, z);
  add("torso", "dark", turned([[0.182, 0.21], [0.182, 0.03]], { around: 48 }), inTorso);
  add("torso", "metal", disc(0.215, 0.012, 0.006, { around: 64 }), torsoAt(0, 0.196, 0), [(p) => eggShape(p)], 0.09);

  await breathe();

  // Body
  const shade = [headBlock, footBlock, shoulderBlock];
  add("torso", "ceramic", bodyShell(true), inTorso, shade, 0.17); add("torso", "satin", bodyShell(false), inTorso, shade, 0.2);
  add("torso", "dark", bandStrip(0.02, -0.0125), inTorso); add("torso", "band", bandStrip(0.0125, -0.0035), inTorso);
  add("torso", "metal", disc(0.176, 0.017, 0.008, { around: 64 }), torsoAt(0, 1.296, 0), [headBlock], 0.1);
  add("bead", "bead", new THREE.SphereGeometry(0.03, 28, 20)); add("bead", "metal", ring(0.0385, 0.0075, { along: 40, around: 10 }).rotateX(Math.PI / 2), at(0, 0, 0.004));

  await breathe();

  // Neck and head
  const inHead = at(0, JOINT.headCentre[1] - JOINT.head, JOINT.headCentre[2]), headAt = (x, y, z) => inHead.clone().multiply(at(x, y, z));
  add("neck", "dark", turned([[0.112, 0.07], ...Array.from({ length: 21 }, (_, i) => [0.112 + (i % 2 ? 0.0028 : -0.0012), 0.036 - i * 0.0048]), [0.112, -0.08]], { around: 48 }));
  add("neck", "metal", disc(0.142, 0.014, 0.007, { around: 56 }), at(0, 1.366 - JOINT.neck, 0), [headBlock], 0.06);
  const neckShade = [([x, y, z]) => Math.max(length(x, z) - 0.16, y - 1.38), (p) => eggShape(p)];
  const underHead = [(p) => { const q = [p[0], p[1] + JOINT.head, p[2]]; return Math.min(...neckShade.map((f) => f(q))); }];
  add("head", "ceramic", headShell(true), inHead, underHead, 0.16); add("head", "ceramic", headShell(false), inHead, underHead, 0.16);
  add("head", "glass", faceGlass(), inHead); add("head", "metal", faceFrame(), inHead); add("head", "dark", faceGap(), inHead);
  add("head", "dark", new THREE.SphereGeometry(1, 24, 16).scale(0.415, 0.292, 0.318), inHead);
  for (const sign of [1, -1]) {
    const ear = headAt(0, 0, 0).multiply(sideways(sign, 0.432, -0.005, 0));
    add("head", "metal", turned([[0, 0.012], [0.074, 0.012, 0.002], [0.076, 0.026, 0.006], [0.098, 0.026, 0.014], [0.098, -0.05]], { around: 48 }), ear);
    add("head", "ceramic", disc(0.066, 0.012, 0.004, { around: 44 }), ear.clone().multiply(at(0, 0.012, 0)));
    add("head", "ear-light", ring(0.0705, 0.0044, { along: 56, around: 8 }), ear.clone().multiply(at(0, 0.02, 0)));
  }

  // Arms: every part hangs down from its joint
  const palmForm = sculpt(palmShape, [-0.066, -0.012, -0.036], [0.066, 0.142, 0.034], 0.0078);
  await breathe();
  for (const [side, sign] of [["left", 1], ["right", -1]]) {                    // left and right as the viewer sees +x and -x
    const [x, y, z] = JOINT.shoulder, ball = torsoAt(0, 0, 0).multiply(sideways(sign, x, y, z)), cap = 0.104;
    const slice = (from, to) => { const line = [[Math.sqrt(cap ** 2 - from ** 2) - 0.006, from, 0]]; for (let i = 0; i <= 14; i++) { const h = mix(from, to, i / 14); line.push([Math.sqrt(Math.max(0, cap ** 2 - h * h)) - (i === 0 ? 0.0012 : 0) - (i === 14 && to > -cap ? 0.0012 : 0), h]); } if (to > -cap) line.push([Math.sqrt(cap ** 2 - to ** 2) - 0.006, to]); return turned(line, { around: 48 }); };
    add("torso", "dark", shoulderSeal(sign), inTorso);
    add("torso", "dark", new THREE.SphereGeometry(0.1, 28, 18), torsoAt(x * sign, y, z));
    add("torso", "ceramic", slice(cap, -0.0282), ball.clone()); add("torso", "ceramic", slice(-0.0318, -cap), ball.clone());
    add("torso", "metal", disc(0.047, 0.012, 0.005), ball.clone().multiply(at(0, 0.0985, 0))); add("torso", "teal", ring(0.034, 0.003, { along: 40, around: 6 }), ball.clone().multiply(at(0, 0.1105, 0)));

    const upper = bone(`upper-${side}`, torso, [x * sign, y - JOINT.torso, z]), fore = bone(`fore-${side}`, upper, [0, -JOINT.upper, 0]), hand = bone(`hand-${side}`, fore, [0, -JOINT.fore, 0]);
    const U = JOINT.upper, F = JOINT.fore, hinge = new THREE.Matrix4().makeRotationZ(-Math.PI / 2);
    add(`upper-${side}`, "metal", turned([[0.04, -0.03], [0.04, -U]], { around: 24 }));
    add(`upper-${side}`, "ceramic", turned([[0.036, -0.107], [0.0745, -0.107, 0.021], [0.0635, 0.076 - U, 0.019], [0.036, 0.076 - U]], { around: 36, steps: 6 }));
    add(`fore-${side}`, "dark", disc(0.066, 0.056, 0.006), hinge.clone());
    for (const s of [1, -1]) {
      const face = new THREE.Matrix4().makeRotationZ(-Math.PI / 2 * s);
      add(`fore-${side}`, "metal", disc(0.055, 0.0085, 0.004), face.clone().multiply(at(0, 0.056, 0))); add(`fore-${side}`, "teal", ring(0.04, 0.0032, { along: 44, around: 6 }), face.clone().multiply(at(0, 0.0645, 0)));
    }
    add(`fore-${side}`, "metal", turned([[0.034, -0.03], [0.034, -F]], { around: 24 }));
    add(`fore-${side}`, "ceramic", turned([[0.03, -0.084], [0.0615, -0.084, 0.02], [0.0725, 0.048 - F, 0.018], [0.04, 0.048 - F]], { around: 36, steps: 6 }));
    add(`fore-${side}`, "teal", disc(0.059, 0.0075, 0.003), at(0, 0.04 - F, 0));

    // The hand is made for one side and mirrored for the other
    const big = new THREE.Matrix4().makeScale(JOINT.hand, JOINT.hand, JOINT.hand), k = JOINT.hand;
    add(`fore-${side}`, "dark", new THREE.SphereGeometry(0.041, 24, 16), at(0, -F, 0));
    const palm = () => palmForm.clone();
    add(`hand-${side}`, "ceramic", cutAt(palm(), 0.009), big.clone()); add(`hand-${side}`, "pad", palm(), new THREE.Matrix4().makeScale(k * 0.965, k * 0.98, k * 0.94).multiply(at(0, 0.0015, 0.0001)));
    for (const [name, finger] of Object.entries(FINGERS)) {
      const base = bone(`${name}-${side}`, hand, [finger.base[0] * sign * k, finger.base[1] * k, finger.base[2] * k]);
      const y = V(finger.direction[0] * sign, finger.direction[1], finger.direction[2]).normalize(), zAxis = V(0, 0, 1).addScaledVector(y, -y.z).normalize();
      base.quaternion.setFromRotationMatrix(new THREE.Matrix4().makeBasis(y.clone().cross(zAxis), y, zAxis));
      let parent = base;
      finger.lengths.forEach((l, i) => {
        const joint = bone(`${name}-${side}-${i}`, parent, i ? [0, finger.lengths[i - 1] * k, 0] : [0, 0, 0]), r = finger.radius * (1 - 0.11 * i) * k, L = l * k; parent = joint;
        add(joint.name, "dark", new THREE.SphereGeometry(r * 0.93, 14, 10));
        add(joint.name, "ceramic", cutAt(stick(L - 0.019, r * 1.04, r * 0.95), r * 0.42), at(0, 0.011, 0)); add(joint.name, "pad", stick(L - 0.02, r * 1.0, r * 0.91), at(0, 0.0112, 0));
      });
    }
  }

  // One mesh for every material
  await breathe();
  root.updateMatrixWorld(true);
  const skeleton = new THREE.Skeleton(bones);
  for (const [name, list] of Object.entries(parts)) {
    const mesh = new THREE.SkinnedMesh(await merge(list, bones, breathe), new THREE.MeshStandardMaterial({ name, vertexColors: true }));
    mesh.name = name; mesh.frustumCulled = false; mesh.castShadow = mesh.receiveShadow = true; root.add(mesh); mesh.bind(skeleton, new THREE.Matrix4());
  }
  root.userData.bones = Object.fromEntries(bones.map((b) => [b.name, b]));
  return root;
}

async function merge(list, bones, breathe) {
  const total = list.reduce((n, { geometry }) => n + geometry.attributes.position.count, 0);
  const position = new Float32Array(total * 3), normal = new Float32Array(total * 3), uv = new Float32Array(total * 2), color = new Float32Array(total * 3).fill(1), skinIndex = new Uint16Array(total * 4), skinWeight = new Float32Array(total * 4), indices = [];
  let start = 0;
  for (const { bone, geometry, blockers, reach } of list) {
    if (blockers) await breathe();
    const count = geometry.attributes.position.count, mirrored = geometry.attributes.position;
    if (blockers) {
      const place = bones[bone].getWorldPosition(new THREE.Vector3()), own = bones[bone].name === "head" ? [0, 0, 0] : place.toArray();
      for (let i = 0; i < count; i++) {
        const p = [0, 1, 2].map((a) => mirrored.array[i * 3 + a] + own[a]), n = [0, 1, 2].map((a) => geometry.attributes.normal.array[i * 3 + a]);
        color.fill(openness(p, n, blockers, reach), (start + i) * 3, (start + i) * 3 + 3);
      }
    }
    geometry.applyMatrix4(bones[bone].matrixWorld);
    position.set(geometry.attributes.position.array, start * 3); normal.set(geometry.attributes.normal.array, start * 3); uv.set(geometry.attributes.uv.array, start * 2);
    for (let i = 0; i < count; i++) { skinIndex[(start + i) * 4] = bone; skinWeight[(start + i) * 4] = 1; }
    for (const i of geometry.index.array) indices.push(i + start);
    start += count; geometry.dispose();
  }
  const merged = new THREE.BufferGeometry();
  for (const [name, array, size] of [["position", position, 3], ["normal", normal, 3], ["uv", uv, 2], ["color", color, 3], ["skinIndex", skinIndex, 4], ["skinWeight", skinWeight, 4]]) merged.setAttribute(name, new THREE.BufferAttribute(array, size));
  return merged.setIndex(indices);
}
