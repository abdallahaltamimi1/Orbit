// The reading companion: the official ORBIT robot (../../orbit-ai-guide/source, unchanged) sits on a small beach and reads its open book.
// The beach is a film of its own below the robot, so the waves go on calmly whatever the robot does.
// export.mjs opens this in a browser without a window and films it. The website only plays the finished clips.
// Every clip is a function of time without memory, so each one can begin and end in exactly the same picture.
import * as THREE from "three";
import { buildRobot } from "../../orbit-ai-guide/source/robot.js";
import { dress, makeScene } from "../../orbit-ai-guide/source/look.js";
import { ANIMATIONS, makeActor } from "../../orbit-ai-guide/source/motion.js";
import { makeObject, objectMaterials } from "../../orbit-ai-guide/source/objects.js";
import { TAU, disc, mix, ring, smooth, turned } from "../../orbit-ai-guide/source/shapes.js";

export const LENGTHS = { beach: 10, reading: 16, up: 5.2, down: 0.9 };
const RISE = 0.7;                                       // seconds of "up" before the robot looks at the visitor
const TURNS = [4.2, 11.4], TURN = 1.7;                  // when a page of the reading loop turns, and how long it takes
const wave = (t, times, length, shift = 0) => Math.sin((t / length * times + shift) * TAU);       // whole periods: the loop has no seam
const during = (t, from, to, soft) => smooth(from, from + soft, t) * (1 - smooth(to - soft, to, t));
const blink = (t, moments) => Math.max(0, ...moments.map((m) => { const x = t - m; return x < 0 || x > 0.27 ? 0 : x < 0.09 ? smooth(0, 0.09, x) : 1 - smooth(0.12, 0.27, x); }));

/* ---------- the pose ---------- */
/** The book: where its middle is, and how it leans. The robot reads it from behind, the visitor sees it from the front. */
const BOOK = { at: [0, 0.7, 0.66], lean: 0.2, size: 0.8 };
/** One hand below the edge of the book. reach: 0 to 1, how far the hand follows a page that turns. */
function hand(side, breath, reach, lift = 0) {
  const pose = { [`${side}.spread`]: 0.35 };
  const put = (name, values) => values.forEach((v, i) => { pose[`${side}.${name}${i}`] = v; });
  put("wrist", [mix(-0.02, -0.17, reach), -0.335 + breath + 0.13 * lift, mix(0.42, 0.47, reach)]);
  put("fingers", [mix(-0.42, -0.62, reach), mix(0.02, 0.22, lift), 0.9]); put("palm", [mix(-0.35, -0.6, lift), mix(0.92, -0.2, lift), 0.05]);
  put("hand", [mix(0.1, 0.3, reach), mix(0.3, 0.5, reach), 0.34, 0.42]); put("elbow", [0.75, -0.75, -0.35]);
  return pose;
}
/** look: 0 reads, 1 looks at the visitor. */
function pose({ breath, look, lines, turnHead, blinking, reach, lift, page }) {
  return {
    present: 1, rise: 0.004 + 0.0075 * breath, lean: mix(0.05, 0.015, look), sway: 0, turn: 0,
    headTurn: mix(turnHead + 0.05, 0.17, look), nod: mix(0.31 + 0.012 * breath, -0.05 + 0.01 * breath, look), tilt: mix(0.03 + turnHead * 0.25, 0.1, look),
    eyeX: mix(lines, 0.004, look), eyeY: mix(-0.045, 0.012, look), tall: mix(0.86, 1.08, look), tallLeft: 1, tallRight: 1, broad: mix(1, 1.06, look),
    upper: mix(0.16, 0, look), slant: 0, smile: mix(0.16, 0.66, look), light: 1, voice: 0, power: 1, blink: blinking,
    ears: mix(0.25, 0.75, look), beadSpeed: 0, beadLight: mix(0.85, 1.25, look), trail: 0, page,
    ...hand("left", 0.004 * breath, reach, lift), ...hand("right", 0.004 * breath, 0)
  };
}
const CLIPS = {
  /** Breathes, follows the lines with its eyes, blinks, sometimes moves its head and turns two pages. */
  reading(t) {
    const L = LENGTHS.reading, turning = TURNS.map((at) => t - at), now = turning.find((x) => x > -0.5 && x < TURN + 0.5) ?? -9, quiet = 1 - during(now, -0.4, TURN, 0.4);
    const line = (t % 2) / 2, along = line < 0.82 ? mix(-1, 1, line / 0.82) : mix(1, -1, smooth(0.82, 1, line)), reads = quiet * smooth(0, 0.5, t) * (1 - smooth(L - 0.5, L, t));
    return pose({ breath: wave(t, 5, L), look: 0, lines: 0.017 * along * reads, blinking: blink(t, [2.6, 5.4, 8.7, 9.05, 13.9]), page: now > 0 ? Math.min(now / TURN, 1) : 0,
      turnHead: 0.05 * wave(t, 2, L) + 0.03 * wave(t, 3, L) + 0.11 * during(now, -0.2, TURN + 0.3, 0.7) - 0.09 * during(t, 7.4, 10.4, 0.8),
      reach: during(now, -0.35, 1.25, 0.6), lift: during(now, -0.3, 1.2, 0.45) });
  },
  /** Looks up from the book and stays with the visitor. From RISE to the end it is a loop of its own. */
  up(t) {
    const L = LENGTHS.up - RISE, s = Math.max(0, t - RISE);
    return pose({ breath: wave(s, 1, L), look: smooth(0, RISE, t), lines: 0, turnHead: 0, blinking: blink(t, [0.12, 2.6, 4.1]), reach: 0, lift: 0, page: 0 });
  },
  down: (t) => pose({ breath: 0, look: 1 - smooth(0, LENGTHS.down - 0.1, t), lines: 0, turnHead: 0, blinking: blink(t, [0.1]), reach: 0, lift: 0, page: 0 })
};

/* ---------- the legs, made like the arms: ceramic shells on dark joints with a teal ring ---------- */
const V = (x, y, z) => new THREE.Vector3(x, y, z);
function buildLegs(robot) {
  const group = new THREE.Group();
  const put = (material, geometry, at, along = null) => {
    geometry.setAttribute("color", new THREE.Float32BufferAttribute(new Float32Array(geometry.attributes.position.count * 3).fill(1), 3));
    const mesh = new THREE.Mesh(geometry, robot[material]); mesh.position.copy(at); if (along) mesh.quaternion.setFromUnitVectors(V(0, 1, 0), along.clone().normalize());
    mesh.castShadow = mesh.receiveShadow = true; group.add(mesh); return mesh;
  };
  /** A ceramic shell between two joints. It is a little thicker at its beginning. */
  const shell = (from, to, r0, r1, gap0, gap1) => { const way = to.clone().sub(from), l = way.length(); put("metal", turned([[0.045, l], [0.045, 0]], { around: 20 }), from, way);
    put("ceramic", turned([[r1 * 0.55, l - gap1], [r1, l - gap1, 0.035], [r0, gap0, 0.04], [r0 * 0.55, gap0]], { around: 40, steps: 7 }), from, way); };
  for (const [sign, ankle] of [[1, V(-0.13, 0.11, 0.84)], [-1, V(0.15, 0.13, 0.66)]]) {       // the shins cross in front of the body
    const hip = V(0.17 * sign, 0.15, 0.12), knee = V(0.6 * sign, 0.2, 0.44), hinge = V(0.25 * sign, 1, 0.3).normalize();
    put("dark", new THREE.SphereGeometry(0.1, 24, 16), hip); shell(hip, knee, 0.118, 0.098, 0.07, 0.075);
    put("dark", disc(0.09, 0.085, 0.012, { around: 40 }), knee, hinge); put("metal", disc(0.074, 0.094, 0.006, { around: 40 }), knee, hinge);
    put("teal", ring(0.052, 0.0055, { along: 44, around: 8 }), knee.clone().addScaledVector(hinge, 0.095), hinge);
    shell(knee, ankle, 0.094, 0.082, 0.085, 0.05);
    const way = ankle.clone().sub(knee).normalize(); put("teal", disc(0.078, 0.01, 0.004, { around: 36 }), ankle.clone().addScaledVector(way, -0.04), way);
    put("dark", new THREE.SphereGeometry(0.058, 20, 14), ankle);
    const foot = put("ceramic", new THREE.SphereGeometry(1, 40, 28), ankle.clone().add(V(-0.1 * sign, -0.02, 0.05))); foot.scale.set(0.15, 0.078, 0.098); foot.rotation.y = 0.45 * sign;
  }
  return group;
}

/* ---------- the beach: one plane. Sand, wet sand, water and foam are painted by the graphics card ---------- */
const BEACH = /* glsl */`
  varying vec2 vGround; uniform float uTime;                                 // uTime: 0 to 1 is the whole loop
  float hash(vec2 p) { p = fract(p * vec2(123.34, 456.21)); p += dot(p, p + 45.32); return fract(p.x * p.y); }
  float noise(vec2 p) { vec2 i = floor(p), f = fract(p); f = f * f * (3. - 2. * f); return mix(mix(hash(i), hash(i + vec2(1, 0)), f.x), mix(hash(i + vec2(0, 1)), hash(i + vec2(1, 1)), f.x), f.y); }
  float cloud(vec2 p) { return noise(p) * .5 + noise(p * 2.1 + 7.) * .3 + noise(p * 4.3 + 3.) * .2; }
  vec2 drift(float r) { return r * vec2(cos(6.28318 * uTime), sin(6.28318 * uTime)); }
  float land(vec2 p) { return (p.x + .62 * p.y) / 1.177 + .67 + .10 * sin(p.y * 2.1 + p.x + .8) + .05 * (cloud(p * 2.6) - .5); }   // how far a point is from the mean waterline
  float swash(vec2 p) { return .15 * sin(12.56637 * uTime + .5 * p.y) + .035 * sin(p.y * 5. - p.x * 3. + 6.28318 * uTime); }
  float under(vec2 p) { return swash(p) - land(p); }                         // above 0: water
  float swell(vec2 p, float deep) { float c = fract(deep * 1.55 + 2. * uTime + .12 * cloud(p * 3.)); return smoothstep(.0, .16, c) * (1. - smoothstep(.16, .62, c)); }
  float relief(vec2 p) {
    float deep = under(p), wet = smoothstep(.0, .12, deep);
    float sand = .020 * cloud(p * 5.) + .004 * noise(p * 46.) + .006 * sin(p.x * 17. + p.y * 30. + 5. * cloud(p * 2.2)) * smoothstep(.5, 1., length(p * vec2(1., 1.1)));
    return mix(sand, .028 * swell(p, deep) * smoothstep(.05, .5, deep) + .012 * cloud(p * 7. + drift(.35)) + .008 * noise(p * 13. - drift(.5)), wet);
  }`;
function buildBeach(envMap) {
  const time = { value: 0 }, material = new THREE.MeshStandardMaterial({ color: "#fff", roughness: 0.92, envMap, envMapIntensity: 0.9, transparent: true });
  material.onBeforeCompile = (shader) => {
    shader.uniforms.uTime = time;
    shader.vertexShader = shader.vertexShader.replace("#include <common>", "#include <common>\nvarying vec2 vGround;").replace("#include <begin_vertex>", "#include <begin_vertex>\nvGround = position.xz;");
    shader.fragmentShader = shader.fragmentShader.replace("#include <common>", "#include <common>\n" + BEACH)
      .replace("#include <color_fragment>", `
        vec2 g = vGround; float deep = under(g), grain = cloud(g * 24.), water = smoothstep(-.006, .012, deep);
        vec3 sand = mix(vec3(.60, .42, .235), vec3(.74, .55, .335), cloud(g * 4.)) * (.90 + .2 * grain);
        float reach = .19 - land(g), damp = smoothstep(-.05, .06, reach); sand *= mix(vec3(1.), vec3(.60, .56, .54), damp);
        vec3 sea = mix(vec3(.13, .58, .53), vec3(.008, .33, .37), smoothstep(.04, .55, deep)); sea = mix(sea, vec3(.0, .15, .23), smoothstep(.5, 1.25, deep));
        float web = 1. - abs(2. * noise(g * 6.5 + drift(.4)) - 1.), web2 = 1. - abs(2. * noise(g * 8. - drift(.45) + 5.) - 1.); sea += vec3(.20, .32, .28) * pow(web * web2, 5.) * (1. - smoothstep(.2, 1., deep));
        vec3 tone = mix(sand, sea, water * smoothstep(-.02, .26, deep));
        float bubbles = cloud(g * 15. + drift(.12)), edge = smoothstep(-.012, .012, deep) * (1. - smoothstep(.02, .10 + .10 * bubbles, deep));
        float crest = swell(g, deep), top = smoothstep(.72, 1., crest) * smoothstep(.40, .58, bubbles) * smoothstep(.12, .3, deep) * (1. - smoothstep(.75, 1.25, deep));
        tone = mix(tone, vec3(.96, .99, .98), clamp(edge * (.55 + .6 * bubbles) + .75 * top, 0., 1.));
        diffuseColor.rgb = tone;
        vec2 far = (g - vec2(-.24, .12)) / vec2(1.72, 1.34); diffuseColor.a = 1. - smoothstep(.50, .98, length(far) + .16 * (cloud(g * 2.4) - .5));`)
      .replace("#include <roughnessmap_fragment>", "#include <roughnessmap_fragment>\nroughnessFactor = mix(mix(.95, .5, damp), .2, water);")
      .replace("#include <normal_fragment_maps>", `#include <normal_fragment_maps>
        { float e = .006, h = relief(vGround); vec3 up = normalize(vec3(h - relief(vGround + vec2(e, 0.)), e, h - relief(vGround + vec2(0., e)))); normal = normalize((viewMatrix * vec4(up, 0.)).xyz); }`);
  };
  const plane = new THREE.Mesh(new THREE.PlaneGeometry(5, 4).rotateX(-Math.PI / 2), material); plane.receiveShadow = true;
  return { plane, at(value) { time.value = value; } };
}

/* ---------- the stage ---------- */
const renderer = new THREE.WebGLRenderer({ antialias: true, alpha: true, preserveDrawingBuffer: true });
const { scene, studio, key } = await makeScene(renderer), robot = await buildRobot(), materials = dress(robot, studio), actor = makeActor(robot, materials);
const book = makeObject("book", objectMaterials(materials)), holder = new THREE.Group(), camera = new THREE.PerspectiveCamera(18.4, 1, 1, 20), beach = buildBeach(studio.room), reader = new THREE.Group();
const leaf = book.group.children[0].children.filter((mesh) => mesh.geometry.type === "PlaneGeometry").at(-1);
scene.getObjectByName("ground").visible = false; key.intensity = 1.7; key.color.set("#fff0d8"); key.position.set(-2.5, 6.2, 2.5);
Object.assign(key.shadow.camera, { left: -2, right: 2, top: 1.9, bottom: -1.8 }); key.shadow.camera.updateProjectionMatrix(); key.shadow.mapSize.set(2048, 2048); key.shadow.radius = 5;
robot.position.y = -0.2;                                  // the round foot is below the sand, so the body itself rests on it
holder.add(book.group); reader.add(robot, buildLegs(materials), holder);
// In the robot's film the sand only hides what is below it and takes the shadow
const flat = () => new THREE.PlaneGeometry(5, 4).rotateX(-Math.PI / 2), hides = new THREE.Mesh(flat(), new THREE.MeshBasicMaterial({ colorWrite: false })), shade = new THREE.Mesh(flat(), new THREE.ShadowMaterial({ color: "#3a2411", opacity: 0.46 }));
shade.material.onBeforeCompile = (shader) => {                // the shadow ends where the sand ends
  shader.vertexShader = shader.vertexShader.replace("#include <common>", "#include <common>\nvarying vec2 vGround;").replace("#include <begin_vertex>", "#include <begin_vertex>\nvGround = position.xz;");
  shader.fragmentShader = shader.fragmentShader.replace("#include <common>", "#include <common>\nvarying vec2 vGround;").replace("#include <fog_fragment>", "gl_FragColor.a *= 1. - smoothstep(.45, .92, length((vGround - vec2(-.24, .12)) / vec2(1.72, 1.34)));");
};
hides.renderOrder = -2; shade.position.y = 0.002; shade.receiveShadow = true; const touch = new THREE.Mesh(flat(), new THREE.ShaderMaterial({ transparent: true, depthWrite: false, vertexShader: "varying vec2 p; void main() { p = position.xz; gl_Position = projectionMatrix * modelViewMatrix * vec4(position, 1.); }",
  fragmentShader: "varying vec2 p; void main() { float a = 1. - smoothstep(.55, 1.15, length((p - vec2(.02, .36)) / vec2(.86, .66))); gl_FragColor = vec4(.16, .09, .04, .42 * a * a); }" })); touch.position.y = 0.004;
reader.add(hides, shade, touch); scene.add(beach.plane, reader);
document.body.append(renderer.domElement);
ANIMATIONS.companion = (t, { clip }) => CLIPS[clip](t);

function draw(clip, t, whole = false) {
  beach.plane.visible = clip === "beach" || whole; reader.visible = clip !== "beach"; hides.visible = !whole;
  if (clip === "beach") { beach.at(t / LENGTHS.beach); return renderer.render(scene, camera); }
  actor.freeze("companion", 0, { clip }); const shown = CLIPS[clip](t);
  ANIMATIONS.companion = () => shown; actor.freeze("companion", 0); ANIMATIONS.companion = (s, options) => CLIPS[options.clip](s);
  leaf.visible = shown.page > 0 && shown.page < 1;             // a page that lies still would cover the drawing
  book.update(shown.page > 0 ? 0.7 + 1.4 * shown.page : 0); book.group.children[0].rotation.set(BOOK.lean, 0, 0); book.group.children[0].position.y = 0;
  holder.position.set(BOOK.at[0], BOOK.at[1] + robot.position.y + shown.rise, BOOK.at[2]); holder.scale.setScalar(BOOK.size);
  renderer.render(scene, camera);
}
window.companion = {
  LENGTHS, RISE,
  size(width, height, scale = 2) {
    renderer.setPixelRatio(1); renderer.setSize(width * scale, height * scale, false); camera.aspect = width / height;
    camera.position.set(0.75, 3.3, 7.4); camera.lookAt(-0.27, 0.68, 0.1); camera.updateProjectionMatrix();
  },
  frame(clip, t, type = "image/png", quality, whole = false) { draw(clip, t, whole); return renderer.domElement.toDataURL(type, quality); }
};
