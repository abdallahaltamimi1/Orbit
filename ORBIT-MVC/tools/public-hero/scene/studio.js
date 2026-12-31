// Photographs one device in a small light studio. The result has a transparent background and keeps the soft shadow under the
// device, so the homepage can place and move each device on its own.
import * as THREE from "three";
import { device } from "./devices.js";

const PASSES = 120;      // pictures in one average: smooth edges and soft shadows
const FOV = 17;
const LIFT = 0.19;       // the camera looks down on the devices by this angle (radians)

const renderer = new THREE.WebGLRenderer({ antialias: false, alpha: true, premultipliedAlpha: true });
renderer.shadowMap.enabled = true;
renderer.shadowMap.type = THREE.PCFShadowMap;
renderer.toneMapping = THREE.NoToneMapping;
renderer.setClearColor(0, 0);
const reflectionMaker = new THREE.PMREMGenerator(renderer);

/** The room as soft light panels. It is only seen as the reflection in metal and glass. */
function room(mirror) {
  const scene = new THREE.Scene();
  const panel = (color, strength, width, height, position) => {
    const mesh = new THREE.Mesh(new THREE.PlaneGeometry(width, height), new THREE.MeshBasicMaterial({ color: new THREE.Color(color).multiplyScalar(strength), side: THREE.DoubleSide }));
    mesh.position.set(...position);
    mesh.lookAt(0, 0, 0);
    scene.add(mesh);
  };
  scene.background = new THREE.Color(0xdfeeee).multiplyScalar(0.55);
  panel(0xffffff, 6, 50, 70, [-80 * mirror, 45, 30]);      // the window
  panel(0xeefbfa, 2.2, 60, 50, [75 * mirror, 30, 45]);
  panel(0xffffff, 1.4, 180, 160, [0, 95, 0.01]);           // the ceiling
  panel(0x0a5661, 0.8, 200, 50, [0, 6, -95]);
  panel(0xe6f4f3, 0.9, 240, 240, [0, -20, 0.01]);          // the floor
  return scene;
}

/** A seeded random number source: the same input always gives the same picture. */
function randomNumbers(seed) {
  return () => ((seed = (seed * 16807) % 2147483647) - 1) / 2147483646;
}

function lights(scene, target, reach, mirror, random) {
  const make = (color, intensity) => {
    const light = new THREE.DirectionalLight(color, intensity);
    light.castShadow = true;
    light.shadow.mapSize.set(2048, 2048);
    Object.assign(light.shadow.camera, { left: -reach, bottom: -reach, right: reach, top: reach, near: 1, far: 400 });
    light.shadow.bias = -0.0004;
    light.shadow.normalBias = 0.03;
    light.target.position.copy(target);
    scene.add(light, light.target);
    return light;
  };
  const key = make(0xfff4e6, 1.5), fill = make(0xdff6f5, 0.9);
  return function move() {
    const key2 = new THREE.Vector3(-0.55 * mirror, 1.1, 0.55).normalize();
    key2.add(new THREE.Vector3(random() - 0.5, random() - 0.5, random() - 0.5).multiplyScalar(0.35)).normalize();
    key.position.copy(target).addScaledVector(key2, 140);
    // The second light comes from anywhere above, which softens every shadow.
    const tilt = Math.acos(Math.sqrt(1 - random() * 0.7)), around = random() * 6.283;
    fill.position.copy(target).addScaledVector(new THREE.Vector3(Math.sin(tilt) * Math.cos(around), Math.cos(tilt), Math.sin(tilt) * Math.sin(around)), 140);
  };
}

/** Averages the pictures and returns ordinary colours with transparency. */
async function average(scene, camera, move, width, height, random) {
  const exact = () => new THREE.WebGLRenderTarget(width, height, { type: THREE.FloatType });
  const single = new THREE.WebGLRenderTarget(width, height, { type: THREE.HalfFloatType });
  let sum = exact(), next = exact();
  const mixer = new THREE.ShaderMaterial({
    uniforms: { sofar: { value: null }, latest: { value: null }, share: { value: 0 } },
    vertexShader: "varying vec2 place; void main() { place = uv; gl_Position = vec4(position.xy, 0., 1.); }",
    fragmentShader: "varying vec2 place; uniform sampler2D sofar, latest; uniform float share; void main() { gl_FragColor = mix(texture2D(sofar, place), min(texture2D(latest, place), vec4(4.)), share); }",
    depthTest: false, depthWrite: false, blending: THREE.NoBlending
  });
  const flat = new THREE.Scene(), flatCamera = new THREE.OrthographicCamera(-1, 1, 1, -1, 0, 1);
  flat.add(new THREE.Mesh(new THREE.PlaneGeometry(2, 2), mixer));
  for (let i = 0; i < PASSES; i++) {
    move();
    camera.setViewOffset(width, height, random() - 0.5, random() - 0.5, width, height);   // less than a pixel: smooth edges
    renderer.setRenderTarget(single);
    renderer.clear();
    renderer.render(scene, camera);
    mixer.uniforms.sofar.value = sum.texture;
    mixer.uniforms.latest.value = single.texture;
    mixer.uniforms.share.value = 1 / (i + 1);
    renderer.setRenderTarget(next);
    renderer.render(flat, flatCamera);
    [sum, next] = [next, sum];
    if (i % 8 === 7) await new Promise((resume) => setTimeout(resume, 4));   // lets the graphics card breathe
  }
  if (renderer.getContext().isContextLost()) throw new Error("The graphics card stopped the rendering.");
  const pixels = new Float32Array(width * height * 4);
  renderer.readRenderTargetPixels(sum, 0, 0, width, height, pixels);
  return pixels;
}

const toScreenColour = (value) => (value <= 0.0031308 ? value * 12.92 : 1.055 * Math.pow(Math.min(value, 1), 1 / 2.4) - 0.055);

/** How much of a shadow pixel stays: all of it next to the device, nothing farther away, so no edge of the floor is ever seen. */
function shadowFade(x, y, solid, reach) {
  const dx = Math.max(solid.left - x, 0, x - solid.right), dy = Math.max(solid.top - y, 0, y - solid.bottom);
  const near = Math.max(0, 1 - Math.hypot(dx, dy * 1.6) / reach);
  return near * near * (3 - 2 * near);
}

/** Puts the pixels on a canvas, fades the far shadow and cuts the empty edges away. */
function trimmed(pixels, width, height) {
  const at = (x, y) => ((height - 1 - y) * width + x) * 4;   // the graphics card gives the lowest row first
  const solid = { left: width, right: 0, top: height, bottom: 0 };
  for (let y = 0; y < height; y++) {
    for (let x = 0; x < width; x++) {
      if (pixels[at(x, y) + 3] < 0.6) continue;
      solid.left = Math.min(solid.left, x); solid.right = Math.max(solid.right, x); solid.top = Math.min(solid.top, y); solid.bottom = Math.max(solid.bottom, y);
    }
  }
  const image = new ImageData(width, height), reach = (solid.right - solid.left) * 0.16;
  let left = width, right = 0, top = height, bottom = 0;
  for (let y = 0; y < height; y++) {
    for (let x = 0; x < width; x++) {
      const from = at(x, y), to = (y * width + x) * 4, drawn = Math.min(pixels[from + 3], 1);
      const alpha = drawn < 0.4 ? drawn * shadowFade(x, y, solid, reach) : drawn;
      if (alpha < 0.008) continue;
      for (let channel = 0; channel < 3; channel++) image.data[to + channel] = Math.round(toScreenColour(pixels[from + channel] / drawn) * 255);
      image.data[to + 3] = Math.round(alpha * 255);
      left = Math.min(left, x); right = Math.max(right, x); top = Math.min(top, y); bottom = Math.max(bottom, y);
    }
  }
  const canvas = document.createElement("canvas");
  canvas.width = right - left + 1;
  canvas.height = bottom - top + 1;
  canvas.getContext("2d").putImageData(image, -left, -top);
  return canvas;
}

/** options: { name, screens: [addresses], mirror: 1 (left to right) or -1 (right to left), width: wanted picture width } */
window.photograph = async (options) => {
  const scene = new THREE.Scene(), random = randomNumbers(11);
  const reflections = reflectionMaker.fromScene(room(options.mirror), 0.03).texture;
  const object = await device(options.name, options.screens, reflections, options.mirror);
  scene.add(object);

  const box = new THREE.Box3().setFromObject(object), size = box.getSize(new THREE.Vector3()), centre = box.getCenter(new THREE.Vector3());
  const radius = size.length() / 2;
  const floor = new THREE.Mesh(new THREE.PlaneGeometry(radius * 8, radius * 8), new THREE.ShadowMaterial({ opacity: 0.2, color: 0x062f3b }));
  floor.rotation.x = -Math.PI / 2;
  floor.receiveShadow = true;
  scene.add(floor);

  const width = Math.round(options.width * 1.35), height = Math.round(width * Math.max(0.8, size.y / size.x * 1.25));
  const camera = new THREE.PerspectiveCamera(FOV, width / height, 1, 2000);
  const half = Math.tan(THREE.MathUtils.degToRad(FOV / 2));
  const distance = Math.max(size.x * 0.66 / (half * width / height), size.y * 0.8 / half) + size.z / 2;
  camera.position.set(0, Math.sin(LIFT) * distance, Math.cos(LIFT) * distance).add(centre);
  camera.lookAt(centre);
  renderer.setSize(width, height, false);

  const move = lights(scene, centre, radius * 1.8, options.mirror, random);
  const canvas = trimmed(await average(scene, camera, move, width, height, random), width, height);
  return { width: canvas.width, height: canvas.height, data: canvas.toDataURL("image/webp", 0.9).split(",")[1] };
};
