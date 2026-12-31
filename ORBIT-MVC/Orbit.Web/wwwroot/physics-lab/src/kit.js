/* Laboratory equipment that several experiments use. Sizes are real sizes in metres, taken from ordinary school equipment. */
import * as THREE from "three";
import { RoundedBoxGeometry } from "three/addons/geometries/RoundedBoxGeometry.js";
import { mergeGeometries } from "three/addons/utils/BufferGeometryUtils.js";
import { Display, drawing } from "./textures.js";

export const box = (w, h, d, r = Math.min(w, h, d) * 0.12) => new RoundedBoxGeometry(w, h, d, 3, r);
export const cylinder = (r, h, sides = 40, top = r) => new THREE.CylinderGeometry(top, r, h, sides);
/** A turned part from its profile [radius, height], as on a lathe. */
export const turned = (profile, sides = 48) => new THREE.LatheGeometry(profile.map(([r, y]) => new THREE.Vector2(r, y)), sides);
/** A disc with a small bevel, so its edge catches the light. */
export const disc = (r, h, bevel = Math.min(h * 0.18, r * 0.12), sides = 48) => turned([[0, 0], [r - bevel, 0], [r, bevel], [r, h - bevel], [r - bevel, h], [0, h]], sides);
export const merge = (...parts) => mergeGeometries(parts.map((part) => part.index ? part.toNonIndexed() : part));

export function mesh(geometry, material, { at, turn, cast = true, receive = true } = {}) {
  const result = new THREE.Mesh(geometry, material);
  if (at) result.position.set(...at);
  if (turn) result.rotation.set(...turn);
  result.castShadow = cast; result.receiveShadow = receive;
  return result;
}
export const group = (...children) => { const result = new THREE.Group(); result.add(...children); return result; };
export const place = (object, x, y, z, turn = 0) => { object.position.set(x, y, z); object.rotation.y = turn; return object; };

/** The soft shadow where an object touches the bench. */
export function contact(stage, w, d, strength = 0.5) {
  const spot = new THREE.Mesh(new THREE.PlaneGeometry(w, d), new THREE.MeshBasicMaterial({ map: stage.shadowMap, transparent: true, opacity: strength, depthWrite: false }));
  spot.rotation.x = -Math.PI / 2; spot.position.y = 0.0008; spot.renderOrder = 1;
  return spot;
}

/** A printed label. The text is drawn at a readable size and never leaves the label. */
export function label(text, w, h, { ink = "#16323a", back = "rgba(0,0,0,0)", weight = 600, size = 0.62 } = {}) {
  const px = 2600, map = drawing(Math.round(w * px), Math.round(h * px), (ctx, cw, ch) => {
    ctx.fillStyle = back; ctx.fillRect(0, 0, cw, ch); ctx.fillStyle = ink; ctx.textAlign = "center"; ctx.textBaseline = "middle";
    let px = ch * size; do { ctx.font = `${weight} ${px}px Inter, "IBM Plex Sans Arabic", OrbitAuditArabic, Arial`; px -= 1; } while (px > 8 && ctx.measureText(text).width > cw * 0.94);
    ctx.fillText(text, cw / 2, ch / 2 + ch * 0.03);
  }, { sharp: 16 });
  return new THREE.Mesh(new THREE.PlaneGeometry(w, h), new THREE.MeshStandardMaterial({ map, transparent: true, roughness: 0.5 }));
}

/** A screen that shines a little, behind a thin pane. */
export function screen(options, w, h) {
  const display = new Display(options);
  const face = new THREE.Mesh(new THREE.PlaneGeometry(w, h), options.lcd ? new THREE.MeshStandardMaterial({ map: display.texture, roughness: 0.25 }) : new THREE.MeshStandardMaterial({ color: 0x0a0a0a, emissive: 0xffffff, emissiveMap: display.texture, emissiveIntensity: 1.5, roughness: 0.2 }));
  return { face, display };
}

/** The heavy foot, the steel rod and a clamp: the stand of every school laboratory. */
export function retortStand(stage, height, { base = [0.2, 0.13], rodAt = -0.035 } = {}) {
  const { mat } = stage, foot = mesh(box(base[0], 0.018, base[1], 0.006), mat.castIron, { at: [0, 0.011, 0] });
  const rod = mesh(merge(cylinder(0.006, height, 24).translate(rodAt, height / 2 + 0.012, 0), new THREE.SphereGeometry(0.006, 16, 10).translate(rodAt, height + 0.012, 0)), mat.steel);
  const nut = mesh(disc(0.012, 0.01), mat.darkSteel, { at: [rodAt, 0.02, 0] });
  const pads = mesh(merge(...[[-1, -1], [1, -1], [-1, 1], [1, 1]].map(([x, z]) => cylinder(0.008, 0.004, 14).translate(x * (base[0] / 2 - 0.018), 0.002, z * (base[1] / 2 - 0.018)))), mat.rubber);
  return group(contact(stage, base[0] * 1.35, base[1] * 1.6, 0.62), foot, rod, nut, pads);
}
/** A clamp for a rod: a block with a wing screw. It holds something at its right. */
export function boss(stage) {
  const { mat } = stage;
  const block = mesh(box(0.03, 0.03, 0.026, 0.004), mat.aluminium);
  const screw = mesh(merge(cylinder(0.003, 0.026, 12).rotateX(Math.PI / 2).translate(0, 0, 0.024), box(0.022, 0.006, 0.005, 0.002).translate(0, 0, 0.036)), mat.darkSteel);
  return group(block, screw);
}

/** A cable that hangs: its middle sinks by "sag". */
export function cable(points, material, radius = 0.0022) {
  const curve = new THREE.CatmullRomCurve3(points.map((p) => new THREE.Vector3(...p)), false, "centripetal");
  return mesh(new THREE.TubeGeometry(curve, points.length * 14, radius, 10), material);
}
/** A lead with a banana plug at each end, from socket to socket. */
export function lead(from, to, material, { lift = 0.05, drop = 0.004, out = 0.02, front = 0.05 } = {}) {
  const middle = [(from[0] + to[0]) / 2, Math.max(drop, 0.003), (from[2] + to[2]) / 2 + front];
  const wire = cable([[from[0], from[1] + 0.03, from[2]], [from[0], from[1] + lift, from[2] + out], middle, [to[0], to[1] + lift, to[2] + out], [to[0], to[1] + 0.03, to[2]]], material);
  const plug = ([x, y, z]) => mesh(merge(turned([[0, 0.034], [0.0035, 0.034], [0.0055, 0.026], [0.0055, 0.006], [0.004, 0], [0, 0]], 18).translate(x, y, z)), material);
  return group(wire, plug(from), plug(to));
}
export const socket = (stage, material) => group(mesh(turned([[0, 0.012], [0.004, 0.012], [0.004, 0.01], [0.0085, 0.01], [0.0095, 0.006], [0.0095, 0], [0, 0]], 24), material), mesh(cylinder(0.004, 0.0004, 16), stage.mat.brass, { at: [0, 0.0122, 0], cast: false }));

/** A light gate: a black fork with a lamp and an eye. Its light goes red when something interrupts it. */
export function lightGate(stage) {
  const { mat } = stage;
  const fork = mesh(merge(box(0.1, 0.014, 0.024, 0.003).translate(0, 0.036, 0), box(0.014, 0.075, 0.024, 0.003).translate(-0.043, 0, 0), box(0.014, 0.075, 0.024, 0.003).translate(0.043, 0, 0)), mat.black);
  const eye = mesh(merge(cylinder(0.003, 0.002, 14).rotateZ(Math.PI / 2).translate(-0.0355, -0.022, 0), cylinder(0.003, 0.002, 14).rotateZ(Math.PI / 2).translate(0.0355, -0.022, 0)), mat.darkSteel, { cast: false });
  const lamp = new THREE.MeshStandardMaterial({ color: 0x220505, emissive: 0x2bff88, emissiveIntensity: 1.6 });
  const light = mesh(new THREE.SphereGeometry(0.0034, 14, 10), lamp, { at: [0.022, 0.0445, 0.004], cast: false });
  const result = group(fork, eye, light);
  result.blocked = (yes) => { lamp.emissive.set(yes ? 0xff2a1a : 0x2bff88); lamp.emissiveIntensity = yes ? 3 : 1.6; };
  return result;
}

/** The bench timer: a sloped case with a red display. */
export function timer(stage, { title = "TIMER", unit = "s", digits = 5 } = {}) {
  const { mat } = stage, shape = new THREE.Shape([[-0.065, 0], [0.065, 0], [0.065, 0.03], [-0.05, 0.075], [-0.065, 0.075]].map(([x, y]) => new THREE.Vector2(x, y)));
  const width = 0.19, body = mesh(new THREE.ExtrudeGeometry(shape, { depth: width, bevelEnabled: true, bevelSize: 0.003, bevelThickness: 0.003, bevelSegments: 3 }).translate(0, 0.004, -width / 2).rotateY(-Math.PI / 2), mat.white);
  const front = new THREE.Group(), slope = Math.atan2(0.045, 0.115); front.position.set(0, 0.0577, 0.0085); front.rotation.x = -Math.PI / 2 + slope;
  const { face, display } = screen({ digits, label: unit }, 0.118, 0.046); face.position.set(-0.022, 0.014, 0.004);
  const bezel = mesh(box(0.128, 0.056, 0.003, 0.0014), mat.black, { at: [-0.022, 0.014, 0.0018], cast: false });
  const buttons = [["#0b6f6a", 0.066, 0.028, mat.teal], ["", 0.066, 0.0, mat.grey]].map(([, x, y, m]) => mesh(disc(0.008, 0.005).rotateX(Math.PI / 2), m, { at: [x, y, 0.003], cast: false }));
  const name = label(title, 0.1, 0.012); name.position.set(-0.022, -0.026, 0.0035);
  front.add(bezel, face, ...buttons, name);
  const result = group(contact(stage, 0.27, 0.21, 0.6), body, front); result.display = display;
  return result;
}

/** Slotted masses on a hanger: how many discs hang there follows the mass in grams. */
export function hanger(stage) {
  const { mat } = stage, result = new THREE.Group(), stack = new THREE.Group();
  const rod = mesh(merge(cylinder(0.0014, 0.085, 12).translate(0, -0.0535, 0), new THREE.TorusGeometry(0.005, 0.0012, 8, 20).translate(0, -0.006, 0), disc(0.0125, 0.0035).translate(0, -0.098, 0)), mat.brass);
  result.add(rod, stack);
  const slotted = (r, h) => { const shape = new THREE.Shape().absarc(0, 0, r, 0.16, Math.PI * 2 - 0.16); shape.lineTo(0.002, -0.0018); shape.lineTo(0.002, 0.0018); return new THREE.ExtrudeGeometry(shape, { depth: h - 0.001, bevelEnabled: true, bevelSize: 0.0005, bevelThickness: 0.0005, bevelSegments: 2, curveSegments: 40 }).rotateX(-Math.PI / 2); };
  const geometry = slotted(0.0125, 0.0062);
  result.load = (grams) => {
    stack.clear();
    const discs = Math.round(grams / 10) - 1;   // the hanger itself is 10 g
    for (let i = 0; i < discs; i++) { const one = mesh(geometry, mat.brass, { at: [0, -0.094 + i * 0.0068, 0] }); one.rotation.y = 0.5 + i * 2.1; stack.add(one); }
  };
  return result;
}

/** Everything of an experiment that must be freed when the student leaves it. */
export function release(object) {
  object.traverse((child) => { child.geometry?.dispose(); if (child.material && !child.material.shared) for (const material of [].concat(child.material)) { material.map?.dispose?.(); material.emissiveMap?.dispose?.(); } });
}
