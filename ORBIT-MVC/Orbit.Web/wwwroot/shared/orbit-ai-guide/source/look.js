// What the robot is made of, and the photo studio around it. The lamps are the ones of the approved picture (studio/trace.glsl).
import * as THREE from "three";

/* ---------- the face: two eyes and a voice line, drawn by the graphics card, so they are sharp at every size ---------- */
const FACE_CODE = /* glsl */`
  uniform vec4 uEye[2];     // x, y, half width, half height
  uniform vec4 uLid[2];     // upper lid 0-1, slant, smile 0-1, light
  uniform float uVoice[5]; uniform float uPower;
  float faceBox(vec2 p, vec2 b, float r) { vec2 q = abs(p) - b + r; return length(max(q, 0.)) + min(max(q.x, q.y), 0.) - r; }
  vec3 faceLight(vec2 q) {
    vec3 sum = vec3(0.); float edge = max(fwidth(q.x), fwidth(q.y)) * .75 + .0004;
    for (int i = 0; i < 2; i++) {
      vec2 p = q - uEye[i].xy, size = uEye[i].zw; float side = i == 0 ? -1. : 1.;
      float d = faceBox(p, size, min(size.x, size.y));
      float lid = p.y - size.y * (1. - 2. * uLid[i].x) - uLid[i].y * p.x * side;             // the upper lid is a straight line that can lean
      d = max(d, lid);
      float bow = size.x * 2.15; d = max(d, bow - length(p - vec2(0., -size.y - bow * .92 + uLid[i].z * size.y * 1.32)));   // the lower lid is a bow: a smile lifts it
      float low = uLid[i].z * .5, high = uLid[i].x * .9; float glow = faceBox(p - vec2(0., size.y * (low - high)), size * vec2(1., 1. - low - high), min(size.x, size.y * (1. - low - high)));
      vec3 tone = mix(vec3(.13, .87, .79), vec3(.62, 1., .955), smoothstep(-size.y, size.y, p.y));
      sum += (tone * 1.5 * smoothstep(edge, -edge, d) + vec3(.02, .50, .45) * .34 * exp(-max(glow, 0.) * 40.)) * uLid[i].w;
    }
    for (int i = 0; i < 5; i++) {
      vec2 p = q - vec2((float(i) - 2.) * .021, -.118); float h = .0035 + uVoice[i] * .023, d = faceBox(p, vec2(.0042, h), .0042), on = smoothstep(.02, .12, uVoice[i]);
      sum += (vec3(.35, .97, .90) * smoothstep(edge, -edge, d) + vec3(.02, .5, .45) * .12 * exp(-max(d, 0.) * 70.)) * on;
    }
    return sum * uPower;
  }`;
/** The one lamp that casts shadows gives soft light only. Its small hard reflection would look like a dot of paint; reflections come from the studio. */
const NO_SPOT = "#include <lights_fragment_end>\nreflectedLight.directSpecular = vec3(0.);";
/** Shows a value of a material to the outside: material.userData.values.uPower.value = 0.5 */
let codes = 0;
function withCode(material, values, { vertex = "", vertexMain = "", fragment = "", fragmentMain = "" }) {
  const key = `orbit-${codes++}`;
  material.userData.values = values;
  material.customProgramCacheKey = () => key;      // otherwise three.js would give two such materials the same program
  material.onBeforeCompile = (shader) => {
    Object.assign(shader.uniforms, values);
    shader.vertexShader = shader.vertexShader.replace("#include <common>", `#include <common>\n${vertex}`).replace("#include <begin_vertex>", `#include <begin_vertex>\n${vertexMain}`);
    shader.fragmentShader = shader.fragmentShader.replace("#include <common>", `#include <common>\n${fragment}`).replace("#include <emissivemap_fragment>", `#include <emissivemap_fragment>\n${fragmentMain}`).replace("#include <lights_fragment_end>", NO_SPOT);
  };
  return material;
}

export function makeMaterials(studio) {
  // Seen at a flat angle, white parts take a little of the teal room. So their outline stays visible on a white page.
  const EDGE = "#include <color_fragment>\n{ float flat_ = 1. - abs(dot(normalize(vNormal), normalize(vViewPosition))); diffuseColor.rgb *= mix(vec3(1.), vec3(.42, .60, .60), .85 * flat_ * flat_ * flat_); }";
  const make = (options) => {
    const material = new THREE.MeshStandardMaterial({ vertexColors: true, envMap: studio.room, ...options });
    material.onBeforeCompile = (shader) => { shader.fragmentShader = shader.fragmentShader.replace("#include <lights_fragment_end>", NO_SPOT).replace("#include <color_fragment>", EDGE); };
    return material;
  };
  const linear = (r, g, b) => new THREE.Color().setRGB(r, g, b, THREE.LinearSRGBColorSpace);
  const passUv = { vertex: "varying vec2 vPlace;", vertexMain: "vPlace = uv;" };
  return {
    ceramic: make({ color: linear(0.845, 0.858, 0.852), roughness: 0.14 }),
    satin: make({ color: linear(0.70, 0.74, 0.738), roughness: 0.42 }),
    metal: make({ color: linear(0.72, 0.755, 0.76), metalness: 1, roughness: 0.27 }),
    teal: make({ color: linear(0.045, 0.5, 0.47), metalness: 1, roughness: 0.26 }),
    dark: make({ color: linear(0.028, 0.034, 0.037), roughness: 0.45 }),
    pad: make({ color: linear(0.36, 0.43, 0.435), roughness: 0.55 }),
    bead: make({ color: linear(0.3, 0.8, 0.75), roughness: 0.12, emissive: linear(0.1, 0.85, 0.76), emissiveIntensity: 1 }),
    "ear-light": make({ color: linear(0.045, 0.5, 0.47), metalness: 0.6, roughness: 0.3, emissive: linear(0.05, 0.8, 0.72), emissiveIntensity: 0.2 }),
    "band-light": make({ color: linear(0.045, 0.5, 0.47), metalness: 0.6, roughness: 0.3, emissive: linear(0.05, 0.8, 0.72), emissiveIntensity: 0.2 }),
    // Light runs behind the bead along the band
    band: withCode(make({ color: linear(0.045, 0.5, 0.47), metalness: 1, roughness: 0.25 }), { uBead: { value: 0 }, uTrail: { value: 0 } }, {
      ...passUv, fragment: "varying vec2 vPlace; uniform float uBead, uTrail;",
      fragmentMain: "float behind = fract(uBead / 6.2831853 - vPlace.x); totalEmissiveRadiance += vec3(.08, .92, .82) * uTrail * (exp(-behind * 7.) + .5 * exp(-(1. - behind) * 60.));" }),
    // The glass has a studio of its own without the window lamp: nothing may shine above the eyes
    glass: withCode(make({ color: linear(0.004, 0.007, 0.008), roughness: 0.05, envMap: studio.glass }), {
      uEye: { value: [new THREE.Vector4(-0.128, 0.008, 0.037, 0.06), new THREE.Vector4(0.128, 0.008, 0.037, 0.06)] }, uLid: { value: [new THREE.Vector4(0, 0, 0, 1), new THREE.Vector4(0, 0, 0, 1)] }, uVoice: { value: [0, 0, 0, 0, 0] }, uPower: { value: 1 }
    }, { ...passUv, fragment: `varying vec2 vPlace;\n${FACE_CODE}`, fragmentMain: "totalEmissiveRadiance += faceLight(vPlace);" })
  };
}

/** The lamps: middle, half width, half height (as directions) and brightness. The same numbers as in studio/trace.glsl. */
const LAMPS = {
  window: [[-3.3, 4.1, 3.1], [1.05, 0, 1.12], [-0.62, 1.18, 0.58], [12.5, 12.2, 11.7]],
  strip: [[4.0, 2.3, 2.2], [0.26, 0, -0.47], [0, 1.7, 0], [6.4, 6.9, 7.0]],
  edgeRight: [[2.9, 3.1, -2.3], [0.45, 0, 0.55], [0, 1.35, 0], [12, 14.6, 14.2]],
  edgeLeft: [[-3.3, 2.0, -1.9], [-0.3, 0, 0.52], [0, 1.5, 0], [7, 9.2, 9]],
  ceiling: [[0, 5.4, 0.6], [1.7, 0, 0], [0, 0, 1.1], [5.2, 5.3, 5.2]]
};
function photographRoom(renderer, { lamps, wall, floor, blur }) {
  const room = new THREE.Scene(), middle = new THREE.Vector3(0, 1.05, 0);
  const shell = new THREE.Mesh(new THREE.SphereGeometry(20, 32, 20), new THREE.ShaderMaterial({ side: THREE.BackSide, depthWrite: false, uniforms: { wall: { value: new THREE.Vector3(...wall) }, ground: { value: new THREE.Vector3(...floor) } }, vertexShader: "varying vec3 d; void main() { d = normalize(position); gl_Position = projectionMatrix * modelViewMatrix * vec4(position, 1.); }", fragmentShader: "varying vec3 d; uniform vec3 wall, ground; void main() { float y = normalize(d).y; gl_FragColor = vec4(mix(ground, wall * (.75 + .5 * max(y, 0.)), smoothstep(-.22, .10, y)), 1.); }" }));
  room.add(shell);
  for (const [name, power] of Object.entries(lamps)) {
    const [at, u, v, light] = LAMPS[name], c = new THREE.Vector3(...at).sub(middle), a = new THREE.Vector3(...u), b = new THREE.Vector3(...v), corners = [[-1, -1], [1, -1], [1, 1], [-1, -1], [1, 1], [-1, 1]].flatMap(([s, t]) => c.clone().addScaledVector(a, s).addScaledVector(b, t).toArray());
    const plane = new THREE.BufferGeometry(); plane.setAttribute("position", new THREE.Float32BufferAttribute(corners, 3));
    room.add(new THREE.Mesh(plane, new THREE.MeshBasicMaterial({ color: new THREE.Color().setRGB(...light.map((l) => l * power), THREE.LinearSRGBColorSpace), side: THREE.DoubleSide, toneMapped: false })));
  }
  const generator = new THREE.PMREMGenerator(renderer), { texture } = generator.fromScene(room, blur); generator.dispose();
  room.traverse((n) => { n.geometry?.dispose(); n.material?.dispose(); });
  return texture;
}

export async function makeScene(renderer, breathe = () => {}) {
  renderer.toneMapping = THREE.NeutralToneMapping; renderer.toneMappingExposure = 1.0;
  renderer.shadowMap.enabled = true; renderer.shadowMap.type = THREE.VSMShadowMap;
  await breathe();
  const room = photographRoom(renderer, { lamps: { window: 0.8, strip: 1, edgeRight: 1, edgeLeft: 1, ceiling: 0.9 }, wall: [0.30, 0.44, 0.44], floor: [0.15, 0.27, 0.27], blur: 0.008 });
  await breathe();
  const glass = photographRoom(renderer, { lamps: { strip: 0.55, ceiling: 0.3 }, wall: [0.05, 0.085, 0.09], floor: [0.02, 0.05, 0.05], blur: 0.02 }), studio = { room, glass };
  const scene = new THREE.Scene();
  const key = new THREE.DirectionalLight("#fffaf2", 1.25); key.position.set(-3.3, 5.3, 4.1); key.target.position.set(0, 0.95, 0); key.castShadow = true;
  key.shadow.mapSize.set(1024, 1024); key.shadow.radius = 7; key.shadow.blurSamples = 12; key.shadow.bias = -0.0004; key.shadow.normalBias = 0.012;
  Object.assign(key.shadow.camera, { left: -1.4, right: 1.4, top: 1.6, bottom: -1.5, near: 2, far: 11 });
  scene.add(key, key.target, makeGroundShadow());
  return { scene, studio, key };
}

/** The soft shadow under the foot: dark where the foot touches, gone at the edge. It works on light and on dark pages. */
function makeGroundShadow() {
  const ground = new THREE.Mesh(new THREE.PlaneGeometry(2.6, 2.2).rotateX(-Math.PI / 2), new THREE.ShaderMaterial({
    transparent: true, depthWrite: false, vertexShader: "varying vec2 p; void main() { p = position.xz; gl_Position = projectionMatrix * modelViewMatrix * vec4(position, 1.); }",
    fragmentShader: "varying vec2 p; void main() { float r = length(p - vec2(.05, .02)), wide = 1. - smoothstep(.30, 1.02, r), close = 1. - smoothstep(.33, .44, r); gl_FragColor = vec4(vec3(.008, .05, .06) , .26 * wide * wide + .34 * close); }" }));
  ground.name = "ground"; ground.position.y = 0.001; ground.renderOrder = -1;
  return ground;
}

export function dress(robot, studio) {
  const materials = makeMaterials(studio);
  robot.traverse((node) => { if (node.isMesh && materials[node.material.name]) { node.material.dispose(); node.material = materials[node.name]; } });
  return materials;
}

/** The camera of the approved picture. The frame is 4 wide and 5 high and has room for both arms. */
export function makeCamera() {
  const camera = new THREE.PerspectiveCamera(24.4, 0.8, 1, 20);
  camera.position.set(1.15, 1.46, 6.4); camera.lookAt(0, 1.02, 0);
  return camera;
}
