// Lights the laptop like the classroom around it and renders it. Every pass is the average of many slightly different pictures,
// which gives soft shadows and smooth edges like a photograph.
import * as THREE from "three";
import { RectAreaLightUniformsLib } from "three/addons/lights/RectAreaLightUniformsLib.js";
import { createLaptop } from "./laptop.js";
import { camera, HEIGHT, pointOnDesk, randomNumbers, WIDTH } from "./photo.js";

const LAPTOP_PLACE = [1186, 640];   // photo pixels
const LAPTOP_TURN = 0.10;           // radians

RectAreaLightUniformsLib.init();
const renderer = new THREE.WebGLRenderer({ antialias: false, alpha: true, premultipliedAlpha: true });
renderer.setSize(WIDTH, HEIGHT, false);
renderer.shadowMap.enabled = true;
renderer.shadowMap.type = THREE.PCFShadowMap;
renderer.toneMapping = THREE.NoToneMapping;
renderer.setClearColor(0, 0);
const reflectionMaker = new THREE.PMREMGenerator(renderer);

/** The room as coloured walls. It is never seen itself, only as the reflection in the metal and the glass. */
function classroom(night) {
  const room = new THREE.Scene();
  const colour = (hex, strength) => new THREE.Color(hex).multiplyScalar(strength);
  const wall = (color, width, height, position, facing = [0, 0, 0]) => {
    const mesh = new THREE.Mesh(new THREE.PlaneGeometry(width, height), new THREE.MeshBasicMaterial({ color, side: THREE.DoubleSide }));
    mesh.position.set(...position);
    mesh.lookAt(...facing);
    room.add(mesh);
  };
  room.background = night ? colour(0x0d1c22, 0.5) : colour(0x9a938a, 0.55);
  wall(night ? colour(0x2a4a63, 1.2) : colour(0xfff6e6, 7), 60, 70, [-80, 45, -20]);              // the window
  wall(night ? colour(0x16303a, 0.5) : colour(0xfff2dd, 2.2), 50, 60, [-75, 40, 50]);
  wall(colour(0x1f4a44, night ? 0.25 : 0.9), 200, 70, [0, 40, -90]);                              // the board
  wall(night ? colour(0x1a1410, 0.35) : colour(0x8a5a38, 0.7), 240, 240, [0, -14, 0], [0, 50, 0.01]);   // the desk
  wall(night ? colour(0x14252c, 0.5) : colour(0xd9d2c6, 0.8), 200, 160, [0, 95, 0.01]);           // the ceiling
  wall(night ? colour(0x0e1b20, 0.4) : colour(0x6b6a63, 0.55), 200, 110, [0, 40, 110]);           // behind the camera
  wall(colour(night ? 0x0b1519 : 0x4d4a44, 0.5), 160, 110, [100, 40, 0]);
  return room;
}

/** The sun and the light of the room. move() shifts both a little, once for every picture of the average. */
function addLights(scene, place, night, random) {
  const light = () => {
    const one = new THREE.DirectionalLight(0xffffff, 1);
    one.castShadow = true;
    one.shadow.mapSize.set(2048, 2048);
    Object.assign(one.shadow.camera, { left: -32, bottom: -32, right: 32, top: 32, near: 1, far: 260 });
    one.shadow.bias = -0.0004;
    one.shadow.normalBias = 0.03;
    one.target.position.copy(place).y = 6;
    scene.add(one, one.target);
    return one;
  };
  const sun = light(), room = light(), sunDirection = new THREE.Vector3(-1, 0.82, 0.38).normalize();
  sun.color.set(night ? 0x4d7f9c : 0xffe9c8);
  sun.intensity = night ? 0.12 : 2.1;
  room.intensity = night ? 0.34 : 1.5;

  return function move() {
    const shake = new THREE.Vector3(random() - 0.5, random() - 0.5, random() - 0.5).multiplyScalar(0.16);
    sun.position.copy(place).add(sunDirection.clone().add(shake).normalize().multiplyScalar(110));
    // The room light comes from anywhere above the desk; from the window side it is warmer and stronger.
    const height = Math.acos(Math.sqrt(1 - random() * 0.94)), around = random() * 6.283;
    const direction = new THREE.Vector3(Math.sin(height) * Math.cos(around), Math.cos(height), Math.sin(height) * Math.sin(around));
    room.position.copy(place).addScaledVector(direction, 110);
    const window = Math.max(0, -direction.x);
    if (night) room.color.setRGB(0.42 + 0.3 * window, 0.38 + 0.12 * window, 0.36 + 0.06 * window);
    else room.color.setRGB(0.62 + 0.7 * window, 0.62 + 0.68 * window, 0.58 + 0.6 * window);
  };
}

/** Averages many pictures of a scene. Returns red, green, blue and opacity as exact numbers, the lowest row first. */
function createAverager(scene, moveLights, random) {
  const exact = () => new THREE.WebGLRenderTarget(WIDTH, HEIGHT, { type: THREE.FloatType, samples: 0 });
  const single = new THREE.WebGLRenderTarget(WIDTH, HEIGHT, { type: THREE.HalfFloatType });
  let result = exact(), next = exact();
  const mixer = new THREE.ShaderMaterial({
    uniforms: { sofar: { value: null }, latest: { value: null }, share: { value: 0 } },
    vertexShader: "varying vec2 place; void main() { place = uv; gl_Position = vec4(position.xy, 0., 1.); }",
    fragmentShader: "varying vec2 place; uniform sampler2D sofar, latest; uniform float share; void main() { gl_FragColor = mix(texture2D(sofar, place), min(texture2D(latest, place), vec4(8.)), share); }",
    depthTest: false, depthWrite: false, blending: THREE.NoBlending
  });
  const mixScene = new THREE.Scene(), mixCamera = new THREE.OrthographicCamera(-1, 1, 1, -1, 0, 1);
  mixScene.add(new THREE.Mesh(new THREE.PlaneGeometry(2, 2), mixer));

  return async function average(pictures) {
    for (let i = 0; i < pictures; i++) {
      moveLights();
      camera.setViewOffset(WIDTH, HEIGHT, random() - 0.5, random() - 0.5, WIDTH, HEIGHT);   // less than a pixel: smooth edges
      renderer.setRenderTarget(single);
      renderer.clear();
      renderer.render(scene, camera);
      mixer.uniforms.sofar.value = result.texture;
      mixer.uniforms.latest.value = single.texture;
      mixer.uniforms.share.value = 1 / (i + 1);
      renderer.setRenderTarget(next);
      renderer.render(mixScene, mixCamera);
      [result, next] = [next, result];
      if (i % 16 === 15) await new Promise((resume) => setTimeout(resume));   // lets the browser breathe
    }
    camera.clearViewOffset();
    const pixels = new Float32Array(WIDTH * HEIGHT * 4);
    renderer.readRenderTargetPixels(result, 0, 0, WIDTH, HEIGHT, pixels);
    return pixels;
  };
}

/** Everything compose.js needs: the laptop, the light on the desk with and without it, and its faint mirror image in the varnish. */
export async function renderLaptop(screenAddress, night, pictures) {
  const screen = await new THREE.TextureLoader().loadAsync(screenAddress);
  screen.colorSpace = THREE.SRGBColorSpace;
  screen.anisotropy = 16;

  const scene = new THREE.Scene(), place = pointOnDesk(...LAPTOP_PLACE), random = randomNumbers(7);
  const reflections = reflectionMaker.fromScene(classroom(night), 0.02).texture;
  const laptop = createLaptop(screen, reflections, night);
  laptop.position.copy(place);
  laptop.rotation.y = LAPTOP_TURN;
  scene.add(laptop);
  const average = createAverager(scene, addLights(scene, place, night, random), random);
  const parts = [], glows = [];
  laptop.traverse((part) => { if (part.isMesh) parts.push(part); if (part.isRectAreaLight) glows.push(part); });

  const picture = await average(pictures);

  // The shadow is the light on a white desk with an invisible laptop, compared with the same desk without it.
  const desk = new THREE.Mesh(new THREE.PlaneGeometry(400, 400), new THREE.MeshLambertMaterial({ color: 0xffffff }));
  desk.rotation.x = -Math.PI / 2;
  desk.position.copy(place).y = 0;
  desk.receiveShadow = true;
  scene.add(desk);
  const materials = parts.map((part) => part.material);
  for (const part of parts) part.material = new THREE.MeshBasicMaterial({ colorWrite: false, depthWrite: false });
  for (const glow of glows) glow.visible = false;
  const shadedDesk = await average(140);
  laptop.visible = false;
  const openDesk = await average(24);
  laptop.visible = true;
  scene.remove(desk);

  parts.forEach((part, i) => { part.material = materials[i]; for (const one of [materials[i]].flat()) one.side = THREE.DoubleSide; });
  for (const glow of glows) glow.visible = true;
  const upsideDown = new THREE.Group();
  upsideDown.scale.y = -1;
  upsideDown.add(laptop);
  scene.add(upsideDown);
  const mirror = await average(40);
  return { picture, shadedDesk, openDesk, mirror };
}
