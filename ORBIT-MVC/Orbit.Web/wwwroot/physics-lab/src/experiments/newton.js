/* Newton's second law: a cart on an aluminium track, pulled over a pulley by a hanging mass. A light gate stops the timer. */
import * as THREE from "three";
import * as kit from "../kit.js";
import { scale } from "../textures.js";
import { newton, reading } from "../physics.js";

const { mesh, group, box, cylinder, disc, turned, merge } = kit;
const TRACK = { left: -0.78, right: 0.94, top: 0.075 }, START = -0.56, PULLEY = { x: 1.215, y: 0.142, r: 0.024 };
const STRING_Y = PULLEY.y + PULLEY.r;

export function build(stage) {
  const { mat } = stage, root = new THREE.Group();
  root.add(track(stage), pulley(stage));

  const cart = buildCart(stage); cart.position.set(START, TRACK.top, 0); root.add(cart);
  const gateStand = kit.retortStand(stage, 0.29, { base: [0.11, 0.09], rodAt: 0 }); gateStand.position.z = -0.125;
  const gate = kit.lightGate(stage), arm = mesh(cylinder(0.004, 0.09, 16).rotateX(Math.PI / 2), mat.steel, { at: [0, 0.24, -0.075] });
  gate.rotation.y = Math.PI / 2; gate.position.y = 0.205;
  const gateSet = group(gateStand, arm, gate); root.add(gateSet);
  const clock = kit.place(kit.timer(stage), 0.42, 0, 0.25, -0.16); root.add(clock);

  const string = mesh(cylinder(0.0011, 1, 8), mat.string, { receive: false }), hung = mesh(cylinder(0.0011, 1, 8), mat.string, { receive: false });
  string.rotation.z = Math.PI / 2; root.add(string, hung);
  const wrap = mesh(new THREE.TorusGeometry(PULLEY.r, 0.0011, 8, 24, Math.PI / 2), mat.string, { at: [PULLEY.x, PULLEY.y, 0], receive: false }); root.add(wrap);
  const weights = kit.hanger(stage); root.add(weights);
  stage.scene.add(root);

  let settings, result, t = 0, running = false, done = false;
  const nose = 0.088, low = () => STRING_Y - 0.09;   // the hanger starts just under the pulley

  function pose(travel) {
    const x = START + travel; cart.position.x = x; cart.roll(travel);
    const from = x + nose, to = PULLEY.x; string.scale.y = to - from; string.position.set((from + to) / 2, STRING_Y, 0);
    const y = low() - travel, end = PULLEY.x + PULLEY.r; hung.scale.y = PULLEY.y - y; hung.position.set(end, (PULLEY.y + y) / 2, 0); weights.position.set(end, y, 0);
    pulleyWheel.rotation.z = -travel / PULLEY.r;
    const flag = x + 0.0; gate.blocked(Math.abs(flag - gateSet.position.x) < 0.02);
  }
  const pulleyWheel = root.getObjectByName("wheel");

  stage.touch(cart, { part: "cart", press: () => api.onRun?.() });
  stage.touch(gateSet, {
    part: "gate",
    drag: () => { const point = stage.onPlane(new THREE.Vector3(0, 0, 1), new THREE.Vector3(0, 0.1, 0)); if (point) api.onChange?.("distance", point.x - START); }
  });
  stage.touch(weights, { part: "weights" }); stage.touch(clock, { part: "timer" });

  const update = (dt) => {
    if (!running) return;
    t += dt;
    const end = result.time, travel = 0.5 * result.acceleration * Math.min(t, end) ** 2;
    if (t >= end) { running = false; done = true; pose(settings.distance); clock.display.show(reading(end, 0.001).toFixed(3)); api.onLive?.(live(end)); api.onDone?.(); return; }
    clock.display.show(t.toFixed(3)); pose(travel); api.onLive?.(live(t));
  };
  const live = (time) => ({ t: time, speed: result.acceleration * time, travel: 0.5 * result.acceleration * time * time });
  stage.updates.add(update);

  const api = {
    view: { from: [0.06, 0.72, 2.3], at: [0.2, 0.26, 0], wide: 1.3, near: 0.5, far: 3 },
    trace: { x: "t", y: "speed" },
    set(next) {
      settings = next; result = newton(next);
      cart.load(Math.round((next.cart - 0.25) / 0.25)); cart.pad(next.friction); weights.load(next.hanging * 1000);
      gateSet.position.x = START + next.distance; api.reset();
    },
    run() { if (!result.moves) return { still: true }; api.reset(); running = true; return {}; },
    reset() { running = false; done = false; t = 0; pose(0); clock.display.show("0.000"); },
    get running() { return running; }, get done() { return done; },
    dispose() { stage.updates.delete(update); stage.scene.remove(root); kit.release(root); }
  };
  return api;
}

function track(stage) {
  const { mat } = stage, length = TRACK.right - TRACK.left, middle = (TRACK.left + TRACK.right) / 2;
  // The cross-section of the profile, pulled out to the full length.
  const outline = [[-0.045, 0], [-0.045, 0.012], [-0.04, 0.012], [-0.04, 0.018], [-0.03, 0.018], [-0.028, 0.0145], [0.028, 0.0145], [0.03, 0.018], [0.04, 0.018], [0.04, 0.012], [0.045, 0.012], [0.045, 0], [0.03, 0], [0.028, 0.004], [-0.028, 0.004], [-0.03, 0]];
  const shape = new THREE.Shape(outline.map(([x, y]) => new THREE.Vector2(x, y)));
  const profile = mesh(new THREE.ExtrudeGeometry(shape, { depth: length, bevelEnabled: false }).translate(0, 0, -length / 2).rotateY(Math.PI / 2), mat.track, { at: [middle, TRACK.top - 0.018, 0] });
  const tape = new THREE.Mesh(new THREE.PlaneGeometry(1.4, 0.0115), new THREE.MeshStandardMaterial({ map: scale(140, { pixelsPerCm: 29, height: 25, numbersEvery: 5 }), roughness: 0.5 })); tape.position.set(START + 0.7, TRACK.top - 0.0118, 0.0453);
  const feet = [TRACK.left + 0.12, TRACK.right - 0.16].map((x) => {
    const bridge = mesh(box(0.05, 0.012, 0.15, 0.003), mat.black, { at: [x, TRACK.top - 0.024, 0] });
    const screws = [-0.062, 0.062].map((z) => mesh(merge(cylinder(0.004, 0.05, 14).translate(0, 0.025, 0), turned([[0, 0], [0.013, 0], [0.013, 0.006], [0.004, 0.009], [0, 0.009]], 28), disc(0.009, 0.008).translate(0, 0.052, 0)), mat.darkSteel, { at: [x, 0.001, z] }));
    const spots = [-0.062, 0.062].map((z) => { const s = kit.contact(stage, 0.05, 0.05, 0.6); s.position.set(x, 0.0008, z); return s; });
    return group(bridge, ...screws, ...spots);
  });
  const stop = (x) => group(mesh(box(0.012, 0.03, 0.07, 0.003), mat.black, { at: [x, TRACK.top + 0.014, 0] }), mesh(disc(0.008, 0.006).rotateZ(Math.PI / 2), mat.rubber, { at: [x + (x < 0 ? 0.006 : -0.006), TRACK.top + 0.02, 0] }));
  const shade = kit.contact(stage, length * 1.04, 0.2, 0.42); shade.position.x = middle;
  const result = group(shade, profile, tape, ...feet, stop(TRACK.left + 0.02));
  stage.touch(result, { part: "track" });
  return result;
}

function pulley(stage) {
  const { mat } = stage, { x, y, r } = PULLEY;
  // The bar carries the pulley beyond the edge of the bench, so the masses can fall freely.
  const bar = mesh(box(0.31, 0.012, 0.02, 0.003), mat.aluminium, { at: [x - 0.165, TRACK.top - 0.008, 0] });
  const fork = mesh(merge(box(0.014, 0.085, 0.004, 0.001).translate(0, -0.028, 0.0085), box(0.014, 0.085, 0.004, 0.001).translate(0, -0.028, -0.0085), box(0.014, 0.008, 0.021, 0.001).translate(0, -0.068, 0)), mat.darkSteel, { at: [x, y, 0] });
  const rim = turned([[r - 0.004, -0.005], [r + 0.002, -0.005], [r + 0.0022, -0.004], [r, 0], [r + 0.0022, 0.004], [r + 0.002, 0.005], [r - 0.004, 0.005], [r - 0.004, -0.005]], 56).rotateX(Math.PI / 2);
  const spokes = Array.from({ length: 5 }, (_, i) => new THREE.BoxGeometry(0.0035, r - 0.005, 0.004).translate(0, (r - 0.005) / 2, 0).rotateZ(i * Math.PI * 2 / 5));
  const wheel = mesh(merge(rim, disc(0.005, 0.01).translate(0, -0.005, 0).rotateX(Math.PI / 2), ...spokes), mat.black, { at: [x, y, 0] }); wheel.name = "wheel";
  const axle = mesh(cylinder(0.002, 0.026, 12).rotateX(Math.PI / 2), mat.steel, { at: [x, y, 0] });
  const result = group(bar, fork, wheel, axle); stage.touch(result, { part: "pulley" });
  return result;
}

function buildCart(stage) {
  const { mat } = stage, wheelRadius = 0.0115, floor = 0.012;
  const lower = mesh(box(0.166, 0.014, 0.068, 0.005), mat.teal, { at: [0, floor + 0.007, 0] });
  const ends = mesh(merge(box(0.013, 0.02, 0.068, 0.004).translate(-0.0765, 0, 0), box(0.013, 0.02, 0.068, 0.004).translate(0.0765, 0, 0)), mat.teal, { at: [0, floor + 0.02, 0] });
  const sides = mesh(merge(box(0.15, 0.01, 0.005, 0.002).translate(0, 0, 0.0315), box(0.15, 0.01, 0.005, 0.002).translate(0, 0, -0.0315)), mat.teal, { at: [0, floor + 0.016, 0] });
  const wheels = [[-0.052, 1], [0.052, 1], [-0.052, -1], [0.052, -1]].map(([x, z]) => {
    const wheel = group(mesh(merge(disc(wheelRadius, 0.006).translate(0, -0.003, 0).rotateX(Math.PI / 2)), mat.rubber), mesh(merge(disc(0.0072, 0.0068).translate(0, -0.0034, 0).rotateX(Math.PI / 2)), mat.aluminium), mesh(new THREE.BoxGeometry(0.011, 0.002, 0.0074), mat.darkSteel));
    wheel.position.set(x, wheelRadius, z * 0.0355); return wheel;
  });
  const bumper = mesh(merge(cylinder(0.004, 0.012, 16).rotateZ(Math.PI / 2), disc(0.007, 0.003).rotateZ(-Math.PI / 2).translate(0.004, 0, 0)), mat.darkSteel, { at: [0.0845, floor + 0.016, 0] });
  const mast = mesh(merge(cylinder(0.0022, STRING_Y - TRACK.top - floor - 0.01, 12).translate(0, (STRING_Y - TRACK.top - floor - 0.01) / 2, 0), new THREE.TorusGeometry(0.004, 0.001, 8, 18).rotateY(0).translate(0, STRING_Y - TRACK.top - floor - 0.012, 0)), mat.steel, { at: [0.083, floor + 0.014, 0] });
  // The flag cuts the beam of the light gate.
  const flag = mesh(merge(box(0.03, 0.075, 0.0016, 0.0006), cylinder(0.0014, 0.08, 10).translate(-0.011, -0.07, 0), cylinder(0.0014, 0.08, 10).translate(0.011, -0.07, 0)), mat.black, { at: [0, floor + 0.108, 0] });
  const felt = mesh(box(0.12, 0.006, 0.05, 0.002), new THREE.MeshStandardMaterial({ color: 0x7a2c23, roughness: 1 }), { at: [0, 0.004, 0] });
  const bars = new THREE.Group(), barGeometry = box(0.128, 0.0135, 0.052, 0.0016);
  const cart = group(lower, ends, sides, ...wheels, bumper, mast, flag, felt, bars);
  cart.load = (count) => {
    bars.clear();
    for (let i = 0; i < count; i++) { const bar = mesh(barGeometry, mat.steel, { at: [0, floor + 0.0215 + i * 0.0142, 0] }); const mark = kit.label("250 g", 0.034, 0.0085, { ink: "#2a3134" }); mark.position.set(0, bar.position.y, 0.0263); bars.add(bar, mark); }
  };
  cart.pad = (friction) => { felt.visible = friction !== "none"; felt.scale.y = friction === "strong" ? 1.5 : 1; };
  cart.roll = (travel) => { for (const wheel of wheels) wheel.rotation.z = -travel / wheelRadius; };
  return cart;
}
