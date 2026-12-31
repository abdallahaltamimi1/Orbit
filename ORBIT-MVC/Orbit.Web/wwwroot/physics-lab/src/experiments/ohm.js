/* Ohm's law: a power supply, a switch, a component on its holder, and two meters that can be connected the right or the wrong way. */
import * as THREE from "three";
import * as kit from "../kit.js";
import { ohm, reading } from "../physics.js";

const { mesh, group, box, cylinder, disc, turned, merge } = kit;
const BANDS = { r47: ["#e8c51c", "#6d2f94", "#17191a"], r100: ["#6b3a1c", "#17191a", "#6b3a1c"], r220: ["#b3201a", "#b3201a", "#6b3a1c"] };

export function build(stage) {
  const { mat } = stage, root = new THREE.Group();
  const supply = powerSupply(stage); kit.place(supply, -0.44, 0, -0.1, 0.12);
  const board = holder(stage); kit.place(board, 0.02, 0, 0.13);
  const key = knife(stage); kit.place(key, -0.3, 0, 0.23, 0.05);
  const ammeter = multimeter(stage, "A"); kit.place(ammeter, 0.34, 0, 0.13, -0.12);
  const voltmeter = multimeter(stage, "V"); kit.place(voltmeter, 0.06, 0, -0.13, -0.04);
  root.add(supply, board, key, ammeter, voltmeter); stage.scene.add(root);
  stage.book.position.set(0.68, 0, 0.06); stage.book.rotation.y = -0.2;

  const halo = new THREE.Sprite(new THREE.SpriteMaterial({ map: stage.glowMap, color: 0xffb861, transparent: true, blending: THREE.AdditiveBlending, depthWrite: false })); halo.position.set(0, 0.066, 0); halo.scale.setScalar(0.24); board.add(halo);
  const light = new THREE.PointLight(0xffb964, 0, 1.2, 2); light.position.copy(halo.position); board.add(light);
  let wires = null, settings, result;

  /** The real circuit: supply, switch, ammeter and component in one line; the voltmeter beside the component. */
  function connect(swapped) {
    if (wires) { root.remove(wires); kit.release(wires); }
    const inLine = swapped ? voltmeter : ammeter, across = swapped ? ammeter : voltmeter;
    const at = (part, name) => { part.updateWorldMatrix(true, true); const p = part.getObjectByName(name).getWorldPosition(new THREE.Vector3()); return [p.x, p.y, p.z]; };
    const red = mat.red, black = mat.black, blue = mat.blue, options = { lift: 0.055 };
    wires = group(kit.lead(at(supply, "plus"), at(key, "a"), red, options), kit.lead(at(key, "b"), at(board, "a"), red, options), kit.lead(at(board, "b"), at(inLine, "plus"), black, options),
      kit.lead(at(inLine, "minus"), at(supply, "minus"), black, { lift: 0.06, out: 0.035, front: swapped ? 0.0 : 0.21 }), kit.lead(at(board, "a2"), at(across, "plus"), blue, { lift: 0.05, out: -0.015 }), kit.lead(at(board, "b2"), at(across, "minus"), blue, { lift: 0.05, out: -0.015 }));
    root.add(wires);
  }

  stage.touch(supply.knob, { part: "knob", start: (e) => { grip = { x: e.clientX, y: e.clientY, v: settings.voltage }; }, drag: (e) => api.onChange?.("voltage", grip.v + (e.clientX - grip.x - (e.clientY - grip.y)) / 22) });
  stage.touch(key, { part: "switch", press: () => api.onChange?.("circuit", settings.circuit === "open" ? "closed" : "open") });
  stage.touch(ammeter, { part: "ammeter" }); stage.touch(voltmeter, { part: "voltmeter" }); stage.touch(board, { part: "component" });
  let grip = null, wired = null, warm = 0, lever = 0;

  const update = (dt) => {
    // The filament needs a moment to become hot; the readings are those of the settled circuit.
    warm += ((result.kelvin > 700 ? (result.kelvin / 2700) ** 5 : 0) - warm) * Math.min(1, dt * 6);
    board.filament.emissiveIntensity = warm * 16; halo.material.opacity = Math.min(0.75, warm * 0.7); light.intensity = warm * 0.22;
    const goal = settings.circuit === "open" ? 0.95 : 0; lever += (goal - lever) * Math.min(1, dt * 12); key.lever.rotation.z = lever;
  };

  const api = {
    view: { from: [0.18, 0.72, 1.3], at: [0.0, 0.055, 0.02], wide: 0.88, near: 0.3, far: 2.4 }, still: true,
    set(next) {
      settings = next; result = ohm(next); board.show(next.component);
      if (wired !== next.meters) { wired = next.meters; connect(next.meters === "swapped"); }
      supply.display.show(next.voltage.toFixed(1)); supply.knob.rotation.y = 2.35 - next.voltage / 12 * 4.7;
      ammeter.display.show((reading(result.amps, 0.0001) * 1000).toFixed(1), "mA"); voltmeter.display.show(reading(result.volts, 0.01).toFixed(2), "V");
      api.onLive?.({ volts: result.volts, amps: result.amps });
    },
    run() { return {}; }, reset() {}, running: false,
    dispose() { stage.updates.delete(update); stage.scene.remove(root); kit.release(root); }
  };
  stage.updates.add(update);
  return api;
}

function powerSupply(stage) {
  const { mat } = stage, w = 0.25, h = 0.135, d = 0.2, y = h / 2 + 0.01, front = d / 2;
  const body = mesh(box(w, h, d, 0.008), mat.white, { at: [0, y, 0] }), face = mesh(box(w - 0.012, h - 0.014, 0.004, 0.0018), new THREE.MeshStandardMaterial({ color: 0x25323a, roughness: 0.55 }), { at: [0, y, front], cast: false });
  const feet = mesh(merge(...[[-1, 1], [1, 1], [-1, -1], [1, -1]].map(([x, z]) => cylinder(0.01, 0.011, 18).translate(x * (w / 2 - 0.025), 0.0055, z * (d / 2 - 0.025)))), mat.rubber);
  const { face: glass, display } = kit.screen({ digits: 4, label: "V", lit: "#54f0c8", ghost: "rgba(84,240,200,.06)", back: "#071512" }, 0.092, 0.044); glass.position.set(-0.056, y + 0.024, front + 0.0026);
  const knob = new THREE.Group(); knob.rotation.order = "XYZ"; const turning = new THREE.Group(); turning.position.set(0.068, y + 0.02, front + 0.002); turning.rotation.x = Math.PI / 2;
  const ridges = Array.from({ length: 28 }, (_, i) => box(0.0016, 0.014, 0.0016, 0.0004).translate(0.0195, 0.009, 0).rotateY(i * Math.PI * 2 / 28));
  knob.add(mesh(merge(turned([[0, 0.02], [0.016, 0.02], [0.0185, 0.017], [0.0195, 0.002], [0, 0.002]], 48), ...ridges), mat.black), mesh(box(0.0022, 0.0012, 0.012, 0.0004), mat.white, { at: [0, 0.0204, -0.009], cast: false })); turning.add(knob);
  const marks = kit.label("0        12", 0.07, 0.01, { ink: "#cfdadd" }); marks.position.set(0.068, y - 0.012, front + 0.0026);
  const socketAt = (x, material, name) => { const s = kit.socket(stage, material); s.rotation.x = Math.PI / 2; s.position.set(x, y - 0.04, front + 0.002); const tip = new THREE.Object3D(); tip.name = name; tip.position.set(x, y - 0.04, front + 0.012); return group(s, tip); };
  const vents = mesh(merge(...Array.from({ length: 9 }, (_, i) => box(0.0015, 0.05, 0.003, 0.0005).translate(w / 2, y, -0.055 + i * 0.012))), mat.black, { cast: false });
  const names = [["–", -0.03], ["+", 0.03]].map(([t, x]) => { const n = kit.label(t, 0.012, 0.012, { ink: "#e6eef0", weight: 700, size: 0.9 }); n.position.set(x + (x < 0 ? -0.017 : 0.017), y - 0.04, front + 0.0026); return n; });
  const title = kit.label("DC 0 – 12 V", 0.07, 0.011, { ink: "#9fb4ba" }); title.position.set(-0.056, y - 0.008, front + 0.0026);
  const result = group(kit.contact(stage, w * 1.3, d * 1.4, 0.65), body, face, feet, glass, turning, marks, vents, socketAt(-0.03, mat.black, "minus"), socketAt(0.03, mat.red, "plus"), ...names, title);
  stage.touch(result, { part: "supply" }); result.display = display; result.knob = knob;
  return result;
}

function holder(stage) {
  const { mat } = stage, base = mesh(box(0.17, 0.02, 0.09, 0.004), mat.oak, { at: [0, 0.011, 0] });
  const post = (x) => mesh(turned([[0, 0.034], [0.005, 0.034], [0.0065, 0.031], [0.0065, 0.024], [0.004, 0.022], [0.004, 0], [0, 0]], 28), mat.brass, { at: [x, 0.02, 0] });
  const sockets = [["a", -0.066, 0.026, mat.red], ["b", 0.066, 0.026, mat.black], ["a2", -0.066, -0.026, mat.blue], ["b2", 0.066, -0.026, mat.blue]].map(([name, x, z, material]) => { const s = kit.socket(stage, material); s.position.set(x, 0.02, z); const tip = new THREE.Object3D(); tip.name = name; tip.position.set(x, 0.031, z); return group(s, tip); });
  const strips = mesh(merge(box(0.008, 0.0016, 0.056, 0.0006).translate(-0.066, 0.0212, 0), box(0.008, 0.0016, 0.056, 0.0006).translate(0.066, 0.0212, 0), box(0.026, 0.0016, 0.008, 0.0006).translate(-0.054, 0.0214, 0), box(0.026, 0.0016, 0.008, 0.0006).translate(0.054, 0.0214, 0)), mat.brass);

  const resistors = Object.fromEntries(Object.entries(BANDS).map(([name, bands]) => {
    const body = mesh(turned([[0, -0.021], [0.006, -0.021], [0.0078, -0.018], [0.0078, -0.013], [0.0066, -0.0105], [0.0066, 0.0105], [0.0078, 0.013], [0.0078, 0.018], [0.006, 0.021], [0, 0.021]], 40).rotateZ(Math.PI / 2), new THREE.MeshStandardMaterial({ color: 0xcdb183, roughness: 0.42 }));
    const ring = (x, colour, r = 0.0068) => mesh(cylinder(r, 0.0032, 40).rotateZ(Math.PI / 2), new THREE.MeshStandardMaterial({ color: colour, roughness: 0.4, metalness: colour === "#b8923c" ? 0.8 : 0 }), { at: [x, 0, 0], cast: false });
    const legs = mesh(cylinder(0.0011, 0.084, 12).rotateZ(Math.PI / 2), mat.steel), value = kit.label(`${name.slice(1)} Ω`, 0.03, 0.013, { ink: "#1d2a2e" }); value.rotation.x = -Math.PI / 2; value.position.set(0, -0.0272, 0.029);
    const part = group(body, ring(-0.0155, bands[0], 0.008), ring(-0.0062, bands[1]), ring(0.0008, bands[2]), ring(0.0155, "#b8923c", 0.008), legs, value); part.position.y = 0.0485; return [name, part];
  }));

  const filament = new THREE.MeshStandardMaterial({ color: 0x6b6259, emissive: 0xffa43a, emissiveIntensity: 0, metalness: 0.6, roughness: 0.4 });
  const coil = new THREE.CatmullRomCurve3(Array.from({ length: 90 }, (_, i) => new THREE.Vector3(-0.006 + i / 89 * 0.012, Math.sin(i * 0.9) * 0.0011, Math.cos(i * 0.9) * 0.0011)));
  const glass = mesh(turned([[0.0062, 0], [0.0066, 0.006], [0.0115, 0.014], [0.0148, 0.024], [0.0142, 0.032], [0.009, 0.0385], [0, 0.041]], 48), mat.glass, { at: [0, 0.041, 0], cast: false }); glass.renderOrder = 3;
  const lamp = group(mesh(disc(0.017, 0.009), mat.black, { at: [0, 0.0205, 0] }), mesh(turned([[0, 0.014], [0.0068, 0.014], [0.0074, 0.012], [0.0068, 0.01], [0.0074, 0.008], [0.0068, 0.006], [0.0074, 0.004], [0.007, 0], [0, 0]], 32), mat.brass, { at: [0, 0.0292, 0] }), glass,
    mesh(new THREE.TubeGeometry(coil, 200, 0.00035, 6), filament, { at: [0, 0.066, 0], cast: false }), mesh(merge(cylinder(0.0004, 0.024, 6).translate(-0.006, 0.054, 0), cylinder(0.0004, 0.024, 6).translate(0.006, 0.054, 0)), mat.steel, { cast: false }), mesh(merge(cylinder(0.0012, 0.03, 10).rotateZ(Math.PI / 2).translate(-0.03, 0.024, 0), cylinder(0.0012, 0.03, 10).rotateZ(Math.PI / 2).translate(0.03, 0.024, 0)), mat.copper));
  const result = group(kit.contact(stage, 0.22, 0.13, 0.6), base, strips, post(-0.042), post(0.042), ...sockets, ...Object.values(resistors), lamp);
  result.filament = filament;
  result.show = (name) => { for (const [key, part] of Object.entries(resistors)) part.visible = key === name; lamp.visible = name === "lamp"; };
  return result;
}

function knife(stage) {
  const { mat } = stage, base = mesh(box(0.11, 0.016, 0.05, 0.004), mat.black, { at: [0, 0.009, 0] });
  const lever = new THREE.Group(); lever.position.set(-0.03, 0.033, 0);
  lever.add(mesh(box(0.066, 0.0035, 0.009, 0.001), mat.copper, { at: [0.033, 0, 0] }), mesh(turned([[0, 0.024], [0.004, 0.0235], [0.006, 0.018], [0.0045, 0.008], [0.005, 0], [0, 0]], 28).rotateZ(-Math.PI / 2), mat.red, { at: [0.062, 0, 0] }));
  const jaws = mesh(merge(...[-0.03, 0.028].flatMap((x) => [-1, 1].map((z) => box(0.009, 0.022, 0.0016, 0.0005).translate(x, 0.028, z * 0.0062)))), mat.copper);
  const sockets = [["a", -0.046, mat.red], ["b", 0.046, mat.red]].map(([name, x, material]) => { const s = kit.socket(stage, material); s.position.set(x, 0.017, 0); const tip = new THREE.Object3D(); tip.name = name; tip.position.set(x, 0.028, 0); return group(s, tip); });
  const result = group(kit.contact(stage, 0.15, 0.08, 0.6), base, jaws, lever, ...sockets); result.lever = lever;
  return result;
}

function multimeter(stage, kind) {
  const { mat } = stage, tilt = new THREE.Group(); tilt.rotation.x = 0.42; tilt.position.set(0, 0.0365, 0);
  const shell = mesh(box(0.092, 0.026, 0.162, 0.01), new THREE.MeshStandardMaterial({ color: kind === "A" ? 0xd89a1e : 0x1d6f86, roughness: 0.5 })), inlay = mesh(box(0.08, 0.027, 0.15, 0.008), mat.black, { at: [0, 0.0012, 0], cast: false });
  const { face, display } = kit.screen({ digits: 5, lcd: true, label: kind === "A" ? "mA" : "V" }, 0.068, 0.03); face.rotation.x = -Math.PI / 2; face.position.set(0, 0.0152, -0.048);
  const dial = mesh(merge(turned([[0, 0.006], [0.015, 0.006], [0.017, 0.004], [0.0175, 0], [0, 0]], 40), box(0.005, 0.006, 0.03, 0.0015).translate(0, 0.007, 0).rotateY(kind === "A" ? 0.7 : -0.6)), mat.grey, { at: [0, 0.0147, 0.006] });
  const ring = kit.label(kind === "A" ? "V      Ω      A" : "V      A      Ω", 0.06, 0.009, { ink: "#dfe8ea" }); ring.rotation.x = -Math.PI / 2; ring.position.set(0, 0.0152, -0.021);
  const letter = kit.label(kind, 0.014, 0.014, { ink: "#ffffff", weight: 800, size: 0.95 }); letter.rotation.x = -Math.PI / 2; letter.position.set(-0.029, 0.0152, 0.012);
  const sockets = [["minus", -0.018, mat.black], ["plus", 0.018, mat.red]].map(([name, x, material]) => { const s = kit.socket(stage, material); s.position.set(x, 0.0147, 0.054); const tip = new THREE.Object3D(); tip.name = name; tip.position.set(x, 0.026, 0.054); return group(s, tip); });
  tilt.add(shell, inlay, face, dial, ring, letter, ...sockets);
  const leg = mesh(box(0.07, 0.066, 0.004, 0.001), mat.black, { at: [0, 0.031, -0.066], turn: [0.35, 0, 0] });
  const result = group(kit.contact(stage, 0.14, 0.21, 0.55), tilt, leg); result.display = display;
  return result;
}
