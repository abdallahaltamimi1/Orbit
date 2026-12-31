/* Simple pendulum: a ball on a string, a protractor, and a light gate that counts the swings. A stopwatch lets the student time them by hand. */
import * as THREE from "three";
import * as kit from "../kit.js";
import { drawing } from "../textures.js";
import { pendulum, pendulumStep, reading } from "../physics.js";

const { mesh, group, box, cylinder, disc, merge } = kit;
const PIVOT = 1.36, RAD = Math.PI / 180, BOB = 0.019, X = 0.05;

export function build(stage) {
  const { mat } = stage, root = new THREE.Group();
  const stand = kit.retortStand(stage, PIVOT + 0.1, { base: [0.34, 0.24], rodAt: 0 }); stand.position.set(X, 0, -0.17);
  const clamp = kit.boss(stage); clamp.position.set(X, PIVOT + 0.012, -0.17);
  const arm = mesh(cylinder(0.005, 0.18, 18).rotateX(Math.PI / 2), mat.steel, { at: [X, PIVOT + 0.012, -0.085] });
  // Two small plates hold the string, so the point it swings about is exact.
  const grip = mesh(merge(box(0.018, 0.022, 0.006, 0.001).translate(0, 0.011, 0.0035), box(0.018, 0.022, 0.006, 0.001).translate(0, 0.011, -0.0035), cylinder(0.0035, 0.02, 14).rotateX(Math.PI / 2).translate(0, 0.012, 0)), mat.darkSteel, { at: [X, PIVOT, 0] });

  const dial = new THREE.Mesh(new THREE.CircleGeometry(0.17, 72, Math.PI, Math.PI), new THREE.MeshStandardMaterial({ map: protractor(), roughness: 0.35, side: THREE.DoubleSide, transparent: true, opacity: 0.94 }));
  dial.position.set(X, PIVOT, -0.02); dial.receiveShadow = true;

  const swing = new THREE.Group(); swing.position.set(X, PIVOT, 0);
  const string = mesh(cylinder(0.0009, 1, 8), mat.string, { receive: false });
  const bobs = { wood: mat.oak, brass: mat.brass, steel: mat.steel };
  const bob = mesh(new THREE.SphereGeometry(BOB, 48, 32), mat.brass), hook = mesh(cylinder(0.0028, 0.007, 14), mat.darkSteel);
  swing.add(string, bob, hook);

  const gateStand = kit.retortStand(stage, 1.2, { base: [0.12, 0.09], rodAt: 0 }); gateStand.position.set(X + 0.14, 0, -0.15); gateStand.visible = false;
  const gate = kit.lightGate(stage); gate.rotation.set(Math.PI / 2, 0, 0); const gateArm = mesh(cylinder(0.004, 0.12, 14).rotateX(Math.PI / 2), mat.steel);
  const clock = kit.place(kit.timer(stage), 0.44, 0, 0.17, -0.3), watch = stopwatch(stage); watch.position.set(-0.3, 0, 0.23); watch.rotation.y = 0.3;
  root.add(stand, clamp, arm, grip, dial, swing, gate, gateArm, clock, watch); stage.scene.add(root);
  stage.book.position.set(-0.78, 0, 0.14);

  let settings, result, state = { theta: 0, omega: 0 }, t = 0, phase = "ready", handTime = null, handRunning = false, count = 0;

  function pose() {
    swing.rotation.z = state.theta;
    gate.blocked(Math.abs(state.theta) * settings.length < BOB);
  }
  const live = () => ({ t, angle: state.theta / RAD, swings: count });

  stage.touch(bob, {
    part: "bob",
    drag: () => { const p = stage.onPlane(new THREE.Vector3(0, 0, 1), new THREE.Vector3(0, 0, 0)); if (p) api.onChange?.("angle", Math.abs(Math.atan2(p.x - X, PIVOT - p.y)) / RAD); },
    press: () => api.onRun?.()
  });
  stage.touch(watch, { part: "stopwatch", press: () => api.pressWatch() });
  stage.touch(clock, { part: "timer" }); stage.touch(dial, { part: "protractor" }); stage.touch(gate, { part: "gate" });

  const update = (dt) => {
    if (handRunning) { handTime += dt; watch.display.show(handTime.toFixed(2)); }
    if (phase === "ready") return;
    for (let left = dt; left > 1e-9; left -= 1 / 480) state = pendulumStep(state, settings.length, Math.min(left, 1 / 480));
    t += dt; pose();
    if (phase !== "swinging") return;
    count = Math.min(settings.swings, Math.floor(t / result.period));
    if (t >= result.time) { phase = "counted"; count = settings.swings; clock.display.show(reading(result.time, 0.001).toFixed(3)); api.onLive?.(live()); api.onDone?.(); return; }
    clock.display.show(t.toFixed(3)); api.onLive?.(live());
  };
  stage.updates.add(update);

  const api = {
    view: { from: [0.55, 1.0, 2.9], at: [0.06, 0.72, 0], wide: 0.7, near: 0.5, far: 4 },
    trace: { x: "t", y: "angle" }, hasWatch: true,
    set(next) {
      settings = next; result = pendulum(next);
      const length = next.length; string.scale.y = length - BOB; string.position.y = -(length - BOB) / 2; bob.position.y = -length; hook.position.y = -length + BOB + 0.002; bob.material = bobs[next.bob];
      gate.position.set(X, PIVOT - length, -0.012); gateArm.position.set(X, PIVOT - length, -0.105);
      api.reset();
    },
    run() { api.reset(); phase = "swinging"; return {}; },
    reset() { phase = "ready"; t = 0; count = 0; state = { theta: settings.angle * RAD, omega: 0 }; clock.display.show("0.000"); pose(); },
    /** The hand stopwatch: start, stop, and back to zero. What it shows is the student's own measurement. */
    pressWatch() {
      if (handRunning) handRunning = false; else if (handTime) { handTime = null; watch.display.show("0.00"); } else { handTime = 0; handRunning = true; }
      api.onWatch?.({ running: handRunning, time: handTime === null ? null : reading(handTime, 0.01) });
    },
    get running() { return phase === "swinging"; },
    dispose() { stage.updates.delete(update); stage.scene.remove(root); kit.release(root); }
  };
  watch.display.show("0.00");
  return api;
}

function stopwatch(stage) {
  const { mat } = stage, body = mesh(disc(0.034, 0.016, 0.004), mat.teal, { at: [0, 0.001, 0] }), rim = mesh(disc(0.029, 0.0012), mat.black, { at: [0, 0.0168, 0], cast: false });
  const { face, display } = kit.screen({ digits: 5, lcd: true }, 0.044, 0.018); face.rotation.x = -Math.PI / 2; face.position.set(0, 0.0184, 0.002);
  const buttons = mesh(merge(cylinder(0.005, 0.009, 18).rotateX(Math.PI / 2).translate(0, 0.009, -0.037), cylinder(0.0035, 0.007, 16).rotateX(Math.PI / 2).rotateY(0.7).translate(-0.024, 0.009, -0.0275), cylinder(0.0035, 0.007, 16).rotateX(Math.PI / 2).rotateY(-0.7).translate(0.024, 0.009, -0.0275)), mat.aluminium);
  const result = group(kit.contact(stage, 0.1, 0.1, 0.6), body, rim, face, buttons); result.scale.setScalar(1.35); result.display = display;
  return result;
}

const protractor = () => drawing(1024, 1024, (ctx) => {
  const c = 512, r = 505; ctx.fillStyle = "#f2efe4"; ctx.fillRect(0, 0, 1024, 1024); ctx.translate(c, c); ctx.strokeStyle = ctx.fillStyle = "#1a2c33"; ctx.textAlign = "center"; ctx.textBaseline = "middle"; ctx.font = "600 34px Inter, Arial";
  for (let d = -90; d <= 90; d++) {
    const big = d % 10 === 0, half = d % 5 === 0, a = d * RAD; ctx.lineWidth = big ? 3.4 : 1.6;
    ctx.beginPath(); ctx.moveTo(Math.sin(a) * r, Math.cos(a) * r); ctx.lineTo(Math.sin(a) * (r - (big ? 46 : half ? 32 : 20)), Math.cos(a) * (r - (big ? 46 : half ? 32 : 20))); ctx.stroke();
    if (big && Math.abs(d) < 90) ctx.fillText(String(Math.abs(d)), Math.sin(a) * (r - 74), Math.cos(a) * (r - 74));
  }
  ctx.lineWidth = 2; ctx.beginPath(); ctx.moveTo(0, 0); ctx.lineTo(0, r - 110); ctx.stroke();
}, { sharp: 16 });
