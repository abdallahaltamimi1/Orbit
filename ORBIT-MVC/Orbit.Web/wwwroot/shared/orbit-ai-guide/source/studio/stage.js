// The robot on a stage for photographs: export.mjs opens this in a browser without a window. The website never loads it.
import * as THREE from "three";
import { GLTFExporter } from "three/addons/exporters/GLTFExporter.js";
import { buildRobot } from "../robot.js";
import { dress, makeCamera, makeScene } from "../look.js";
import { makeActor } from "../motion.js";
import { OBJECT_NAMES, makeObject, objectMaterials } from "../objects.js";

const renderer = new THREE.WebGLRenderer({ antialias: true, alpha: true, preserveDrawingBuffer: true });
const { scene, studio } = await makeScene(renderer), robot = await buildRobot(), materials = dress(robot, studio), camera = makeCamera(), actor = makeActor(robot, materials);
scene.add(robot); document.body.append(renderer.domElement);

/** The picture with the look of the "present" value, which on the website is done by the style of the canvas. */
function picture(pose, type, quality) {
  renderer.render(scene, camera);
  if (pose.present > 0.999) return renderer.domElement.toDataURL(type, quality);
  const paper = document.createElement("canvas"), pen = paper.getContext("2d"); paper.width = renderer.domElement.width; paper.height = renderer.domElement.height;
  pen.globalAlpha = pose.present; pen.drawImage(renderer.domElement, 0, (1 - pose.present) * 0.03 * paper.height);
  return paper.toDataURL(type, quality);
}

window.stage = {
  size(width, height) { renderer.setPixelRatio(1); renderer.setSize(width, height, false); },
  still: (state, time, options, before = null) => picture(actor.freeze(state, time, options, before), "image/webp", 0.92),
  /** Only the head, for small round buttons. */
  face(pixels) {
    const near = new THREE.PerspectiveCamera(15.5, 1, 1, 20); near.position.set(0.55, 1.78, 4.6); near.lookAt(0, 1.665, 0);
    renderer.setSize(pixels, pixels, false); actor.freeze("success", 0.6); scene.getObjectByName("ground").visible = false;
    renderer.render(scene, near); scene.getObjectByName("ground").visible = true;
    return renderer.domElement.toDataURL("image/webp", 0.92);
  },
  objects: OBJECT_NAMES,
  /** One instrument alone, for buttons and for the time without 3D. */
  object(name, seconds, pixels) {
    const near = new THREE.PerspectiveCamera(15, 1, 1, 20), { group, update } = makeObject(name, objectMaterials(materials)); near.position.set(0.55, 1.35, 5); near.lookAt(0, 1, 0);
    group.position.set(0, 1, 0); scene.add(group); robot.visible = scene.getObjectByName("ground").visible = false; update(0); update(seconds);
    renderer.setSize(pixels, pixels, false); renderer.render(scene, near); robot.visible = scene.getObjectByName("ground").visible = true; scene.remove(group);
    return renderer.domElement.toDataURL("image/webp", 0.9);
  },
  begin: (state, options, before) => { actor.freeze(state, 0, options, before); return picture(actor.update(0), "image/png"); },
  next: (fps) => { let pose; for (let i = 0; i < 2; i++) pose = actor.update(1 / fps / 2); return picture(pose, "image/png"); },

  /** The whole robot with its skeleton and all animations as a glTF file for Blender, Unity or a video. */
  async model(seconds) {
    const names = Object.keys(robot.userData.bones), animations = [], fps = 30;
    for (const [state, length] of Object.entries(seconds)) {
      const count = Math.round(length * fps) + 1, times = Array.from({ length: count }, (_, i) => i / fps), turns = new Map(names.map((n) => [n, []])), places = { torso: [], bead: [] };
      actor.freeze(state, 0, state === "pointing" ? { target: { x: -1, y: 0 } } : {}, state === "enter" ? null : "idle");
      for (let i = 0; i < count; i++) {
        if (i) for (let k = 0; k < 2; k++) actor.update(1 / fps / 2);
        for (const n of names) turns.get(n).push(...robot.userData.bones[n].quaternion.toArray());
        for (const n in places) places[n].push(...robot.userData.bones[n].position.toArray());
      }
      const moved = names.filter((n) => { const v = turns.get(n); return v.some((x, i) => i > 3 && Math.abs(x - v[i % 4]) > 1e-4); });
      animations.push(new THREE.AnimationClip(state, length, [...moved.map((n) => new THREE.QuaternionKeyframeTrack(`${n}.quaternion`, times, turns.get(n))), ...Object.keys(places).map((n) => new THREE.VectorKeyframeTrack(`${n}.position`, times, places[n]))]));
    }
    actor.freeze("idle", 1);
    // Other programs do not know our display code: the calm eyes become a picture on the glass
    const paper = document.createElement("canvas"), pen = paper.getContext("2d"); paper.width = 1024; paper.height = 640; pen.fillStyle = "#000"; pen.fillRect(0, 0, 1024, 640);
    const px = (x) => (x / 0.7 + 0.5) * 1024, py = (y) => (0.5 - (y + 0.004) / 0.4375) * 640, wide = 0.037 / 0.7 * 1024, high = 0.06 / 0.4375 * 640;
    for (const x of [-0.128, 0.128]) { const light = pen.createLinearGradient(0, py(0.008) - high, 0, py(0.008) + high); light.addColorStop(0, "#cffff8"); light.addColorStop(1, "#66f0e2"); pen.fillStyle = light; pen.shadowColor = "#12b8a8"; pen.shadowBlur = 46; pen.beginPath(); pen.roundRect(px(x) - wide, py(0.008) - high, wide * 2, high * 2, wide); pen.fill(); }
    const display = new THREE.CanvasTexture(paper); display.colorSpace = THREE.SRGBColorSpace;
    const copy = robot.children.filter((n) => n.isSkinnedMesh), before = new Map(copy.map((m) => [m, m.material]));
    const uv = robot.getObjectByName("glass").geometry.attributes.uv; for (let i = 0; i < uv.count; i++) uv.setXY(i, uv.getX(i) / 0.7 + 0.5, 0.5 - (uv.getY(i) + 0.004) / 0.4375);
    display.flipY = false;
    for (const mesh of copy) {
      const m = before.get(mesh); mesh.material = new THREE.MeshStandardMaterial({ name: m.name, color: m.color, roughness: m.roughness, metalness: m.metalness, emissive: m.emissive, emissiveIntensity: Math.min(1, m.emissiveIntensity), vertexColors: true });
      if (mesh.name === "glass") { mesh.material.emissive.set("#fff"); mesh.material.emissiveMap = display; mesh.material.emissiveIntensity = 1; } else mesh.geometry.deleteAttribute("uv");
    }
    const file = new Uint8Array(await new GLTFExporter().parseAsync(robot, { binary: true, animations }));
    let text = ""; for (let i = 0; i < file.length; i += 32768) text += String.fromCharCode(...file.subarray(i, i + 32768));
    return btoa(text);
  }
};
