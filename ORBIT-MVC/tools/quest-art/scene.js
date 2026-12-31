// ORBIT Quest artwork: small 3D models rendered once to transparent pictures. See README.md.
import * as THREE from 'three';
import { RoomEnvironment } from 'three/examples/jsm/environments/RoomEnvironment.js';
import { RoundedBoxGeometry } from 'three/examples/jsm/geometries/RoundedBoxGeometry.js';

const renderer = new THREE.WebGLRenderer({ antialias: true, alpha: true, preserveDrawingBuffer: true });
renderer.toneMapping = THREE.NeutralToneMapping;
renderer.toneMappingExposure = 1.05;
const environment = new THREE.PMREMGenerator(renderer).fromScene(new RoomEnvironment(), 0.04).texture;

const gloss = (color, extra = {}) => new THREE.MeshPhysicalMaterial({ color, roughness: 0.28, metalness: 0.05, clearcoat: 1, clearcoatRoughness: 0.15, ...extra });
const metal = (color, roughness = 0.28) => new THREE.MeshStandardMaterial({ color, roughness, metalness: 0.9 });
const mesh = (g, m, x = 0, y = 0, z = 0) => { const o = new THREE.Mesh(g, m); o.position.set(x, y, z); return o; };
const group = (...children) => new THREE.Group().add(...children);
const lathe = (points, segments = 64) => new THREE.LatheGeometry(points.map(([x, y]) => new THREE.Vector2(x, y)), segments);
const extrude = (shape, depth = 0.34, bevel = 0.14) => {
  const g = new THREE.ExtrudeGeometry(shape, { depth, bevelThickness: bevel, bevelSize: bevel, bevelSegments: 6, curveSegments: 32 });
  g.center();
  return g;
};
const starShape = (outer, inner) => {
  const s = new THREE.Shape();
  for (let i = 0; i < 10; i++) {
    const r = i % 2 ? inner : outer, a = Math.PI * (i / 5 + 0.5);
    s[i ? 'lineTo' : 'moveTo'](r * Math.cos(a), r * Math.sin(a));
  }
  return s;
};

/* ---------- Planets ---------- */
let seed = 1;
const hash = (x, y, z) => { const s = Math.sin(x * 127.1 + y * 311.7 + z * 74.7 + seed) * 43758.5453; return s - Math.floor(s); };
const lerp = (a, b, t) => a + (b - a) * t;
function noise(x, y, z) {
  const i = Math.floor(x), j = Math.floor(y), k = Math.floor(z);
  const s = (t) => t * t * (3 - 2 * t), u = s(x - i), v = s(y - j), w = s(z - k);
  const layer = (c) => lerp(lerp(hash(i, j, c), hash(i + 1, j, c), u), lerp(hash(i, j + 1, c), hash(i + 1, j + 1, c), u), v);
  return lerp(layer(k), layer(k + 1), w);
}
const fbm = (x, y, z, octaves = 5) => { let v = 0, a = 0.5; for (let i = 0; i < octaves; i++) { v += a * noise(x, y, z); x *= 2.03; y *= 2.03; z *= 2.03; a *= 0.5; } return v; };

function sphereTexture(paint) {
  const w = 1024, h = 512, c = document.createElement('canvas');
  c.width = w; c.height = h;
  const g = c.getContext('2d'), image = g.createImageData(w, h);
  for (let y = 0; y < h; y++) for (let x = 0; x < w; x++) {
    const lon = (x / w) * Math.PI * 2, lat = (y / h) * Math.PI;
    const p = [-Math.cos(lon) * Math.sin(lat), Math.cos(lat), Math.sin(lon) * Math.sin(lat)];
    image.data.set(paint(p), (y * w + x) * 4);
  }
  g.putImageData(image, 0, 0);
  const t = new THREE.CanvasTexture(c);
  t.colorSpace = THREE.SRGBColorSpace;
  t.anisotropy = 8;
  return t;
}
const rgb = (hex) => [(hex >> 16) & 255, (hex >> 8) & 255, hex & 255];
const mix = (a, b, t) => a.map((v, i) => lerp(v, b[i], Math.min(1, Math.max(0, t))));

function planet({ s, sea, shallow, land, high, air, ring, bits }) {
  seed = s;
  const surface = sphereTexture(([x, y, z]) => {
    const warp = fbm(x * 2 + 9, y * 2, z * 2, 3);
    const n = fbm(x * 1.7 + warp * 1.6, y * 1.7 + warp * 1.6, z * 1.7 + warp * 1.6, 6);
    const detail = fbm(x * 14, y * 14, z * 14, 3);
    let colour = n < 0.5 ? mix(rgb(sea), rgb(shallow), (n - 0.4) / 0.1) : mix(rgb(land), rgb(high), (n - 0.54) / 0.12 + (detail - 0.45));
    if (Math.abs(y) > 0.86 + detail * 0.12) colour = [240, 249, 250];
    return [...colour, 255];
  });
  const clouds = sphereTexture(([x, y, z]) => {
    const swirl = fbm(x * 2.5, y * 2.5, z * 2.5, 3) * 3;
    const d = fbm(x * 3 + swirl, y * 6 + swirl, z * 3 + swirl, 5);
    return [255, 255, 255, Math.max(0, Math.min(1, (d - 0.55) * 4.2)) * 205];
  });
  const atmosphere = mesh(new THREE.SphereGeometry(1.1, 96, 64), new THREE.ShaderMaterial({
    side: THREE.BackSide, transparent: true, depthWrite: false, uniforms: { c: { value: new THREE.Color(air) } },
    vertexShader: 'varying vec3 n, v; void main(){ n=normalize(normalMatrix*normal); vec4 p=modelViewMatrix*vec4(position,1.); v=-p.xyz; gl_Position=projectionMatrix*p; }',
    fragmentShader: 'uniform vec3 c; varying vec3 n, v; void main(){ float d=max(dot(-n,normalize(v)),0.); gl_FragColor=vec4(c, pow(smoothstep(0.,.45,d),2.)*.85); }'
  }));
  const body = group(
    mesh(new THREE.SphereGeometry(1, 128, 96), new THREE.MeshStandardMaterial({ map: surface, roughness: 0.62 })),
    mesh(new THREE.SphereGeometry(1.015, 128, 96), new THREE.MeshStandardMaterial({ map: clouds, transparent: true, roughness: 1, depthWrite: false })),
    atmosphere);
  body.rotation.set(0.35, s, 0.15);
  const orbit = group(mesh(new THREE.TorusGeometry(1.42, 0.028, 12, 160), gloss(ring, { emissive: ring, emissiveIntensity: 0.25 })));
  orbit.children[0].rotation.x = Math.PI / 2;
  bits(orbit);
  orbit.rotation.set(0.36, 0, -0.26);
  const whole = group(body, orbit);
  whole.userData = { surface, clouds, body };
  return whole;
}
const around = (angle) => [Math.cos(angle) * 1.42, 0, Math.sin(angle) * 1.42];
function letterCube(letter, colour) {
  const c = document.createElement('canvas');
  c.width = c.height = 128;
  const g = c.getContext('2d');
  g.fillStyle = '#fff'; g.fillRect(0, 0, 128, 128);
  g.fillStyle = colour; g.font = '800 92px Arial'; g.textAlign = 'center'; g.textBaseline = 'middle'; g.fillText(letter, 64, 70);
  const t = new THREE.CanvasTexture(c);
  t.colorSpace = THREE.SRGBColorSpace;
  return mesh(new RoundedBoxGeometry(0.27, 0.27, 0.27, 4, 0.05), gloss(0xffffff, { map: t }));
}

/* ---------- The ship: a friendly rocket. Upgrades add parts, rewards change the paint. ---------- */
function ship(paint, parts) {
  const white = gloss(0xf4fbfc), accent = gloss(paint), chrome = metal(0xcfe3e8, 0.18), dark = metal(0x23404c, 0.35);
  const g = group(
    mesh(lathe([[0.001, -1.05], [0.42, -1.02], [0.6, -0.65], [0.66, -0.1], [0.6, 0.45], [0.48, 0.8]]), white),
    mesh(lathe([[0.485, 0.79], [0.36, 1.08], [0.2, 1.3], [0.08, 1.4], [0.001, 1.43]]), accent));
  for (const [r, y, m] of [[0.485, 0.8, chrome], [0.6, -0.65, accent], [0.43, -1.02, chrome]]) {
    const band = mesh(new THREE.TorusGeometry(r, 0.035, 16, 64), m, 0, y);
    band.rotation.x = Math.PI / 2;
    g.add(band);
  }
  g.add(mesh(lathe([[0.3, -1.04], [0.26, -1.16], [0.36, -1.34], [0.3, -1.34], [0.22, -1.18]]), dark));
  // Porthole.
  g.add(mesh(new THREE.TorusGeometry(0.27, 0.06, 20, 64), chrome, 0, 0.14, 0.65));
  const glass = mesh(new THREE.SphereGeometry(0.26, 48, 32), gloss(0x0b3b48, { emissive: 0x0e8f98, emissiveIntensity: 0.55, roughness: 0.05 }), 0, 0.14, 0.62);
  glass.scale.z = 0.35;
  g.add(glass);
  const fin = new THREE.Shape();
  fin.moveTo(0, 0.55); fin.quadraticCurveTo(0.55, 0.2, 0.55, -0.55); fin.quadraticCurveTo(0.3, -0.35, 0, -0.38); fin.lineTo(0, 0.55);
  for (const a of [0, (Math.PI * 2) / 3, (Math.PI * 4) / 3]) {
    const blade = mesh(extrude(fin, 0.07, 0.04), accent);
    blade.position.set(0.82, -0.78, 0);
    const holder = group(blade);
    holder.rotation.y = a + Math.PI / 6 - 0.2;
    g.add(holder);
  }
  const flame = (color, r, len, y, x = 0, opacity = 1) => {
    const f = mesh(lathe([[0.001, -len], [r * 0.45, -len * 0.7], [r, -len * 0.28], [r * 0.75, -0.02], [0.001, 0]], 32),
      new THREE.MeshBasicMaterial({ color, transparent: opacity < 1, opacity, toneMapped: false }), x, y);
    g.add(f);
  };
  flame(0xffa63d, 0.27, 0.95, -1.33, 0, 0.82);
  flame(0xfff0a8, 0.15, 0.6, -1.32);
  if (parts & 1) for (const s of [-1, 1]) {
    g.add(mesh(new THREE.CylinderGeometry(0.035, 0.035, 0.45, 12), chrome, s * 0.82, 0.12).rotateZ(Math.PI / 2));
    g.add(mesh(new RoundedBoxGeometry(0.62, 0.4, 0.06, 3, 0.02), gloss(0x2456a6, { metalness: 0.5 }), s * 1.3, 0.12));
    for (let i = -1; i <= 1; i++) g.add(mesh(new THREE.BoxGeometry(0.018, 0.36, 0.07), chrome, s * 1.3 + i * 0.18, 0.12));
  }
  if (parts & 2) {
    const halo = mesh(new THREE.TorusGeometry(0.98, 0.045, 16, 120), gloss(0x20d5cf, { emissive: 0x20d5cf, emissiveIntensity: 0.7 }), 0, -0.4);
    halo.rotation.set(Math.PI / 2 - 0.25, 0.22, 0);
    g.add(halo);
  }
  if (parts & 4) for (const s of [-1, 1]) {
    g.add(mesh(new THREE.CapsuleGeometry(0.16, 0.62, 8, 24), white, s * 0.72, -0.5, 0.18));
    g.add(mesh(new THREE.SphereGeometry(0.165, 32, 16, 0, Math.PI * 2, 0, Math.PI / 2), accent, s * 0.72, -0.18, 0.18));
    flame(0xffb34d, 0.13, 0.5, -0.95, s * 0.72);
  }
  g.rotation.set(0.05, -0.32, -0.62);
  return g;
}

/* ---------- Reward icons and picture words ---------- */
const gold = () => gloss(0xffc21a, { metalness: 0.35, roughness: 0.3, emissive: 0xb86a00, emissiveIntensity: 0.28 });
function medal(colour, locked) {
  const face = locked ? metal(0xaebcc4, 0.4) : gold();
  const disc = mesh(new THREE.CylinderGeometry(0.82, 0.82, 0.18, 64), face, 0, -0.2).rotateX(Math.PI / 2);
  const inner = mesh(new THREE.CylinderGeometry(0.6, 0.6, 0.22, 64), gloss(locked ? 0x8798a1 : colour), 0, -0.2).rotateX(Math.PI / 2);
  const rim = mesh(new THREE.TorusGeometry(0.82, 0.07, 16, 80), face, 0, -0.2);
  const star = mesh(extrude(starShape(0.38, 0.18), 0.06, 0.05), face, 0, -0.2, 0.16);
  const g = group(disc, inner, rim, star);
  for (const s of [-1, 1]) g.add(mesh(new RoundedBoxGeometry(0.36, 0.9, 0.08, 3, 0.03), gloss(locked ? 0x9fb0b8 : colour), s * 0.27, 0.72, -0.12).rotateZ(s * 0.4));
  g.rotation.y = -0.18;
  return g;
}
const icons = {
  star: () => group(mesh(extrude(starShape(1, 0.52), 0.24, 0.16), gold())).rotateY(-0.25),
  flame: () => group(
    mesh(lathe([[0.001, -1], [0.55, -0.85], [0.72, -0.4], [0.58, 0.12], [0.26, 0.55], [0.1, 0.85], [0.001, 1.1]]), gloss(0xff7a1a, { emissive: 0xff5200, emissiveIntensity: 0.35 })),
    mesh(lathe([[0.001, -0.8], [0.34, -0.66], [0.4, -0.36], [0.24, 0], [0.001, 0.35]]), gloss(0xffd34d, { emissive: 0xffb000, emissiveIntensity: 0.5 }), 0, -0.02, 0.42)).rotateZ(-0.08),
  heart: () => {
    const s = new THREE.Shape();
    s.moveTo(0, -0.95); s.bezierCurveTo(-1.5, 0.05, -1.05, 1.15, 0, 0.45); s.bezierCurveTo(1.05, 1.15, 1.5, 0.05, 0, -0.95);
    return group(mesh(extrude(s, 0.2, 0.22), gloss(0xff4d6d))).rotateY(-0.2);
  },
  bolt: () => {
    const s = new THREE.Shape([[0.25, 1], [-0.55, -0.1], [-0.05, -0.1], [-0.25, -1], [0.6, 0.2], [0.08, 0.2]].map(([x, y]) => new THREE.Vector2(x, y)));
    return group(mesh(extrude(s, 0.2, 0.12), gloss(0x20d5cf, { emissive: 0x0a8f8a, emissiveIntensity: 0.3 }))).rotateY(-0.3);
  },
  trophy: () => {
    const g = group(mesh(lathe([[0.001, -0.05], [0.3, 0.02], [0.6, 0.35], [0.72, 0.95], [0.78, 1], [0.66, 1], [0.001, 0.9]]), gold()),
      mesh(lathe([[0.13, -0.5], [0.1, -0.2], [0.2, 0.02]]), gold()), mesh(lathe([[0.001, -0.85], [0.55, -0.85], [0.5, -0.55], [0.2, -0.5], [0.001, -0.5]]), gloss(0x006b73)));
    for (const s of [-1, 1]) g.add(mesh(new THREE.TorusGeometry(0.3, 0.075, 16, 48), gold(), s * 0.68, 0.6));
    return g.rotateY(-0.2);
  },
  chest: () => {
    const lid = mesh(new THREE.CylinderGeometry(0.6, 0.6, 1.7, 48, 1, false, 0, Math.PI), gloss(0x0a8f96), 0, 0.12).rotateZ(Math.PI / 2);
    const g = group(mesh(new RoundedBoxGeometry(1.7, 0.85, 1.2, 4, 0.08), gloss(0x006b73), 0, -0.35), lid,
      mesh(new RoundedBoxGeometry(0.34, 0.42, 0.14, 3, 0.04), gold(), 0, 0.06, 0.62));
    for (const x of [-0.6, 0.6]) g.add(mesh(new THREE.BoxGeometry(0.14, 0.88, 1.24), gold(), x, -0.35), mesh(new THREE.TorusGeometry(0.61, 0.05, 8, 40, Math.PI), gold(), x, 0.12).rotateY(Math.PI / 2));
    return g.rotateX(0.28).rotateY(-0.5);
  },
  target: () => {
    const g = group();
    [[0.95, 0xff6f61], [0.7, 0xffffff], [0.46, 0xff6f61], [0.22, 0xffffff]].forEach(([r, c], i) => g.add(mesh(new THREE.CylinderGeometry(r, r, 0.2 + i * 0.07, 64), gloss(c)).rotateX(Math.PI / 2)));
    return g.rotateY(-0.35);
  },
  hangar: () => ship(0x006b73, 0),
  sun: () => {
    const g = group(mesh(new THREE.SphereGeometry(0.55, 48, 32), gloss(0xffc21f, { emissive: 0xff9d00, emissiveIntensity: 0.35 })));
    for (let i = 0; i < 9; i++) { const a = (i / 9) * Math.PI * 2; g.add(mesh(new THREE.CapsuleGeometry(0.09, 0.24, 6, 16), gloss(0xffa000), Math.cos(a) * 0.93, Math.sin(a) * 0.93).rotateZ(a - Math.PI / 2)); }
    return g;
  },
  tree: () => {
    const g = group(mesh(new THREE.CylinderGeometry(0.13, 0.2, 0.9, 24), gloss(0x8a5a3b), 0, -0.6));
    for (const [x, y, z, r] of [[0, 0.35, 0, 0.62], [-0.45, 0.05, 0.1, 0.4], [0.46, 0.1, 0.05, 0.42], [0.05, 0.8, 0.05, 0.36]]) g.add(mesh(new THREE.IcosahedronGeometry(r, 3), gloss(0x2fae6b, { roughness: 0.55, clearcoat: 0.3 }), x, y, z));
    return g;
  },
  fish: () => {
    const body = mesh(new THREE.SphereGeometry(0.7, 48, 32), gloss(0xff8a3d));
    body.scale.set(1.2, 0.85, 0.6);
    const g = group(body, mesh(new THREE.ConeGeometry(0.46, 0.62, 32), gloss(0xff6b1f), -1.02, 0).rotateZ(-Math.PI / 2),
      mesh(new THREE.SphereGeometry(0.13, 24, 16), gloss(0xffffff), 0.45, 0.17, 0.36), mesh(new THREE.SphereGeometry(0.065, 16, 12), gloss(0x102f3b), 0.49, 0.17, 0.47));
    return g.rotateY(-0.15);
  },
  moon: () => {
    seed = 5;
    const t = sphereTexture(([x, y, z]) => { const v = 185 + (fbm(x * 4, y * 4, z * 4, 5) - 0.5) * 190; return [v, v + 4, v + 14, 255]; });
    return group(mesh(new THREE.SphereGeometry(0.95, 96, 64), new THREE.MeshStandardMaterial({ map: t, roughness: 0.9 })));
  }
};

const numeria = () => planet({ s: 3.1, sea: 0x0b7f9a, shallow: 0x36c9c6, land: 0xf2a65a, high: 0xc2552f, air: 0xffc58f, ring: 0xffc53d,
  bits: (orbit) => [[0.9, 0xff7a59], [2.2, 0x20d5cf], [4.1, 0xffc53d], [5.4, 0x8b6cf0]].forEach(([a, c]) => orbit.add(mesh(new THREE.OctahedronGeometry(0.16), gloss(c, { flatShading: true }), ...around(a)))) });
const lexia = () => planet({ s: 11.4, sea: 0x4a35ad, shallow: 0x8b6cf0, land: 0x3fcb96, high: 0x17805c, air: 0xcdbbff, ring: 0x20d5cf,
  bits: (orbit) => [['A', 0.75, '#7a52e0'], ['B', 2.1, '#e0522f'], ['C', 4.2, '#0a8a63']].forEach(([l, a, c]) => { const cube = letterCube(l, c); cube.position.set(...around(a)); cube.rotation.set(0.2, -a, 0.15); orbit.add(cube); }) });

const paints = { teal: 0x0a9aa0, coral: 0xff6f55, violet: 0x7c5ce6, gold: 0xf2b21d };
/* ---------- Region landmarks: a small floating island for each region of the path ---------- */
const ball = (r, c, x, y, z = 0) => mesh(new THREE.SphereGeometry(r, 32, 24), gloss(c), x, y, z);
const block = (w, h, d, c, x, y, z = 0, r = 0.05) => mesh(new RoundedBoxGeometry(w, h, d, 3, r), gloss(c), x, y, z);
const pillar = (r1, r2, h, c, x, y, z = 0, sides = 32) => mesh(new THREE.CylinderGeometry(r1, r2, h, sides), gloss(c, { flatShading: sides < 9 }), x, y, z);
const cone = (r, h, c, x, y, z = 0, sides = 32) => mesh(new THREE.ConeGeometry(r, h, sides), gloss(c, { flatShading: sides < 9 }), x, y, z);
const hoop = (r, t, c, x, y, z = 0, arc = Math.PI * 2) => mesh(new THREE.TorusGeometry(r, t, 16, 64, arc), gloss(c), x, y, z);
const bush = (x, z, c = 0x35b877) => ball(0.16, c, x, 0.1, z);
const tree = (x, z, c, size = 1) => {
  const g = group(pillar(0.05, 0.08, 0.5, 0x8a5a3b, 0, 0.25), ball(0.3, c, 0, 0.66, 0), ball(0.2, c, -0.2, 0.5, 0.06), ball(0.2, c, 0.21, 0.52, 0.04));
  g.position.set(x, 0, z);
  g.scale.setScalar(size);
  return g;
};
function island(top, ...props) {
  const rock = mesh(new THREE.ConeGeometry(1.24, 1.05, 9), gloss(0x9a6b55, { flatShading: true, clearcoat: 0.2, roughness: 0.6 }), 0, -0.68);
  rock.rotation.x = Math.PI;
  const g = group(pillar(1.34, 1.24, 0.22, top, 0, -0.08), pillar(1.36, 1.36, 0.06, 0xffffff, 0, 0.0), pillar(1.32, 1.32, 0.08, top, 0, 0.02), rock,
    mesh(new THREE.OctahedronGeometry(0.2), gloss(0x9a6b55, { flatShading: true }), 0.95, -0.95, 0.2), ...props);
  g.rotation.set(0.34, -0.38, 0);
  return g;
}
const at = (o, x, y, z, ry = 0) => { o.position.set(x, y, z); o.rotation.y = ry; return o; };
const landmarks = {
  numbers: () => island(0x5fd08a, at(letterCube('1', '#e0522f'), -0.55, 0.35, 0.2, 0.3), at(letterCube('2', '#0a8a63'), 0.05, 0.35, 0.35, -0.2), at(letterCube('3', '#7a52e0'), -0.25, 0.9, 0.25, 0.1), tree(0.65, -0.35, 0x2fae6b), bush(0.75, 0.5), bush(-0.8, -0.5)),
  addsub: () => island(0x37b7c9, hoop(0.82, 0.13, 0xffb25e, 0, 0.05, 0, Math.PI), block(1.9, 0.09, 0.42, 0xfff1da, 0, 0.9), block(0.46, 0.13, 0.13, 0xff6f55, -0.55, 1.32), block(0.13, 0.46, 0.13, 0xff6f55, -0.55, 1.32), block(0.46, 0.13, 0.13, 0x7c5ce6, 0.55, 1.32), bush(-0.95, 0.4), bush(0.95, 0.4)),
  muldiv: () => island(0x8fc54a, ...[0, 1, 2].flatMap((r) => [0, 1, 2, 3].map((c) => cone(0.09, 0.26, 0xffc93d, -0.85 + c * 0.27, 0.19, -0.1 + r * 0.33))),
    pillar(0.3, 0.3, 0.95, 0xe4574a, 0.6, 0.52, -0.25), at(mesh(new THREE.SphereGeometry(0.31, 32, 16, 0, Math.PI * 2, 0, Math.PI / 2), gloss(0xf4fbfc)), 0.6, 0.99, -0.25), tree(-0.7, -0.6, 0x2fae6b, 0.8)),
  fractions: () => island(0x55c98c, block(1.0, 0.95, 0.5, 0x8d9aa8, -0.2, 0.5, -0.45, 0.14), block(0.46, 0.98, 0.1, 0x6fd8f5, -0.2, 0.5, -0.17), pillar(0.62, 0.62, 0.09, 0x6fd8f5, -0.2, 0.1, 0.35),
    ball(0.11, 0xe9fbff, -0.38, 0.15, 0.02), ball(0.13, 0xe9fbff, -0.05, 0.14, 0.05), tree(0.75, 0.05, 0x2fae6b, 0.85), bush(-0.95, 0.35)),
  ratios: () => island(0x3fa9d6, pillar(0.2, 0.32, 1.15, 0xf4fbfc, -0.4, 0.63), pillar(0.25, 0.27, 0.22, 0xe4574a, -0.4, 0.55), pillar(0.23, 0.23, 0.24, 0xffd34d, -0.4, 1.33), cone(0.3, 0.3, 0xe4574a, -0.4, 1.6),
    block(0.4, 0.4, 0.4, 0xc88a4e, 0.45, 0.26, 0.1), block(0.4, 0.4, 0.4, 0xd99c5c, 0.88, 0.26, -0.25), block(0.28, 0.28, 0.28, 0xc88a4e, 0.6, 0.6, -0.05), block(0.7, 0.1, 0.35, 0x8a5a3b, 0.35, 0.1, 0.75)),
  algebra: () => island(0x6c7fd8, pillar(0.62, 0.66, 0.6, 0xf4fbfc, -0.1, 0.36), at(mesh(new THREE.SphereGeometry(0.62, 48, 24, 0, Math.PI * 2, 0, Math.PI / 2), gloss(0x0a9aa0)), -0.1, 0.66, 0),
    at(pillar(0.11, 0.15, 0.8, 0xffc53d, 0, 0), 0.2, 1.12, 0.3).rotateZ(-0.75).rotateX(0.35), at(letterCube('x', '#4a35ad'), 0.8, 0.3, 0.45, -0.4), bush(-0.95, 0.4)),
  geometry: () => island(0x9bd3c4, block(0.5, 0.75, 0.5, 0x7c5ce6, -0.6, 0.43, -0.1), cone(0.36, 0.42, 0xff6f55, -0.6, 1.0, -0.1, 4), pillar(0.24, 0.24, 1.0, 0x20b8c4, 0, 0.55, -0.4), ball(0.26, 0xffc53d, 0, 1.3, -0.4),
    cone(0.34, 0.8, 0x2fae6b, 0.62, 0.46, -0.1), hoop(0.22, 0.09, 0xff6f91, 0.1, 0.3, 0.55), block(0.34, 0.34, 0.34, 0x4a90e2, 0.75, 0.23, 0.55)),
  alphabet: () => island(0x57c97d, tree(0, -0.3, 0x2f9e68, 1.5), at(letterCube('A', '#e0522f'), -0.6, 0.25, 0.45, 0.35), at(letterCube('B', '#0a8a63'), -0.15, 0.25, 0.65, -0.2), at(letterCube('C', '#7a52e0'), 0.55, 0.25, 0.4, 0.2), tree(0.85, -0.4, 0x46c27f, 0.7)),
  vocabulary: () => island(0x7ecb5a, ...[[-0.6, -0.2], [0.35, -0.5], [0.55, 0.35]].map(([x, z]) => tree(x, z, 0x2fae6b)),
    ...[[-0.7, 0.7, 0.05], [-0.45, 0.58, 0.02], [0.28, 0.72, -0.22], [0.5, 0.56, -0.24], [0.45, 0.68, 0.62], [0.68, 0.55, 0.6]].map(([x, y, z]) => ball(0.085, 0xff4d5e, x, y, z)), block(0.42, 0.24, 0.32, 0xc88a4e, -0.3, 0.19, 0.6)),
  sentences: () => island(0x45b9d8, ...[0, 1, 2, 3, 4].map((i) => block(0.36, 0.14, 0.55, [0xff6f55, 0xffc53d, 0x2fae6b, 0x4a90e2, 0x7c5ce6][i], -0.8 + i * 0.4, 0.3 + Math.sin((i + 0.5) / 5 * Math.PI) * 0.55, 0.1)),
    pillar(0.14, 0.18, 0.7, 0xf4fbfc, -1.0, 0.36, 0.1), pillar(0.14, 0.18, 0.7, 0xf4fbfc, 1.0, 0.36, 0.1), bush(-0.5, -0.7), bush(0.5, 0.75)),
  grammar: () => island(0x6fbf73, block(1.0, 0.62, 0.55, 0xc9bdf0, 0, 0.36, -0.2), ...[-0.62, 0.62].flatMap((x) => [pillar(0.25, 0.27, 1.05, 0xe4dcff, x, 0.57, -0.2), cone(0.34, 0.5, 0x7c5ce6, x, 1.34, -0.2)]),
    pillar(0.21, 0.21, 0.55, 0xe4dcff, 0, 0.9, -0.25), cone(0.29, 0.42, 0xff6f55, 0, 1.38, -0.25), block(0.3, 0.38, 0.06, 0x6b4a3a, 0, 0.24, 0.09), bush(-0.85, 0.5), bush(0.85, 0.5)),
  reading: () => island(0x5bc8a8, ...[-1, 1].flatMap((side) => [at(block(0.86, 0.1, 1.05, 0x0a7c86, side * 0.43, 0.42), side * 0.43, 0.42, 0).rotateZ(side * 0.24),
      at(block(0.78, 0.09, 0.96, 0xfffaf0, side * 0.4, 0.52), side * 0.4, 0.52, 0).rotateZ(side * 0.24),
      ...[0, 1, 2].map((i) => at(block(0.5, 0.012, 0.07, 0xb9c7cc, 0, 0), side * 0.4, 0.578, -0.24 + i * 0.24).rotateZ(side * 0.24))]), pillar(0.18, 0.26, 0.34, 0xc88a4e, 0, 0.22), tree(0.95, -0.45, 0x2fae6b, 0.7)),
  listening: () => island(0xf2d28b, pillar(1.0, 1.0, 0.05, 0x55cde8, 0.15, 0.07, 0.15), at(mesh(lathe([[0.001, 0], [0.55, 0.12], [0.46, 0.34], [0.24, 0.56], [0.08, 0.72], [0.001, 0.8]], 14), gloss(0xff9bb0, { flatShading: true })), -0.2, 0.14, 0.1),
    hoop(0.3, 0.035, 0x7c5ce6, 0.35, 0.95, 0, Math.PI * 0.6).rotateZ(-0.9), hoop(0.52, 0.035, 0x7c5ce6, 0.35, 0.95, 0, Math.PI * 0.6).rotateZ(-0.9), ball(0.1, 0xffffff, 0.75, 0.2, 0.5), bush(-0.95, -0.35, 0x2fae6b)),
  spelling: () => island(0x8ccf5f, ...[[0.42, 0.14], [0.55, 0.34], [0.55, 0.55], [0.42, 0.76], [0.25, 0.94]].map(([r, y], i) => at(hoop(r, 0.14, i % 2 ? 0xf2a11d : 0xffc53d, 0, 0), -0.2, y, 0).rotateX(Math.PI / 2)),
    ball(0.13, 0x6b4a3a, -0.2, 0.42, 0.62), ...[[0.72, 0.9, 0.3], [0.55, 1.4, 0.2], [-0.95, 1.05, 0.3]].flatMap(([x, y, z]) => [ball(0.12, 0xffd34d, x, y, z), ball(0.07, 0x23404c, x + 0.11, y, z), ball(0.08, 0xeaf7ff, x - 0.02, y + 0.12, z)]), bush(0.8, 0.55))
};

export const catalogue = {
  ...Object.fromEntries(Object.entries(landmarks).map(([name, make]) => ['land-' + name, [360, make]])),
  'planet-math': [640, numeria], 'planet-lang': [640, lexia],
  ...Object.fromEntries(Object.entries(paints).flatMap(([name, colour]) => [0, 1, 2, 3, 4, 5, 6, 7].map((parts) => [`ship-${name}-${parts}`, [420, () => ship(colour, parts)]]))),
  ...Object.fromEntries(Object.entries(icons).map(([name, make]) => [name, [256, make]])),
  ...Object.fromEntries([['liftoff', 0x006b73], ['flawless', 0x2d8fe0], ['brave', 0xe0524a], ['pathfinder', 0x2fae6b], ['bilingual', 0x7c5ce6], ['comeback', 0xf08a24]]
    .map(([key, colour]) => [`medal-${key}`, [256, () => medal(colour, false)]])),
  'medal-locked': [256, () => medal(0, true)]
};

// Renders one model, framed to fit, and returns a WebP data URL with a transparent background.
window.renderArt = (name) => {
  const [kind, world, layer] = name.split('-');
  if (kind === 'tex') return (world === 'math' ? numeria() : lexia()).userData[layer].image.toDataURL('image/webp', 0.9);
  const [size, make, half] = catalogue[name];
  const scene = new THREE.Scene();
  scene.environment = environment;
  scene.environmentIntensity = 0.75;
  const key = new THREE.DirectionalLight(0xfff3e2, 2.4);
  key.position.set(-3, 4, 5);
  const rim = new THREE.DirectionalLight(0x8ff5ef, 1.6);
  rim.position.set(5, -1, -3);
  scene.add(key, rim);
  const model = make();
  scene.add(model);
  model.updateMatrixWorld(true);
  const sphere = new THREE.Box3().setFromObject(model, true);
  const centre = sphere.getCenter(new THREE.Vector3()), extent = sphere.getSize(new THREE.Vector3());
  if (half) { centre.set(0, 0, 0); extent.set(half * 2 / 1.08, half * 2 / 1.08, 0); }
  const camera = new THREE.PerspectiveCamera(22, 1, 0.1, 100);
  const distance = (Math.max(extent.x, extent.y) * 0.54) / Math.tan(THREE.MathUtils.degToRad(11)) + extent.z / 2;
  camera.position.set(centre.x, centre.y, centre.z + distance);
  camera.lookAt(centre);
  renderer.setSize(size, size, false);
  renderer.render(scene, camera);
  return renderer.domElement.toDataURL('image/webp', 0.92);
};
// Only the ring and what orbits on it; the globe hides the far side without being drawn.
const ringOnly = (make) => () => {
  const g = make();
  g.userData.body.children.forEach((layer, i) => { if (i) layer.visible = false; });
  g.userData.body.children[0].material = new THREE.MeshBasicMaterial({ colorWrite: false });
  return g;
};
Object.assign(catalogue, { 'ring-math': [640, ringOnly(numeria), 1.6], 'ring-lang': [640, ringOnly(lexia), 1.6] });
window.artNames = [...Object.keys(catalogue), 'tex-math-surface', 'tex-math-clouds', 'tex-lang-surface', 'tex-lang-clouds'];
