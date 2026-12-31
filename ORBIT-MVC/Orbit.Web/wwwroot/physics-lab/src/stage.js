/* The laboratory room: light, camera, bench and the view of the room behind it. Every experiment is built on this stage.
   The room is drawn small and blurred like a photograph behind the sharp bench: it looks real and costs an ordinary laptop very little. */
import * as THREE from "three";
import { OrbitControls } from "three/addons/controls/OrbitControls.js";
import { FullScreenQuad } from "three/addons/postprocessing/Pass.js";
import { mergeGeometries } from "three/addons/utils/BufferGeometryUtils.js";
import { RoundedBoxGeometry } from "three/addons/geometries/RoundedBoxGeometry.js";
import * as paint from "./textures.js";

const FLOOR = -0.92;
export const BENCH = { width: 2.3, depth: 0.78 };

export class Stage {
  constructor(host, { mood = "day", onSlow } = {}) {
    this.host = host; this.onSlow = onSlow;
    const renderer = this.renderer = new THREE.WebGLRenderer({ antialias: true, powerPreference: "high-performance" });
    renderer.toneMapping = THREE.ACESFilmicToneMapping;
    renderer.shadowMap.enabled = true;
    renderer.shadowMap.type = THREE.PCFSoftShadowMap;
    renderer.autoClear = false;
    host.append(renderer.domElement);
    this.scene = new THREE.Scene();      // the bench and the apparatus: sharp
    this.room = new THREE.Scene();       // everything behind: blurred
    this.camera = new THREE.PerspectiveCamera(32, 1, 0.05, 30);
    this.controls = new OrbitControls(this.camera, renderer.domElement);
    Object.assign(this.controls, { enableDamping: true, dampingFactor: 0.09, enablePan: false, minPolarAngle: 0.35, maxPolarAngle: 1.53, rotateSpeed: 0.55, zoomSpeed: 0.7 });
    this.updates = new Set(); this.clock = new THREE.Clock(); this.quality = 1; this.slow = 0;
    this.pickers = []; this.ray = new THREE.Raycaster(); this.pointer = new THREE.Vector2();
    this.materials();
    this.surroundings();
    this.bench();
    this.lights();
    this.setLight(mood);
    this.resize();
    this.observer = new ResizeObserver(() => this.resize()); this.observer.observe(host);
    this.input();
    // Nothing is drawn while the page is hidden.
    this.frame = this.frame.bind(this);
    renderer.setAnimationLoop(this.frame);
  }

  /* ---- Materials that all experiments share ---- */
  materials() {
    const metal = paint.brushed([2, 2]), M = THREE.MeshStandardMaterial;
    this.mat = {
      aluminium: new M({ color: 0xc9ced1, metalness: 1, roughness: 0.42, roughnessMap: metal }),
      steel: new M({ color: 0xd7dadc, metalness: 1, roughness: 0.16 }),
      darkSteel: new M({ color: 0x5c6266, metalness: 1, roughness: 0.36 }),
      castIron: new M({ color: 0x23282b, metalness: 0.35, roughness: 0.62 }),
      brass: new M({ color: 0xc9a24a, metalness: 1, roughness: 0.24 }),
      copper: new M({ color: 0xc87a52, metalness: 1, roughness: 0.28 }),
      black: new M({ color: 0x16191b, roughness: 0.48 }),
      rubber: new M({ color: 0x1b1d1e, roughness: 0.9 }),
      grey: new M({ color: 0x8d969a, roughness: 0.5 }),
      white: new M({ color: 0xe9ebe8, roughness: 0.45 }),
      teal: new THREE.MeshPhysicalMaterial({ color: 0x0b6f6a, roughness: 0.36, clearcoat: 0.5, clearcoatRoughness: 0.25 }),
      red: new M({ color: 0xb3261c, roughness: 0.4 }),
      blue: new M({ color: 0x1c4f9c, roughness: 0.42 }),
      string: new M({ color: 0xe7e2d3, roughness: 0.85 }),
      oak: new M({ map: paint.wood([206, 176, 138], [172, 138, 100], [1.6, 2.6]), roughness: 0.5 }),
      front: new M({ map: paint.wood([214, 188, 152], [186, 154, 116], [3, 3]), roughness: 0.42 }),
      track: new M({ color: 0xc4cacd, metalness: 0.92, roughness: 0.34 }),
      glass: new THREE.MeshPhysicalMaterial({ color: 0xffffff, roughness: 0.04, transparent: true, opacity: 0.16, envMapIntensity: 1.6, side: THREE.DoubleSide, depthWrite: false })
    };
    this.shadowMap = paint.contactShadow();
    this.glowMap = paint.glow();
  }

  /* ---- The room: walls, windows, cupboards, a second bench ---- */
  surroundings() {
    const M = THREE.MeshStandardMaterial, room = this.room;
    const add = (geometry, material, x, y, z, turn = 0) => { const mesh = new THREE.Mesh(geometry, material); mesh.position.set(x, y, z); mesh.rotation.y = turn; room.add(mesh); return mesh; };
    const box = (w, h, d) => new THREE.BoxGeometry(w, h, d);
    const wall = new M({ map: paint.plaster([226, 228, 220], [5, 3]), roughness: 0.95 }), lower = new M({ color: 0x9fb9b4, roughness: 0.8 });
    const oak = new M({ map: paint.wood([205, 168, 124], [158, 116, 76], [2, 1], 128), roughness: 0.6 }), front = new M({ color: 0xdfe3de, roughness: 0.55 }), dark = new M({ color: 0x2b3236, roughness: 0.5 });
    const floor = add(new THREE.PlaneGeometry(14, 14), new M({ map: paint.floorTiles([20, 20]), roughness: 0.42 }), 0, FLOOR, 0); floor.rotation.x = -Math.PI / 2;
    const ceiling = add(new THREE.PlaneGeometry(14, 14), new M({ color: 0xeff0ea, roughness: 1 }), 0, 2.25, 0); ceiling.rotation.x = Math.PI / 2;
    add(new THREE.PlaneGeometry(14, 3.2), wall, 0, 0.66, -3.4);
    add(new THREE.PlaneGeometry(14, 1.0), lower, 0, FLOOR + 0.5, -3.39);
    add(new THREE.PlaneGeometry(14, 3.2), wall, -4.2, 0.66, 0, Math.PI / 2); add(new THREE.PlaneGeometry(14, 3.2), wall, 4.4, 0.66, 0, -Math.PI / 2);
    add(new THREE.PlaneGeometry(14, 3.2), wall, 0, 0.66, 4.6, Math.PI);

    // Daylight comes through windows on the left. Their glass is simply bright: it lights the metal through its reflection.
    this.sky = new THREE.MeshBasicMaterial({ color: 0xffffff });
    const frame = new M({ color: 0xf4f5f1, roughness: 0.4 });
    for (const z of [-2.35, -0.75, 0.85, 2.45]) {
      add(new THREE.PlaneGeometry(1.3, 1.65), this.sky, -4.18, 0.86, z, Math.PI / 2);
      for (const dz of [-0.66, 0, 0.66]) add(box(0.06, 1.75, dz ? 0.07 : 0.04), frame, -4.16, 0.86, z + dz);
      for (const y of [0.0, 0.62, 1.71]) add(box(0.06, 0.06, 1.38), frame, -4.16, y, z);
      add(box(0.24, 0.04, 1.46), frame, -4.1, -0.03, z);
    }
    // One window in the back wall gives the picture depth.
    add(new THREE.PlaneGeometry(1.25, 1.5), this.sky, -2.75, 0.98, -3.38);
    for (const dx of [-0.64, 0, 0.64]) add(box(dx ? 0.07 : 0.04, 1.6, 0.06), frame, -2.75 + dx, 0.98, -3.36);
    for (const y of [0.21, 0.72, 1.76]) add(box(1.35, 0.06, 0.06), frame, -2.75, y, -3.36);

    // Counter, wall cupboards and what stands on them.
    add(box(5.4, 0.82, 0.55), front, 1.05, FLOOR + 0.43, -3.1); add(box(5.5, 0.045, 0.62), dark, 1.05, FLOOR + 0.87, -3.08);
    for (let i = 0; i < 9; i++) { add(box(0.012, 0.74, 0.01), dark, -1.35 + i * 0.6, FLOOR + 0.43, -2.82); add(box(0.12, 0.015, 0.02), dark, -1.05 + i * 0.6, FLOOR + 0.72, -2.81); }
    add(box(2.5, 0.8, 0.34), oak, 2.55, 1.18, -3.2); add(box(2.38, 0.68, 0.02), new M({ color: 0x3c4a4e, roughness: 0.12, metalness: 0.2 }), 2.55, 1.18, -3.02);
    for (let i = 0; i < 5; i++) add(box(0.035, 0.76, 0.03), oak, 1.35 + i * 0.6, 1.18, -3.01);
    const board = new M({ color: 0xf6f8f6, roughness: 0.22 });
    add(box(2.35, 1.12, 0.05), new M({ color: 0xaab3b5, metalness: 0.8, roughness: 0.4 }), -0.45, 0.98, -3.37); add(box(2.27, 1.04, 0.05), board, -0.45, 0.98, -3.355);
    this.boardFace = add(new THREE.PlaneGeometry(2.27, 1.04), new M({ map: boardDrawing(), roughness: 0.3 }), -0.45, 0.98, -3.325);

    // Instruments and glassware on the counter: only shapes and colours are left of them after the blur.
    const top = FLOOR + 0.895, glassware = new M({ color: 0xbfe0dc, roughness: 0.1, metalness: 0.1 }), teal = new M({ color: 0x0f7a74, roughness: 0.4 }), amber = new M({ color: 0xb06a22, roughness: 0.25 });
    [[-0.9, 0.34, 0.24, 0.3, front], [0.35, 0.3, 0.2, 0.3, teal], [3.05, 0.4, 0.3, 0.32, front]].forEach(([x, w, h, d, m]) => { add(box(w, h, d), m, x, top + h / 2, -3.08); add(box(w * 0.55, h * 0.5, 0.01), dark, x - w * 0.12, top + h * 0.56, -3.08 + d / 2); });
    [[1.0, 0.05, 0.2, glassware], [1.16, 0.035, 0.28, amber], [1.3, 0.06, 0.14, glassware], [2.2, 0.05, 0.24, amber], [2.36, 0.045, 0.17, glassware]].forEach(([x, r, h, m]) => add(new THREE.CylinderGeometry(r, r * 1.1, h, 20), m, x, top + h / 2, -3.05));
    add(new THREE.SphereGeometry(0.15, 28, 20), new M({ color: 0x2f7fa8, roughness: 0.35 }), 1.78, top + 0.22, -3.08); add(new THREE.CylinderGeometry(0.09, 0.11, 0.05, 24), oak, 1.78, top + 0.025, -3.08);

    // The next bench, with stools, in the middle of the room.
    add(box(2.1, 0.05, 0.7), dark, 2.2, -0.05, -1.75); add(box(2.0, 0.84, 0.6), front, 2.2, -0.49, -1.75);
    for (const x of [1.4, 2.1, 2.8]) { add(new THREE.CylinderGeometry(0.16, 0.16, 0.04, 28), oak, x, -0.32, -1.18); add(new THREE.CylinderGeometry(0.02, 0.13, 0.58, 12), dark, x, -0.62, -1.18); }
    add(box(0.3, 0.2, 0.24), teal, 2.75, 0.08, -1.75); add(new THREE.CylinderGeometry(0.012, 0.012, 0.6, 12), new M({ color: 0xcfd4d6, metalness: 1, roughness: 0.3 }), 1.7, 0.27, -1.75);

    // Lamps in the ceiling.
    this.panel = new THREE.MeshBasicMaterial({ color: 0xffffff });
    for (const x of [-2.2, 0.2, 2.6]) for (const z of [-2.2, 0.4]) { const lamp = add(new THREE.PlaneGeometry(1.15, 0.28), this.panel, x, 2.24, z); lamp.rotation.x = Math.PI / 2; }

    this.roomLight = new THREE.HemisphereLight(0xffffff, 0xb9b3a4, 1);
    this.roomSun = new THREE.DirectionalLight(0xfff1d8, 1); this.roomSun.position.set(-4, 2.6, 1.2);
    room.add(this.roomLight, this.roomSun);

    // Two small targets for the blur.
    const target = (samples) => new THREE.WebGLRenderTarget(4, 4, { type: THREE.HalfFloatType, depthBuffer: true, samples });
    this.roomTargets = [target(4), target(0)];
    const shader = (code) => new THREE.ShaderMaterial({ depthTest: false, depthWrite: false, uniforms: { map: { value: null }, step: { value: new THREE.Vector2() } }, vertexShader: "varying vec2 at; void main(){ at = uv; gl_Position = vec4(position.xy, 1.0, 1.0); }", fragmentShader: "uniform sampler2D map; uniform vec2 step; varying vec2 at;\n" + code });
    this.blur = new FullScreenQuad(shader("void main(){ vec3 sum = texture2D(map, at).rgb * 0.196; float w[4]; w[0]=0.175; w[1]=0.121; w[2]=0.066; w[3]=0.04; for(int i=0;i<4;i++){ vec2 o = step * (float(i)*2.0+1.5); sum += (texture2D(map, at+o).rgb + texture2D(map, at-o).rgb) * w[i]; } gl_FragColor = vec4(sum, 1.0); }"));
    this.backdrop = new FullScreenQuad(shader("void main(){ gl_FragColor = vec4(texture2D(map, at).rgb, 1.0);\n#include <tonemapping_fragment>\n#include <colorspace_fragment>\n}"));
  }

  /* ---- The bench in front ---- */
  bench() {
    const { width, depth } = BENCH, surface = paint.resin([3, 1]);
    this.benchTop = new THREE.Mesh(new RoundedBoxGeometry(width, 0.032, depth, 3, 0.006), new THREE.MeshStandardMaterial({ ...surface, roughness: 0.82, metalness: 0 }));
    this.benchTop.position.y = -0.016; this.benchTop.receiveShadow = true;
    const body = new THREE.Mesh(new THREE.BoxGeometry(width - 0.12, 0.8, depth - 0.12), this.mat.front); body.position.y = -0.46;
    const seams = [];
    for (let i = 1; i < 4; i++) seams.push(new THREE.BoxGeometry(0.004, 0.7, 0.002).translate(-width / 2 + i * width / 4, -0.42, depth / 2 - 0.0595));
    for (let i = 0; i < 4; i++) seams.push(new THREE.BoxGeometry(0.11, 0.01, 0.014).translate(-width / 2 + (i + 0.5) * width / 4, -0.13, depth / 2 - 0.052));
    const lines = new THREE.Mesh(mergeGeometries(seams), this.mat.darkSteel);
    body.receiveShadow = true;
    this.scene.add(this.benchTop, body, lines);
  }

  lights() {
    const sun = this.sun = new THREE.DirectionalLight(0xfff0d6, 2.6);
    sun.position.set(-1.5, 2.3, 1.25);
    sun.castShadow = true; sun.shadow.mapSize.set(2048, 2048); sun.shadow.bias = -0.0002; sun.shadow.normalBias = 0.004; sun.shadow.radius = 7;
    Object.assign(sun.shadow.camera, { left: -1.45, right: 1.45, top: 1.7, bottom: -1.0, near: 0.4, far: 6 });
    this.fill = new THREE.DirectionalLight(0xdfeaff, 0.5); this.fill.position.set(2.2, 1.8, 2);
    // The bars of the window stand between the sun and the bench, so the daylight lies on it in panes.
    const bars = []; for (let i = -2; i <= 2; i++) bars.push(new THREE.BoxGeometry(0.02, 3, 0.022).translate(0, 0, i * 0.56)); for (let i = -2; i <= 2; i++) bars.push(new THREE.BoxGeometry(0.02, 0.022, 3).translate(0, i * 0.7, 0));
    this.window = new THREE.Mesh(mergeGeometries(bars), new THREE.MeshBasicMaterial({ colorWrite: false, depthWrite: false })); this.window.castShadow = true;
    this.window.position.set(-1.34, 1.35, 0.75);
    this.scene.add(sun, sun.target, this.fill, this.window);
    this.notebook();
  }

  /** An open notebook and a pencil at the back of the bench: somebody works here. */
  notebook() {
    const page = paint.drawing(512, 360, (ctx) => {
      ctx.fillStyle = "#f7f4ea"; ctx.fillRect(0, 0, 512, 360); ctx.strokeStyle = "rgba(60,120,170,.28)"; ctx.lineWidth = 1;
      for (let i = 0; i < 512; i += 16) { ctx.beginPath(); ctx.moveTo(i, 0); ctx.lineTo(i, 360); ctx.stroke(); if (i < 360) { ctx.beginPath(); ctx.moveTo(0, i); ctx.lineTo(512, i); ctx.stroke(); } }
      const fold = ctx.createLinearGradient(216, 0, 296, 0); fold.addColorStop(0, "rgba(0,0,0,0)"); fold.addColorStop(0.5, "rgba(0,0,0,.28)"); fold.addColorStop(1, "rgba(0,0,0,0)"); ctx.fillStyle = fold; ctx.fillRect(216, 0, 80, 360);
      ctx.strokeStyle = "#33506b"; ctx.lineWidth = 2; ctx.strokeRect(300, 60, 170, 130); for (let i = 1; i < 5; i++) { ctx.beginPath(); ctx.moveTo(300, 60 + i * 26); ctx.lineTo(470, 60 + i * 26); ctx.stroke(); } ctx.beginPath(); ctx.moveTo(385, 60); ctx.lineTo(385, 190); ctx.stroke();
      ctx.beginPath(); ctx.moveTo(40, 60); ctx.lineTo(40, 220); ctx.lineTo(200, 220); ctx.moveTo(40, 220); ctx.lineTo(180, 90); ctx.stroke();
    }), book = new THREE.Group();
    const cover = new THREE.Mesh(new RoundedBoxGeometry(0.31, 0.004, 0.22, 2, 0.002), this.mat.teal), paper = new THREE.Mesh(new RoundedBoxGeometry(0.3, 0.007, 0.21, 2, 0.003), this.mat.white), top = new THREE.Mesh(new THREE.PlaneGeometry(0.296, 0.206), new THREE.MeshStandardMaterial({ map: page, roughness: 0.9 }));
    cover.position.y = 0.002; paper.position.y = 0.0075; top.position.y = 0.0112; top.rotation.x = -Math.PI / 2;
    const pencil = new THREE.Mesh(mergeGeometries([new THREE.CylinderGeometry(0.0036, 0.0036, 0.15, 6).toNonIndexed(), new THREE.ConeGeometry(0.0036, 0.014, 6).translate(0, 0.082, 0).toNonIndexed()]), new THREE.MeshStandardMaterial({ color: 0xd9a320, roughness: 0.4 }));
    pencil.rotation.set(Math.PI / 2, 0, 0.7); pencil.position.set(0.05, 0.0148, 0.02);
    book.add(cover, paper, top, pencil); book.traverse((x) => { x.castShadow = x.receiveShadow = true; });
    this.book = book; book.position.set(-0.83, 0, 0.2); book.rotation.y = 0.24; this.scene.add(book);
  }

  /** "day", "evening" (dark theme) or "dim" (for the light experiment: the beam must be the brightest thing in the room). */
  setLight(mood) {
    const [sky, panel, hemi, sun, fill, env, exposure, roomSun] = {
      day: [[4.4, 4.9, 5.4], [4.2, 4.1, 3.8], 2.3, 5.2, 0.35, 0.8, 0.92, 2.6],
      evening: [[0.10, 0.18, 0.34], [4.2, 3.6, 2.7], 0.75, 3.0, 0.35, 0.62, 0.95, 0.3],
      dim: [[0.10, 0.17, 0.30], [0.9, 0.8, 0.62], 0.22, 0.55, 0.3, 0.55, 1.05, 0.08]
    }[mood];
    this.mood = mood;
    this.sky.color.setRGB(...sky); this.panel.color.setRGB(...panel);
    this.roomLight.intensity = hemi; this.roomSun.intensity = roomSun; this.sun.intensity = sun; this.fill.intensity = fill;
    // In the evening the light comes from the lamps above, not through the window.
    this.window.visible = mood === "day"; this.sun.position.set(...(mood === "day" ? [-1.75, 2.0, 1.15] : [-0.7, 2.3, 0.9]));
    this.sun.color.set(mood === "day" ? 0xfff0d6 : 0xffe4bd);
    this.renderer.toneMappingExposure = exposure;
    // The apparatus reflects this very room, so metal looks like metal.
    this.environment?.dispose();
    const maker = new THREE.PMREMGenerator(this.renderer);
    this.renderer.autoClear = true;
    this.environment = maker.fromScene(this.room, 0.02, 0.1, 20, { size: 256, position: new THREE.Vector3(0, 0.5, 0.3) });
    this.renderer.autoClear = false;
    maker.dispose();
    this.scene.environment = this.environment.texture;
    this.scene.environmentIntensity = env * (mood === "day" ? 1 : 1.6);
    this.roomDirty = true;
  }

  /* ---- Camera ---- */
  look({ from, at, near = 0.4, far = 3.2, wide = 1 }) {
    this.view = { from: new THREE.Vector3(...from), at: new THREE.Vector3(...at), wide };
    this.controls.minDistance = near; this.controls.maxDistance = far;
    this.home(false);
  }
  /** Back to the first view. A narrow window looks from further away, so the whole apparatus stays in it. */
  home(smooth = true) {
    const back = Math.max(1, this.view.wide * 1.42 / this.camera.aspect), goal = this.view.at.clone().add(this.view.from.clone().sub(this.view.at).multiplyScalar(back));
    this.controls.maxDistance = Math.max(this.controls.maxDistance, goal.distanceTo(this.view.at));
    if (!smooth || matchMedia("(prefers-reduced-motion: reduce)").matches) { this.camera.position.copy(goal); this.controls.target.copy(this.view.at); this.controls.update(); return; }
    const start = this.camera.position.clone(), startAt = this.controls.target.clone(); let t = 0;
    const move = (dt) => { t = Math.min(1, t + dt * 1.6); const e = t * t * (3 - 2 * t); this.camera.position.lerpVectors(start, goal, e); this.controls.target.lerpVectors(startAt, this.view.at, e); if (t === 1) this.updates.delete(move); };
    this.updates.add(move);
  }
  zoom(factor) { const offset = this.camera.position.clone().sub(this.controls.target); offset.setLength(THREE.MathUtils.clamp(offset.length() * factor, this.controls.minDistance, this.controls.maxDistance)); this.camera.position.copy(this.controls.target).add(offset); }

  resize() {
    const { clientWidth: width, clientHeight: height } = this.host;
    if (!width || !height) return;
    this.renderer.setPixelRatio(Math.min(devicePixelRatio, 1.75) * this.quality);
    this.renderer.setSize(width, height);
    this.camera.aspect = width / height; this.camera.updateProjectionMatrix();
    const small = 440; for (const target of this.roomTargets) target.setSize(Math.round(small * this.camera.aspect), small);
    if (this.view) this.home(false);
    this.roomDirty = true;
  }

  /* ---- Things that can be touched ---- */
  /** options: { part (name for the pointer), drag(point, event), start, end, press } */
  touch(object, options) { object.traverse((child) => { if (child.isMesh) child.userData.touch = options; }); this.pickers.push(object); }
  find(event) {
    const box = this.renderer.domElement.getBoundingClientRect();
    this.pointer.set((event.clientX - box.left) / box.width * 2 - 1, 1 - (event.clientY - box.top) / box.height * 2);
    this.ray.setFromCamera(this.pointer, this.camera);
    return this.ray.intersectObjects(this.pickers, true).find((hit) => hit.object.userData.touch)?.object.userData.touch ?? null;
  }
  /** The point under the pointer on a plane, for dragging. */
  onPlane(normal, through) { const point = new THREE.Vector3(); return this.ray.ray.intersectPlane(new THREE.Plane().setFromNormalAndCoplanarPoint(normal, through), point); }
  input() {
    const canvas = this.renderer.domElement; let held = null, moved = 0;
    canvas.style.touchAction = "none";
    canvas.addEventListener("pointerdown", (event) => {
      const found = this.find(event); moved = 0;
      if (!found || !(found.drag || found.press)) return;
      held = found; this.controls.enabled = false; canvas.setPointerCapture(event.pointerId); found.start?.(event);
    }, true);
    canvas.addEventListener("pointermove", (event) => {
      if (held) { moved += Math.abs(event.movementX) + Math.abs(event.movementY); if (held.drag && moved > 2) { this.find(event); held.drag(event); } return; }
      if (event.buttons) return;
      const found = this.find(event); canvas.style.cursor = found?.drag ? "grab" : found?.press ? "pointer" : "";
      this.onHover?.(found?.part ?? null, event);
    });
    const release = (event) => { if (!held) return; const last = held; held = null; this.controls.enabled = true; if (event.type === "pointerup" && moved <= 4 && last.press) last.press(event); else last.end?.(event); };
    canvas.addEventListener("pointerup", release); canvas.addEventListener("pointercancel", release);
    canvas.addEventListener("pointerleave", (event) => this.onHover?.(null, event));
  }

  /* ---- Drawing ---- */
  frame() {
    const dt = Math.min(this.clock.getDelta(), 0.1);
    for (const update of this.updates) update(dt);
    this.controls.update();
    this.measureSpeed(dt);
    this.render();
  }
  render() {
    const { renderer } = this, [first, second] = this.roomTargets;
    // The room behind changes only when the camera moves.
    const view = this.camera.matrixWorld.elements.map((x) => x.toFixed(4)).join();
    this.camera.updateMatrixWorld();
    if (this.roomDirty || view !== this.lastView) {
      this.lastView = view; this.roomDirty = false;
      const tone = renderer.toneMapping; renderer.toneMapping = THREE.NoToneMapping;
      renderer.setRenderTarget(first); renderer.clear(); renderer.render(this.room, this.camera);
      const uniforms = this.blur.material.uniforms;
      for (const [size, x, y] of [[0.7, 1, 0], [0.7, 0, 1]]) {
        const [from, to] = x ? [first, second] : [second, first];
        uniforms.map.value = from.texture; uniforms.step.value.set(x * size / from.width, y * size / from.height);
        renderer.setRenderTarget(to); this.blur.render(renderer);
      }
      renderer.setRenderTarget(null); renderer.toneMapping = tone;
    }
    renderer.clear();
    this.backdrop.material.uniforms.map.value = first.texture; this.backdrop.render(renderer);
    renderer.render(this.scene, this.camera);
  }
  /** A weak computer gets fewer pixels, then no moving shadows. The physics never depends on this. */
  measureSpeed(dt) {
    if (document.hidden) return;
    this.slow = this.slow * 0.97 + dt * 0.03; this.frames = (this.frames ?? 0) + 1;
    if (this.frames < 90) return;
    if (this.slow > 1 / 32 && this.quality > 0.55) { this.quality -= 0.15; this.frames = 0; this.resize(); this.onSlow?.(this.quality); }
  }
  picture(width, height) {
    const canvas = this.renderer.domElement, { aspect } = this.camera;
    this.renderer.setPixelRatio(1); this.renderer.setSize(width, height, false); this.camera.aspect = width / height; this.camera.updateProjectionMatrix(); this.roomDirty = true;
    this.render(); const data = canvas.toDataURL("image/webp", 0.86);
    this.camera.aspect = aspect; this.resize(); return data;
  }
  dispose() { this.renderer.setAnimationLoop(null); this.observer.disconnect(); this.controls.dispose(); this.environment?.dispose(); this.renderer.dispose(); this.renderer.domElement.remove(); }
}

/** What the last class left on the white board. */
function boardDrawing() {
  return paint.drawing(1024, 470, (ctx) => {
    ctx.fillStyle = "#f4f6f3"; ctx.fillRect(0, 0, 1024, 470);
    ctx.lineWidth = 5; ctx.lineCap = "round"; ctx.strokeStyle = ctx.fillStyle = "#1d4f86"; ctx.font = "italic 700 62px Georgia, serif";
    ctx.fillText("F = m a", 90, 120); ctx.strokeStyle = ctx.fillStyle = "#23614d"; ctx.fillText("V = I R", 90, 230);
    ctx.strokeStyle = ctx.fillStyle = "#8f2f2a"; ctx.fillText("T = 2π √(L/g)", 90, 345);
    ctx.strokeStyle = "#1c2b33"; ctx.beginPath(); ctx.moveTo(600, 80); ctx.lineTo(600, 390); ctx.lineTo(950, 390); ctx.stroke();
    ctx.strokeStyle = "#8f2f2a"; ctx.beginPath(); ctx.moveTo(600, 390); ctx.lineTo(910, 130); ctx.stroke();
    ctx.fillStyle = "#1c2b33"; for (const [x, y] of [[670, 336], [735, 270], [800, 226], [862, 168]]) { ctx.beginPath(); ctx.arc(x, y, 8, 0, 7); ctx.fill(); }
  });
}
