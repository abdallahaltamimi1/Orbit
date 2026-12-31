/* Reflection and refraction: a laser on a turning arm, a disc with angles, and a mirror or a half-round block in its middle. */
import * as THREE from "three";
import * as kit from "../kit.js";
import { drawing } from "../textures.js";
import { INDEX, light } from "../physics.js";

const { mesh, group, box, cylinder, disc, merge } = kit;
const RAD = Math.PI / 180, R = 0.2, TOP = 0.03, BEAM = TOP + 0.0125, BLOCK = 0.062, OUT = 0.285;
const TINTS = { water: 0xbfe6f2, acrylic: 0xe9f7ff, glass: 0xc9efdf, flint: 0xf3e6c4 };

export function build(stage) {
  const { mat } = stage, root = new THREE.Group();
  const table = group(kit.contact(stage, 0.56, 0.56, 0.6), mesh(disc(0.055, 0.016), mat.castIron, { at: [0, 0.001, 0] }), mesh(cylinder(0.022, 0.012, 30), mat.darkSteel, { at: [0, 0.02, 0] }), mesh(disc(R + 0.006, 0.006, 0.001, 96), mat.darkSteel, { at: [0, TOP - 0.0062, 0] }));
  const dial = new THREE.Mesh(new THREE.CircleGeometry(R, 120), new THREE.MeshStandardMaterial({ map: degrees(), roughness: 0.75 })); dial.rotation.x = -Math.PI / 2; dial.position.y = TOP; dial.receiveShadow = true;

  // The surface that the light meets lies on the line 90°–90°; the light comes from the left (-x).
  const mirror = group(mesh(box(0.004, 0.034, 0.12, 0.0008), new THREE.MeshStandardMaterial({ color: 0xf5f8f9, metalness: 1, roughness: 0.02 }), { at: [0.002, TOP + 0.0175, 0] }), mesh(box(0.012, 0.036, 0.122, 0.002), mat.black, { at: [0.0102, TOP + 0.0182, 0] }), mesh(box(0.03, 0.008, 0.05, 0.002), mat.black, { at: [0.024, TOP + 0.0042, 0] }));
  const half = new THREE.Shape().absarc(0, 0, BLOCK, -Math.PI / 2, Math.PI / 2), solid = new THREE.ExtrudeGeometry(half, { depth: 0.024, bevelEnabled: true, bevelSize: 0.0006, bevelThickness: 0.0006, bevelSegments: 2, curveSegments: 72 }).rotateX(-Math.PI / 2);
  const glass = new THREE.MeshPhysicalMaterial({ color: 0xffffff, roughness: 0.02, transparent: true, opacity: 0.3, envMapIntensity: 2.2, clearcoat: 1, depthWrite: false, side: THREE.DoubleSide, emissive: 0xff2412, emissiveIntensity: 0.02 });
  const block = mesh(solid, glass, { at: [0, TOP + 0.0008, 0] }); block.renderOrder = 4;
  const edges = new THREE.LineSegments(new THREE.EdgesGeometry(solid, 30), new THREE.LineBasicMaterial({ color: 0xdff6ff, transparent: true, opacity: 0.55 })); edges.position.copy(block.position);

  const arm = new THREE.Group(), laser = laserBox(stage); laser.position.x = -OUT; arm.add(laser, mesh(box(OUT - 0.03, 0.004, 0.02, 0.001), mat.aluminium, { at: [-OUT / 2 - 0.01, 0.0135, 0] }));
  const beams = { in: beam(), inner: beam(), back: beam(), backOut: beam(), through: beam(), exit: beam() };
  const spot = new THREE.Sprite(new THREE.SpriteMaterial({ map: stage.glowMap, color: 0xff3a22, blending: THREE.AdditiveBlending, transparent: true, depthWrite: false })); spot.scale.setScalar(0.035); spot.position.set(0, BEAM, 0);
  const screens = ["back", "through"].map(() => { const s = new THREE.Sprite(spot.material.clone()); s.scale.setScalar(0.03); return s; });
  root.add(table, dial, mirror, block, edges, arm, spot, ...screens, ...Object.values(beams)); root.position.set(0.02, 0, 0.04); stage.scene.add(root);
  stage.book.position.set(-0.8, 0, -0.08);

  let settings;
  const point = (degreesFromNormal, side, r) => new THREE.Vector3(side * Math.cos(degreesFromNormal * RAD) * r, BEAM, Math.sin(degreesFromNormal * RAD) * r);
  stage.touch(arm, { part: "laser", drag: () => { const p = stage.onPlane(new THREE.Vector3(0, 1, 0), new THREE.Vector3(0, BEAM, 0)); if (p) api.onChange?.("angle", Math.atan2(Math.abs(p.z - 0.04), Math.max(0.001, -(p.x - 0.02))) / RAD); } });
  stage.touch(mirror, { part: "mirror" }); stage.touch(block, { part: "block" }); stage.touch(dial, { part: "dial" });

  const api = {
    view: { from: [0.1, 0.72, 0.62], at: [-0.01, 0.0, 0.035], wide: 0.95, near: 0.25, far: 1.8 }, light: "dim", still: true,
    set(next) {
      settings = next; const { angle, setup } = next, result = light(next), mirrored = setup === "mirror";
      mirror.visible = mirrored; block.visible = edges.visible = !mirrored;
      // "into": the flat side faces the laser. "out": the light enters through the round side and leaves through the flat one.
      block.rotation.y = edges.rotation.y = setup === "out" ? Math.PI : 0;
      if (!mirrored) glass.color.set(TINTS[next.material]);
      arm.rotation.y = angle * RAD;
      const zero = new THREE.Vector3(0, BEAM, 0), source = point(angle, -1, OUT - 0.045), backEnd = point(-result.reflected, -1, R + 0.06), inside = setup === "out";
      for (const b of Object.values(beams)) b.visible = false;
      const crossing = point(angle, -1, BLOCK);
      if (inside) { beams.in.line(source, crossing, 1); beams.inner.line(crossing, zero, 0.8); } else beams.in.line(source, zero, 1);
      const back = result.share; if (angle > 0.5 || !mirrored) { if (inside) { const wall = point(-result.reflected, -1, BLOCK); beams.back.line(zero, wall, back * 0.8); beams.backOut.line(wall, backEnd, back); } else beams.back.line(zero, backEnd, back); }
      screens[0].position.copy(backEnd); screens[0].material.opacity = shine(back); screens[1].visible = result.refracted !== null;
      if (result.refracted !== null) {
        // The light keeps its direction across the disc: it came from the front, so it goes on towards the back.
        const end = point(-result.refracted, 1, R + 0.06);
        if (setup === "into") { const wall = point(-result.refracted, 1, BLOCK); beams.through.line(zero, wall, (1 - back) * 0.85); beams.exit.line(wall, end, 1 - back); } else beams.through.line(zero, end, 1 - back);
        screens[1].position.copy(end); screens[1].material.opacity = shine(1 - back);
      }
      api.onLive?.({ angle, reflected: result.reflected, refracted: result.refracted });
    },
    run() { return {}; }, reset() {}, running: false,
    dispose() { stage.scene.remove(root); kit.release(root); }
  };
  return api;
}

/** The eye sees faint light far better than a linear scale: a beam of 4 % must still be visible. */
const shine = (share) => Math.min(1, 0.1 + 0.9 * Math.sqrt(share));

/** A thin bright core in a wide faint glow, as a laser looks in slightly dusty air. */
function beam() {
  const make = (r, colour, opacity) => { const m = new THREE.Mesh(new THREE.CylinderGeometry(r, r, 1, 10, 1, true), new THREE.MeshBasicMaterial({ color: colour, transparent: true, opacity, blending: THREE.AdditiveBlending, depthWrite: false, toneMapped: false })); m.renderOrder = 5; m.userData.full = opacity; return m; };
  const result = group(make(0.0008, 0xffb8a4, 1), make(0.0019, 0xff2a14, 0.55), make(0.005, 0xff1c08, 0.09));
  result.line = (from, to, share) => {
    result.visible = share > 0; const along = to.clone().sub(from);
    result.position.copy(from).addScaledVector(along, 0.5); result.scale.set(1, along.length(), 1); result.quaternion.setFromUnitVectors(new THREE.Vector3(0, 1, 0), along.normalize());
    for (const part of result.children) part.material.opacity = part.userData.full * shine(share);
  };
  return result;
}

function laserBox(stage) {
  const { mat } = stage, body = mesh(box(0.082, 0.032, 0.04, 0.004), mat.black, { at: [-0.012, 0.0295, 0] }), nose = mesh(cylinder(0.007, 0.012, 30).rotateZ(Math.PI / 2), mat.brass, { at: [0.033, BEAM, 0] });
  const hole = mesh(cylinder(0.0025, 0.0005, 18).rotateZ(Math.PI / 2), new THREE.MeshBasicMaterial({ color: 0xff5a40 }), { at: [0.0393, BEAM, 0], cast: false });
  const button = mesh(disc(0.006, 0.003), mat.red, { at: [-0.032, 0.0455, 0], cast: false }), text = kit.label("LASER  635 nm  < 1 mW", 0.046, 0.011, { ink: "#1a1a10", back: "#f2cf2a" }); text.rotation.x = -Math.PI / 2; text.position.set(0.002, 0.0458, 0);
  const foot = mesh(box(0.075, 0.0125, 0.036, 0.003), mat.castIron, { at: [-0.012, 0.0072, 0] });
  return group(kit.contact(stage, 0.12, 0.08, 0.6), foot, body, nose, hole, button, text);
}

const degrees = () => drawing(2048, 2048, (ctx) => {
  ctx.fillStyle = "#eceade"; ctx.fillRect(0, 0, 2048, 2048); ctx.translate(1024, 1024); ctx.strokeStyle = ctx.fillStyle = "#17282f"; ctx.textAlign = "center"; ctx.textBaseline = "middle"; ctx.font = "600 46px Inter, Arial";
  for (let d = 0; d < 360; d++) {
    const a = d * RAD, big = d % 10 === 0, half = d % 5 === 0, from = 1012, to = from - (big ? 74 : half ? 52 : 32); ctx.lineWidth = big ? 4 : 2;
    ctx.beginPath(); ctx.moveTo(Math.cos(a) * from, Math.sin(a) * from); ctx.lineTo(Math.cos(a) * to, Math.sin(a) * to); ctx.stroke();
    // Every angle is counted from the normal, which is the horizontal line.
    if (big) { const value = Math.min(d % 180, 180 - d % 180); ctx.save(); ctx.translate(Math.cos(a) * 890, Math.sin(a) * 890); ctx.fillText(String(value), 0, 0); ctx.restore(); }
  }
  ctx.lineWidth = 3; ctx.setLineDash([22, 16]); ctx.beginPath(); ctx.moveTo(-820, 0); ctx.lineTo(820, 0); ctx.stroke(); ctx.setLineDash([]); ctx.beginPath(); ctx.moveTo(0, -820); ctx.lineTo(0, 820); ctx.stroke();
  ctx.lineWidth = 2; ctx.beginPath(); ctx.arc(0, 0, 820, 0, 7); ctx.stroke();
}, { sharp: 16 });
export { INDEX };
