// The teaching instruments that the robot can show: guide.present("cradle"). They are made of the robot's own materials and stand in
// the same light. Every maker returns { group, update(t) }: t is the time in seconds since the instrument appeared.
// The middle of an instrument is its zero point, and it fits into a ball with a radius of about 0.55.
import * as THREE from "three";
import { RoundedBoxGeometry } from "three/addons/geometries/RoundedBoxGeometry.js";
import { TAU, clamp, disc, mix, ring, smooth, stick, turned } from "./shapes.js";

const V = (x, y, z) => new THREE.Vector3(x, y, z);
const box = (x, y, z, r = 0.012) => new RoundedBoxGeometry(x, y, z, 3, Math.min(r, x / 2, y / 2, z / 2));
const ball = (r, detail = 32) => new THREE.SphereGeometry(r, detail, detail * 0.7 | 0);

/** The materials of the robot, and a few that only instruments need. */
export function objectMaterials(robot) {
  const colour = (r, g, b) => new THREE.Color().setRGB(r, g, b, THREE.LinearSRGBColorSpace), { envMap } = robot.ceramic;
  return {
    ceramic: robot.ceramic, satin: robot.satin, metal: robot.metal, teal: robot.teal, dark: robot.dark, pad: robot.pad,
    page: new THREE.MeshStandardMaterial({ color: colour(0.86, 0.87, 0.85), roughness: 0.75, envMap, side: THREE.DoubleSide }),
    slate: new THREE.MeshStandardMaterial({ color: colour(0.012, 0.075, 0.07), roughness: 0.62, envMap }),
    glow: new THREE.MeshStandardMaterial({ color: colour(0.1, 0.5, 0.46), roughness: 0.4, emissive: colour(0.08, 0.86, 0.76), emissiveIntensity: 1, envMap }),
    leaf: new THREE.MeshStandardMaterial({ color: colour(0.03, 0.3, 0.26), roughness: 0.6, envMap }),
    clear: new THREE.MeshPhysicalMaterial({ color: colour(0.75, 0.95, 0.93), roughness: 0.02, metalness: 0, envMap, envMapIntensity: 1.5, transparent: true, opacity: 0.34, side: THREE.DoubleSide, depthWrite: false, clearcoat: 1 }),
    light: new THREE.MeshBasicMaterial({ vertexColors: true, transparent: true, side: THREE.DoubleSide, depthWrite: false, toneMapped: false }),
    window: new THREE.MeshBasicMaterial({ color: "#ffffff", toneMapped: false })
  };
}

/** Puts a shape on the bench. The robot's materials read a colour for every point, so shapes without one get white. */
function workshop(materials) {
  return (material, geometry, parent, [x = 0, y = 0, z = 0] = [], [rx = 0, ry = 0, rz = 0] = []) => {
    if (!geometry.attributes.color) geometry.setAttribute("color", new THREE.Float32BufferAttribute(new Float32Array(geometry.attributes.position.count * 3).fill(1), 3));
    const mesh = new THREE.Mesh(geometry, materials[material]);
    mesh.position.set(x, y, z); mesh.rotation.set(rx, ry, rz); mesh.castShadow = mesh.receiveShadow = !materials[material].transparent; parent.add(mesh);
    return mesh;
  };
}
/** A straight stick between two points. */
const between = (a, b, r) => { const way = b.clone().sub(a); return stick(way.length(), r, r, { around: 12, ring: 2 }).applyQuaternion(new THREE.Quaternion().setFromUnitVectors(V(0, 1, 0), way.normalize())).translate(a.x, a.y, a.z); };
const groupIn = (parent, x = 0, y = 0, z = 0) => { const g = new THREE.Group(); g.position.set(x, y, z); parent.add(g); return g; };

export const OBJECTS = {
  /** An open book whose pages turn. */
  book(put, root) {
    root.rotation.set(0.72, -0.28, 0.05);
    const WIDE = 0.44, DEEP = 0.62, rise = (x) => 0.055 * Math.sin(Math.min(1, x / WIDE * 1.12) * Math.PI * 0.86) ** 0.7 + 0.02;
    for (const side of [1, -1]) {
      const shape = new THREE.Shape(); shape.moveTo(0, 0);
      for (let i = 0; i <= 18; i++) shape.lineTo(side * WIDE * i / 18, rise(WIDE * i / 18));
      shape.lineTo(side * WIDE, 0);
      put("page", new THREE.ExtrudeGeometry(shape, { depth: DEEP, bevelEnabled: false }).translate(0, 0, -DEEP / 2), root);
      put("teal", box(WIDE + 0.03, 0.022, DEEP + 0.05), root, [side * (WIDE / 2 + 0.015), -0.012, 0]);
      for (let line = 0; line < 7; line++) {
        if (side > 0 && line < 3) continue;                                // a drawing stands there
        const long = [0.3, 0.33, 0.28, 0.32, 0.31, 0.33, 0.2][line], from = 0.07, strip = new THREE.PlaneGeometry(long, 0.012, 14, 1).rotateX(-Math.PI / 2), p = strip.attributes.position;
        for (let i = 0; i < p.count; i++) { const x = from + long / 2 + p.getX(i); p.setXYZ(i, x * side, rise(x) + 0.003, p.getZ(i)); }
        strip.computeVertexNormals(); put("pad", side > 0 ? strip : flipped(strip), root, [0, 0, -0.22 + line * 0.072]);
      }
    }
    const curve = new THREE.CatmullRomCurve3(Array.from({ length: 30 }, (_, i) => { const x = 0.08 + i / 29 * 0.29; return V(x, rise(x) + 0.006, -0.16 + 0.065 * Math.sin(i / 29 * TAU)); }));
    put("teal", new THREE.TubeGeometry(curve, 48, 0.0065, 6), root);
    const leaf = put("page", new THREE.PlaneGeometry(WIDE, DEEP * 0.985, 18, 1).rotateX(-Math.PI / 2).translate(WIDE / 2, 0, 0), root), flat = leaf.geometry.attributes.position.array.slice();
    return (t) => {
      const beat = t % 3.4, turn = smooth(0.7, 2.1, beat), p = leaf.geometry.attributes.position;
      for (let i = 0; i < p.count; i++) {
        const x = flat[i * 3], far = x / WIDE, angle = Math.PI * turn + Math.sin(turn * Math.PI) * 0.75 * (0.35 - far);   // the outer edge follows a little later
        p.setXY(i, Math.cos(angle) * x, 0.012 + Math.max(rise(x) * Math.abs(Math.cos(angle)), 0) + Math.sin(angle) * x);
      }
      p.needsUpdate = true; leaf.geometry.computeVertexNormals(); root.position.y = 0.012 * Math.sin(t * 1.3);
    };
  },

  /** A blackboard on which a curve draws itself. */
  board(put, root) {
    root.rotation.set(-0.04, -0.24, 0);
    put("ceramic", box(1.06, 0.76, 0.045, 0.02), root); put("slate", box(0.96, 0.66, 0.02, 0.008), root, [0, 0, 0.02]);
    put("metal", box(0.5, 0.018, 0.06), root, [0.1, -0.375, 0.05]); put("page", stick(0.09, 0.012), root, [0.02, -0.352, 0.055], [0, 0, -Math.PI / 2]);
    put("page", between(V(-0.4, -0.24, 0.036), V(-0.4, 0.25, 0.036), 0.0035), root); put("page", between(V(-0.42, 0, 0.036), V(0.42, 0, 0.036), 0.0035), root);
    for (let i = 1; i <= 4; i++) put("page", between(V(-0.4 + i * 0.19, -0.014, 0.036), V(-0.4 + i * 0.19, 0.014, 0.036), 0.003), root);
    const at = (s, out = V()) => out.set(-0.4 + s * 0.78, 0.19 * Math.sin(s * TAU), 0.04), SEGMENTS = 120, ROUND = 7;
    const line = put("glow", new THREE.TubeGeometry(new THREE.CatmullRomCurve3(Array.from({ length: 40 }, (_, i) => at(i / 39, V()))), SEGMENTS, 0.0095, ROUND), root), point = put("glow", ball(0.024, 20), root);
    const arrow = put("page", between(V(0, 0, 0), V(0, 0.1, 0), 0.004), root);
    return (t) => {
      const beat = t % 6, drawn = smooth(0.25, 3.2, beat), gone = smooth(5.2, 5.9, beat), from = Math.floor(gone * SEGMENTS), to = Math.floor(drawn * SEGMENTS), s = to / SEGMENTS;
      line.geometry.setDrawRange(from * ROUND * 6, Math.max(0, to - from) * ROUND * 6);
      at(s, point.position); const slope = Math.atan2(0.19 * TAU * Math.cos(s * TAU), 0.78); arrow.position.copy(point.position); arrow.rotation.z = slope - Math.PI / 2;   // the tangent moves with the point
      point.scale.setScalar(Math.max(0.001, smooth(0.1, 0.3, beat) * (1 - gone))); arrow.scale.copy(point.scale); root.position.y = 0.012 * Math.sin(t * 1.2);
    };
  },

  /** A model of a school, as architects build it. Its windows light up one after the other. */
  school(put, root) {
    root.rotation.set(0.24, -0.5, 0); const model = groupIn(root, 0, -0.16, 0);
    put("ceramic", disc(0.62, 0.024, 0.014, { around: 72 }), model, [0, -0.13, 0]); put("teal", ring(0.575, 0.005, { along: 90, around: 6 }), model, [0, -0.103, 0]);
    for (const side of [1, -1]) { put("ceramic", box(0.32, 0.24, 0.26, 0.01), model, [side * 0.275, 0.018, -0.04]); put("teal", box(0.34, 0.018, 0.28, 0.006), model, [side * 0.275, 0.146, -0.04]); }
    put("ceramic", box(0.27, 0.32, 0.3, 0.01), model, [0, 0.058, -0.03]);
    const gable = new THREE.Shape([new THREE.Vector2(-0.175, 0), new THREE.Vector2(0.175, 0), new THREE.Vector2(0, 0.1)]);
    put("teal", new THREE.ExtrudeGeometry(gable, { depth: 0.36, bevelEnabled: true, bevelSize: 0.006, bevelThickness: 0.006, bevelSegments: 2 }), model, [0, 0.224, -0.17]);
    for (const x of [-0.105, -0.036, 0.036, 0.105]) put("ceramic", turned([[0, 0.115], [0.02, 0.115, 0.003], [0.013, 0.1], [0.0145, -0.1], [0.021, -0.115, 0.003], [0, -0.115]], { around: 18 }), model, [x, 0.105, 0.165]);
    put("ceramic", box(0.29, 0.02, 0.12, 0.005), model, [0, 0.222, 0.13]);
    for (let i = 0; i < 3; i++) put("satin", box(0.32 + i * 0.05, 0.028, 0.1 + i * 0.05, 0.004), model, [0, -0.022 - i * 0.028, 0.15 + i * 0.02]);
    put("slate", box(0.075, 0.15, 0.01, 0.003), model, [0, 0.06, 0.122]);
    const places = [...[-1, 1].flatMap((side) => [0, 1].flatMap((row) => [0, 1, 2].map((i) => V(side * (0.185 + i * 0.09), row ? -0.035 : 0.065, 0.092))))];
    const panes = new THREE.InstancedMesh(box(0.05, 0.062, 0.01, 0.003), put.materials.window, places.length), dark = new THREE.Color("#12403f"), bright = new THREE.Color("#ffe9ae"), tone = new THREE.Color(), m = new THREE.Matrix4();
    places.forEach((p, i) => { panes.setMatrixAt(i, m.makeTranslation(p.x, p.y, p.z)); panes.setColorAt(i, dark); }); model.add(panes);
    for (const [x, z, r] of [[-0.47, 0.18, 0.062], [0.46, 0.2, 0.07], [-0.36, 0.33, 0.05], [0.33, 0.35, 0.046]]) { put("metal", stick(0.07, 0.007), model, [x, -0.11, z]); put("leaf", ball(r, 22).scale(1, 1.18, 1), model, [x, -0.03 + r * 0.4, z]); }
    put("metal", stick(0.2, 0.0055), model, [0, 0.33, -0.05]);
    const flag = put("teal", new THREE.PlaneGeometry(0.13, 0.075, 12, 1).translate(0.065, 0, 0), model, [0.004, 0.49, -0.05]), flat = flag.geometry.attributes.position.array.slice(); flag.material = put.materials.leaf.clone(); flag.material.side = THREE.DoubleSide;
    return (t) => {
      for (let i = 0; i < places.length; i++) panes.setColorAt(i, tone.lerpColors(dark, bright, smooth(0, 0.35, t - 0.5 - (i * 5 % places.length) * 0.16)));
      panes.instanceColor.needsUpdate = true;
      const p = flag.geometry.attributes.position; for (let i = 0; i < p.count; i++) { const x = flat[i * 3]; p.setZ(i, 0.022 * (x / 0.13) * Math.sin(t * 5 - x * 34)); } p.needsUpdate = true; flag.geometry.computeVertexNormals();
      root.rotation.y = -0.5 + 0.22 * Math.sin(t * 0.32); root.position.y = 0.01 * Math.sin(t * 1.2);
    };
  },

  /** Newton's cradle: one ball falls, one ball flies. */
  cradle(put, root) {
    root.rotation.set(0.1, -0.42, 0);
    const TOP = 0.36, DEEP = 0.17, LONG = 0.45, R = 0.086;
    put("ceramic", box(0.98, 0.055, 0.5, 0.026), root, [0, -0.36, 0]); put("teal", box(0.8, 0.008, 0.34, 0.003), root, [0, -0.332, 0]);
    for (const z of [DEEP, -DEEP]) { put("metal", between(V(-0.42, TOP, z), V(0.42, TOP, z), 0.0135), root); for (const x of [-0.42, 0.42]) put("metal", between(V(x, -0.345, z), V(x, TOP, z), 0.0135), root); }
    const swings = [-2, -1, 0, 1, 2].map((i) => {
      const swing = groupIn(root, i * R * 2.004, TOP, 0); put("metal", ball(R, 40), swing, [0, -LONG, 0]);
      for (const z of [DEEP, -DEEP]) put("dark", between(V(0, 0, z), V(0, -LONG + R * 0.8, 0), 0.0028), swing);
      return swing;
    });
    return (t) => { const wave = Math.cos(t * 3.9), high = 0.62; swings[4].rotation.z = high * Math.max(0, wave); swings[0].rotation.z = high * Math.min(0, wave); };
  },

  /** Ethanol with its real angles: two carbon atoms, one oxygen atom in teal, six hydrogen atoms. */
  molecule(put, root) {
    const turning = groupIn(root), size = 0.305, c1 = V(0, 0, 0), c2 = V(1.53, 0, 0), o = c2.clone().add(V(0.334, 0.943, 0).multiplyScalar(1.43));
    const hydrogen = [[o, V(1, 0, 0), 0.96], [c2, V(0.334, -0.471, 0.816), 1.09], [c2, V(0.334, -0.471, -0.816), 1.09], [c1, V(-0.334, -0.943, 0), 1.09], [c1, V(-0.334, 0.471, 0.816), 1.09], [c1, V(-0.334, 0.471, -0.816), 1.09]].map(([from, way, long]) => [from, from.clone().add(way.multiplyScalar(long))]);
    const middle = V(1.25, 0.35, 0), place = (p) => p.clone().sub(middle).multiplyScalar(size);
    for (const [a, b] of [[c1, c2], [c2, o], ...hydrogen]) put("metal", between(place(a), place(b), 0.024), turning);
    put("dark", ball(0.125, 40), turning, place(c1).toArray()); put("dark", ball(0.125, 40), turning, place(c2).toArray()); put("teal", ball(0.122, 40), turning, place(o).toArray());
    for (const [, h] of hydrogen) put("ceramic", ball(0.083, 32), turning, place(h).toArray());
    return (t) => { turning.rotation.set(0.25 + 0.12 * Math.sin(t * 0.7), t * 0.55 - 0.4, 0.12); root.position.y = 0.015 * Math.sin(t * 1.3); };
  },

  /** A piece of DNA. */
  helix(put, root) {
    root.rotation.z = -0.3; const turning = groupIn(root), HIGH = 1.06, R = 0.215, TURNS = 1.45, at = (s, shift) => V(Math.cos(s * TURNS * TAU + shift) * R, (s - 0.5) * HIGH, Math.sin(s * TURNS * TAU + shift) * R), SHIFT = 2.4;
    for (const [material, shift] of [["ceramic", 0], ["teal", SHIFT]]) {
      put(material, new THREE.TubeGeometry(new THREE.CatmullRomCurve3(Array.from({ length: 60 }, (_, i) => at(i / 59, shift))), 160, 0.036, 14), turning);
      for (const s of [0, 1]) put(material, ball(0.036, 20), turning, at(s, shift).toArray());
    }
    for (let i = 0; i < 15; i++) {
      const s = (i + 0.7) / 15.4, a = at(s, 0), b = at(s, SHIFT), cut = a.clone().lerp(b, i % 2 ? 0.42 : 0.58);
      put(i % 3 ? "metal" : "pad", between(a, cut, 0.0165), turning); put(i % 3 ? "pad" : "metal", between(cut, b, 0.0165), turning);
    }
    return (t) => { turning.rotation.y = t * 0.75; root.position.y = 0.015 * Math.sin(t * 1.1); };
  },

  /** Two partners in geometry: the 12 corners of the outer solid belong to the 12 faces of the inner one. */
  solid(put, root) {
    const outer = groupIn(root), inner = groupIn(outer), g = (1 + Math.sqrt(5)) / 2, scale = 0.52 / Math.hypot(1, g), corners = [];
    for (const a of [1, -1]) for (const b of [g, -g]) corners.push(V(0, a, b), V(a, b, 0), V(b, 0, a));
    corners.forEach((c) => { c.multiplyScalar(scale); put("teal", ball(0.031, 20), outer, c.toArray()); });
    for (let i = 0; i < 12; i++) for (let j = i + 1; j < 12; j++) if (corners[i].distanceTo(corners[j]) < 2.1 * scale) put("metal", between(corners[i], corners[j], 0.0095), outer);
    put("ceramic", new THREE.DodecahedronGeometry(0.29), inner);
    return (t) => { outer.rotation.set(0.35, t * 0.42, 0.12); inner.scale.setScalar(1 + 0.05 * Math.sin(t * 1.4)); root.position.y = 0.014 * Math.sin(t * 1.2); };
  },

  /** An armillary sphere, the old instrument of geographers and historians. */
  armillary(put, root) {
    root.rotation.set(0.12, -0.3, 0); put("ceramic", disc(0.24, 0.025, 0.014, { around: 56 }), root, [0, -0.54, 0]); put("metal", stick(0.09, 0.02, 0.014), root, [0, -0.51, 0]);
    const frame = groupIn(root, 0, 0.03, 0), sky = groupIn(frame), planet = groupIn(sky), hoop = (material, r, thick, wide, rotation, parent) => put(material, turned([[r, wide], [r + thick, wide, 0.003], [r + thick, -wide, 0.003], [r, -wide]], { around: 96 }), parent, [], rotation);
    hoop("metal", 0.455, 0.018, 0.016, [Math.PI / 2, 0, 0], frame); hoop("ceramic", 0.485, 0.045, 0.011, [0, 0, 0], frame);
    sky.rotation.z = 0.41;                                                // the axis of the earth leans by 23.4 degrees
    put("metal", between(V(0, -0.45, 0), V(0, 0.45, 0), 0.0065), sky);
    hoop("teal", 0.4, 0.012, 0.024, [0, 0, 0], sky); hoop("metal", 0.408, 0.008, 0.009, [Math.PI / 2, 0, 0], sky); hoop("metal", 0.408, 0.008, 0.009, [Math.PI / 2, 0, Math.PI / 2], sky); hoop("teal", 0.4, 0.01, 0.014, [0.41, 0, 0], sky);
    for (const y of [0.17, -0.17]) put("metal", ring(Math.sqrt(0.41 ** 2 - y * y), 0.006, { along: 80, around: 8 }), sky, [0, y, 0]);
    put("ceramic", ball(0.115, 40), planet); for (const y of [0, 0.05, -0.05]) put("teal", ring(Math.sqrt(0.1165 ** 2 - y * y), 0.0028, { along: 60, around: 6 }), planet, [0, y, 0]);
    return (t) => { sky.rotation.y = t * 0.38; };
  },

  /** Two gears: the small one with 10 teeth turns 1.6 times as fast as the large one with 16. */
  gears(put, root) {
    root.rotation.set(-0.12, -0.42, 0); const tooth = 0.05;
    const gear = (material, teeth, x, y, z) => {
      const r = teeth * tooth / 2, shape = new THREE.Shape(), step = TAU / teeth;
      for (let i = 0; i < teeth; i++) for (const [a, radius] of [[-0.27, r - 0.034], [-0.13, r + 0.028], [0.13, r + 0.028], [0.27, r - 0.034]]) { const angle = (i + a) * step, p = [Math.cos(angle) * radius, Math.sin(angle) * radius]; if (!i && a === -0.27) shape.moveTo(...p); else shape.lineTo(...p); }
      const holes = teeth > 12 ? 5 : 0; for (let i = 0; i < holes; i++) { const hole = new THREE.Path(), a = i / holes * TAU; hole.absarc(Math.cos(a) * r * 0.58, Math.sin(a) * r * 0.58, r * 0.19, 0, TAU, true); shape.holes.push(hole); }
      const wheel = groupIn(root, x, y, z); put(material, new THREE.ExtrudeGeometry(shape, { depth: 0.08, bevelEnabled: true, bevelSize: 0.007, bevelThickness: 0.008, bevelSegments: 3, curveSegments: 24 }).translate(0, 0, -0.04), wheel);
      put("metal", disc(r * 0.24, 0.06, 0.008), wheel, [], [Math.PI / 2, 0, 0]); put("dark", disc(r * 0.1, 0.066, 0.004), wheel, [], [Math.PI / 2, 0, 0]);
      return wheel;
    };
    const large = gear("ceramic", 16, -0.13, -0.1, 0), a = 0.62, far = 26 * tooth / 2, small = gear("teal", 10, -0.13 + Math.cos(a) * far, -0.1 + Math.sin(a) * far, 0);
    return (t) => { const turn = t * 0.5; large.rotation.z = turn; small.rotation.z = -(turn - a) * 1.6 + a + Math.PI + Math.PI / 10; root.position.y = 0.012 * Math.sin(t * 1.2); };
  },

  /** Four beads count from 0 to 15 in the binary system: up is 1, down is 0. */
  counter(put, root) {
    root.rotation.set(0.05, -0.36, 0); const X = [-0.315, -0.105, 0.105, 0.315];
    put("ceramic", box(0.96, 0.07, 0.24, 0.03), root, [0, -0.35, 0]); put("ceramic", box(0.96, 0.05, 0.12, 0.024), root, [0, 0.35, 0]); for (const x of [-0.455, 0.455]) put("ceramic", box(0.05, 0.7, 0.1, 0.022), root, [x, 0, 0]);
    put("metal", between(V(-0.43, 0, -0.012), V(0.43, 0, -0.012), 0.007), root);
    const beads = X.map((x) => { put("metal", between(V(x, -0.32, 0), V(x, 0.33, 0), 0.0085), root); return [put("teal", ball(0.088, 34).scale(1, 0.8, 1), root, [x, 0, 0]), { y: -0.2 }]; });
    return (t) => { const beat = Math.max(0, t - 0.6) / 0.95, n = Math.floor(beat) % 16; beads.forEach(([bead, place], i) => { const bit = 3 - i, now = (n >> bit) & 1, next = ((n + 1) % 16 >> bit) & 1; place.y = mix(now, next, smooth(0.6, 1, beat % 1)); bead.position.y = mix(-0.225, 0.22, place.y); }); root.position.y = 0.012 * Math.sin(t * 1.2); };
  },

  /** A glass prism takes white light apart. */
  prism(put, root) {
    root.rotation.set(0.16, -0.3, 0); const H = 0.5, side = 0.29, corner = (i) => new THREE.Vector2(Math.sin(i / 3 * TAU) * side, Math.cos(i / 3 * TAU) * side);
    const shape = new THREE.Shape([corner(0), corner(1), corner(2)]), glass = new THREE.ExtrudeGeometry(shape, { depth: H, bevelEnabled: true, bevelSize: 0.012, bevelThickness: 0.012, bevelSegments: 3 }).translate(0, 0, -H / 2);
    const beam = (points, colours) => { const g = new THREE.BufferGeometry(); g.setAttribute("position", new THREE.Float32BufferAttribute(points.flat(), 3)); g.setAttribute("color", new THREE.Float32BufferAttribute(colours.flat(), 4)); g.setIndex(Array.from({ length: points.length / 2 - 1 }, (_, i) => [i * 2, i * 2 + 1, i * 2 + 2, i * 2 + 2, i * 2 + 1, i * 2 + 3]).flat()); g.computeVertexNormals(); return g; };
    const white = put("light", beam([[-0.62, -0.2, 0], [-0.62, -0.17, 0], [-0.13, 0.035, 0], [-0.13, 0.065, 0]], [[0.93, 1, 0.98, 0], [0.93, 1, 0.98, 0], [0.96, 1, 0.99, 1], [0.96, 1, 0.99, 1]]), root);
    const tones = ["#e5484d", "#f28c38", "#f5cf4a", "#4fbf7a", "#2bb6c4", "#3c7ddb", "#7a55c7"].map((c) => new THREE.Color(c)), colours = put("light", beam(tones.flatMap((_, i) => { const s = i / 6; return [[0.13, 0.075 - s * 0.03, 0], [0.62, 0.02 - s * 0.36, 0]]; }), tones.flatMap((c) => [[c.r, c.g, c.b, 0.95], [c.r, c.g, c.b, 0]])), root);
    const inside = put("light", beam([[-0.13, 0.035, 0], [-0.13, 0.065, 0], [0.13, 0.045, 0], [0.13, 0.078, 0]], [[1, 1, 1, 0.8], [1, 1, 1, 0.8], [1, 1, 1, 0.5], [1, 1, 1, 0.5]]), root);
    put("clear", glass, root).renderOrder = 2; put("ceramic", disc(0.3, 0.022, 0.012, { around: 60 }), root, [0, -0.24, 0]);
    white.renderOrder = colours.renderOrder = inside.renderOrder = 1;
    return (t) => { const on = smooth(0.35, 0.8, t), out = smooth(0.8, 1.6, t); put.materials.light.opacity = on; colours.scale.set(Math.max(0.001, out), Math.max(0.001, out), 1); colours.position.set(0.13 * (1 - out), 0.06 * (1 - out), 0); root.rotation.y = -0.3 + 0.12 * Math.sin(t * 0.5); };
  }
};
export const OBJECT_NAMES = Object.keys(OBJECTS);

/** Mirrored strips look down; this turns them round again. */
function flipped(geometry) { const index = geometry.index.array; for (let i = 0; i < index.length; i += 3) [index[i], index[i + 1]] = [index[i + 1], index[i]]; geometry.computeVertexNormals(); return geometry; }

export function makeObject(name, materials) {
  const group = new THREE.Group(), body = groupIn(group), put = workshop(materials); put.materials = materials; group.name = name;
  return { group, update: OBJECTS[name](put, body) };
}

/** Where an instrument stands beside the robot. side: 1 is the right side of the picture, -1 the left side. */
export const objectPlace = (side) => new THREE.Vector3(1.5 * side, 1.04, 0.12);

/** Brings instruments and takes them away. Only one is there at a time; it comes out of the open hand and goes back into it. */
export function makeTable(scene, robotMaterials, side, prepare) {
  const place = objectPlace(side), hand = new THREE.Vector3(0.95 * side, 0.72, 0.5), ready = new Map(); let materials = null, shown = null, wanted = null, leaving = [];
  const shadow = new THREE.Mesh(new THREE.PlaneGeometry(1.5, 1.1).rotateX(-Math.PI / 2), new THREE.ShaderMaterial({ transparent: true, depthWrite: false, uniforms: { power: { value: 0 } },
    vertexShader: "varying vec2 p; void main() { p = uv * 2. - 1.; gl_Position = projectionMatrix * modelViewMatrix * vec4(position, 1.); }", fragmentShader: "varying vec2 p; uniform float power; void main() { float r = 1. - smoothstep(.05, 1., length(p)); gl_FragColor = vec4(.008, .05, .06, .17 * r * r * power); }" }));
  shadow.position.set(place.x + 0.08, 0.002, place.z); shadow.renderOrder = -1; shadow.visible = false; scene.add(shadow);

  const table = {
    get busy() { return !!(shown || leaving.length); },
    /** 0 to 1: how much the hand holds something. The robot's arm follows this. */
    holding: 0,
    setSide(value) { place.copy(objectPlace(value)); hand.x = 0.95 * value; shadow.position.x = place.x + 0.08; if (shown) shown.group.position.copy(place); },
    async show(name) {
      wanted = name;
      if (shown?.name === name) return;
      if (shown) { leaving.push({ ...shown, end: 0 }); shown = null; }
      if (!name) return;
      if (!ready.has(name)) {
        materials ??= objectMaterials(robotMaterials);
        const made = makeObject(name, materials); made.group.position.copy(place); made.group.scale.setScalar(0.001); made.update(0);
        await prepare(made.group); ready.set(name, made);
        if (wanted !== name) return;                                     // the visitor has already moved on
      }
      leaving = leaving.filter((item) => item.name !== name);
      shown = { name, ...ready.get(name), age: 0 }; scene.add(shown.group);
    },
    update(seconds) {
      table.holding = mix(table.holding, wanted ? 1 : 0, 1 - Math.exp(-seconds * 6));
      for (const item of leaving) { item.end += seconds / 0.3; pose(item, 1 - smooth(0, 1, item.end)); if (item.end >= 1) scene.remove(item.group); }
      leaving = leaving.filter((item) => item.end < 1);
      if (shown) { shown.age += seconds; const x = clamp(shown.age / 0.75); pose(shown, x >= 1 ? 1 : 1 - (1 - x) ** 3 * Math.cos(x * 5)); shown.update(shown.age); }
      shadow.visible = table.busy; shadow.material.uniforms.power.value = table.holding;
    },
    dispose() {
      for (const { group } of ready.values()) group.traverse((n) => n.geometry?.dispose());
      for (const m of ["page", "slate", "glow", "leaf", "clear", "light", "window"]) materials?.[m].dispose();
      shadow.geometry.dispose(); shadow.material.dispose();
    }
  };
  function pose({ group }, size) { group.scale.setScalar(Math.max(0.001, size)); group.position.lerpVectors(hand, place, clamp(size)); }
  return table;
}
