/* Free fall: an electromagnet lets a ball go, a contact plate stops the timer. */
import * as THREE from "three";
import * as kit from "../kit.js";
import { scale } from "../textures.js";
import { BALLS, fallAt, freefall, reading } from "../physics.js";

const { mesh, group, box, cylinder, disc, turned, merge } = kit;
const PLATE = 0.034, HEIGHT = 1.62;

export function build(stage) {
  const { mat } = stage, root = new THREE.Group(), stand = kit.retortStand(stage, HEIGHT, { base: [0.26, 0.2], rodAt: -0.07 });
  // The rule stands beside the rod; its zero is the surface of the plate.
  const rule = mesh(box(0.032, 1.52, 0.006, 0.001), mat.oak, { at: [-0.118, PLATE + 0.75, -0.004] });
  const face = new THREE.Mesh(new THREE.PlaneGeometry(1.5, 0.03), new THREE.MeshStandardMaterial({ map: scale(150, { pixelsPerCm: 27, height: 54, numbersEvery: 10 }), roughness: 0.6 }));
  face.rotation.z = Math.PI / 2; face.position.set(-0.118, PLATE + 0.75, -0.0005);
  const holders = [0.25, 1.35].map((y) => mesh(box(0.07, 0.012, 0.012, 0.002), mat.black, { at: [-0.095, y, -0.01] }));

  const plate = group(mesh(box(0.13, 0.014, 0.12, 0.004), mat.black, { at: [0.03, 0.026, 0] }), mesh(disc(0.05, 0.0035), mat.steel, { at: [0.03, PLATE - 0.0035, 0] }), mesh(disc(0.034, 0.0006), mat.rubber, { at: [0.03, PLATE - 0.0002, 0] }));

  const magnet = new THREE.Group();
  const clamp = kit.boss(stage); clamp.position.set(-0.07, 0, 0);
  const arm = mesh(cylinder(0.0045, 0.1, 18).rotateZ(Math.PI / 2), mat.steel, { at: [-0.02, 0, 0] });
  const coil = mesh(turned([[0, 0.052], [0.017, 0.052], [0.0185, 0.0505], [0.0185, 0.045], [0.0165, 0.044], [0.0165, 0.014], [0.0185, 0.013], [0.0185, 0.0075], [0.017, 0.006], [0.0085, 0.006], [0.0085, 0], [0, 0]], 48), mat.black, { at: [0.03, 0, 0] });
  const winding = mesh(cylinder(0.0172, 0.029, 48), mat.copper, { at: [0.03, 0.029, 0] }), core = mesh(cylinder(0.0075, 0.004, 28), mat.steel, { at: [0.03, 0.001, 0] });
  arm.position.y = 0.028; clamp.position.y = 0.028;
  magnet.add(clamp, arm, coil, winding, core);

  const ballMaterials = { steel: mat.steel, wood: mat.oak, pingpong: new THREE.MeshPhysicalMaterial({ color: 0xf4f1e8, roughness: 0.38, sheen: 0.4 }) };
  const ball = new THREE.Mesh(new THREE.SphereGeometry(1, 48, 32), mat.steel); ball.castShadow = true;
  const clock = kit.place(kit.timer(stage), 0.31, 0, 0.12, -0.24);
  const wires = [kit.cable([[0.045, 0.026, 0.06], [0.09, 0.004, 0.09], [0.17, 0.004, 0.03], [0.26, 0.02, 0.03]], mat.red, 0.0016)];
  let upper = null;
  root.add(stand, rule, face, ...holders, plate, magnet, ball, clock, ...wires);
  root.position.set(0, 0, -0.06); stage.scene.add(root);
  stage.book.position.set(-0.5, 0, 0.16);

  let settings, result, t = 0, phase = "ready", bounce = 0;
  const radius = () => BALLS[settings.ball].radius;
  const at = (above) => { ball.position.set(0.03, PLATE + radius() + above, 0); };

  function wire() {
    if (upper) { root.remove(upper); upper.geometry.dispose(); }
    const y = magnet.position.y + 0.05;
    upper = kit.cable([[0.03, y, 0], [0.05, y + 0.03, -0.02], [0.02, y - 0.12, -0.05], [-0.055, y * 0.5, -0.03], [-0.04, 0.05, -0.06], [0.12, 0.004, -0.06], [0.27, 0.02, 0.01]], mat.black, 0.0016); root.add(upper);
  }
  const live = (time, height) => ({ t: time, height, speed: fallAt(settings.ball, time).speed });

  stage.touch(magnet, { part: "magnet", drag: () => { const p = stage.onPlane(new THREE.Vector3(0, 0, 1), new THREE.Vector3(0, 0, -0.06)); if (p) api.onChange?.("height", p.y - PLATE - 2 * radius()); } });
  stage.touch(ball, { part: "ball", press: () => api.onRun?.() });
  stage.touch(clock, { part: "timer" }); stage.touch(plate, { part: "plate" }); stage.touch(rule, { part: "rule" });

  const update = (dt) => {
    if (phase === "falling") {
      t += dt;
      if (t >= result.time) {
        phase = "bounce"; bounce = result.speed * (settings.ball === "pingpong" ? 0.7 : 0.32); t = 0; at(0);
        clock.display.show(reading(result.time, 0.0001).toFixed(4)); api.onLive?.(live(result.time, 0)); api.onDone?.();
      } else { const { fallen } = fallAt(settings.ball, t); at(settings.height - fallen); clock.display.show(t.toFixed(4)); api.onLive?.(live(t, settings.height - fallen)); }
    } else if (phase === "bounce") {
      t += dt; const y = bounce * t - 4.905 * t * t;
      if (y > 0) at(y); else { bounce *= 0.45; t = 0; at(0); if (bounce < 0.08) phase = "done"; }
    }
  };
  stage.updates.add(update);

  const api = {
    view: { from: [0.62, 1.02, 3.0], at: [0.1, 0.78, 0], wide: 0.62, near: 0.5, far: 4 },
    trace: { x: "t", y: "height" },
    set(next) {
      settings = next; result = freefall(next);
      ball.material = ballMaterials[next.ball]; ball.scale.setScalar(radius());
      magnet.position.y = PLATE + 2 * radius() + next.height; wire(); api.reset();
    },
    run() { api.reset(); phase = "falling"; return {}; },
    reset() { phase = "ready"; t = 0; at(settings.height); clock.display.show("0.0000"); },
    get running() { return phase === "falling"; },
    dispose() { stage.updates.delete(update); stage.scene.remove(root); kit.release(root); }
  };
  return api;
}
