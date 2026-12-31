// The laptop: a 3D model in centimetres. It has no maker's logo. Its screen shows the picture of capture-chat.mjs.
import * as THREE from "three";
import { RoundedBoxGeometry } from "three/addons/geometries/RoundedBoxGeometry.js";

const BODY_WIDTH = 31.4;
const BODY_DEPTH = 21.8;
const BODY_THICKNESS = 1.05;
const FEET_HEIGHT = 0.16;
const LID_HEIGHT = 20.9;
const LID_TILT = -0.27;
const FLAT = [-Math.PI / 2, 0, 0];   // turns an upright shape so that it lies on the desk

function roundedRectangle(width, height, radius) {
  const shape = new THREE.Shape(), x = -width / 2, y = -height / 2, quarter = Math.PI / 2;
  shape.moveTo(x + radius, y);
  shape.lineTo(x + width - radius, y);
  shape.absarc(x + width - radius, y + radius, radius, -quarter, 0);
  shape.lineTo(x + width, y + height - radius);
  shape.absarc(x + width - radius, y + height - radius, radius, 0, quarter);
  shape.lineTo(x + radius, y + height);
  shape.absarc(x + radius, y + height - radius, radius, quarter, 2 * quarter);
  shape.lineTo(x, y + radius);
  shape.absarc(x + radius, y + radius, radius, 2 * quarter, 3 * quarter);
  return shape;
}

/** A thin plate with rounded corners and soft edges. */
function plate(width, height, radius, thickness, bevel) {
  const shape = roundedRectangle(width - 2 * bevel, height - 2 * bevel, Math.max(radius - bevel, 0.05));
  const geometry = new THREE.ExtrudeGeometry(shape, { depth: thickness - 2 * bevel, bevelEnabled: true, bevelSize: bevel, bevelThickness: bevel, bevelSegments: 5, curveSegments: 20 });
  geometry.translate(0, 0, bevel);
  return geometry;
}

/** A flat sheet with rounded corners that a picture covers from edge to edge. */
function sheet(width, height, radius) {
  const geometry = new THREE.ShapeGeometry(roundedRectangle(width, height, radius), 16);
  const { position, uv } = geometry.attributes;
  for (let i = 0; i < position.count; i++) uv.setXY(i, position.getX(i) / width + 0.5, position.getY(i) / height + 0.5);
  return geometry;
}

function addPart(parent, geometry, material, position = [0, 0, 0], rotation = [0, 0, 0], shadows = true) {
  const part = new THREE.Mesh(geometry, material);
  part.position.set(...position);
  part.rotation.set(...rotation);
  part.castShadow = part.receiveShadow = shadows;
  parent.add(part);
  return part;
}

/** Key widths of the six rows. Letter rows are wider at their ends (Tab, Shift, Enter). */
const KEY_ROWS = [
  { height: 0.95, letters: "", widths: Array(14).fill(1) },
  { height: 1.62, letters: "`1234567890-=", widths: [...Array(13).fill(1.72), 2.6] },
  { height: 1.62, letters: " QWERTYUIOP[]", widths: [2.6, ...Array(13).fill(1.72)] },
  { height: 1.62, letters: " ASDFGHJKL;", widths: [3, ...Array(11).fill(1.72), 3] },
  { height: 1.62, letters: " ZXCVBNM,./", widths: [3.9, ...Array(10).fill(1.72), 3.9] },
  { height: 1.62, letters: "", widths: [1.62, 1.62, 1.62, 2.05, 9.3, 2.05, 1.62, 1.62, 1.62, 1.62] }
];

function addKeyboard(laptop, top, materials, night) {
  const width = 27.6, depth = 11.2, centre = -3.6, gap = 0.2, rowWidth = 27.2, dots = 80;   // dots: label pixels for one centimetre
  addPart(laptop, sheet(width, depth, 0.45), materials.black, [0, top + 0.004, centre], FLAT).castShadow = false;

  const labels = document.createElement("canvas");
  labels.width = width * dots;
  labels.height = depth * dots;
  const pen = labels.getContext("2d");
  pen.fillStyle = "rgba(226,236,235,.92)";
  pen.textAlign = "center";
  pen.textBaseline = "middle";
  pen.font = "600 58px Segoe UI";

  let z = centre - depth / 2 + 0.22;
  KEY_ROWS.forEach(({ height, letters, widths }, row) => {
    const fit = (rowWidth - gap * (widths.length - 1)) / widths.reduce((sum, one) => sum + one, 0);
    let x = -rowWidth / 2;
    widths.forEach((share, column) => {
      const keyWidth = share * fit;
      addPart(laptop, new RoundedBoxGeometry(keyWidth, 0.16, height, 3, 0.07), materials.key, [x + keyWidth / 2, top + 0.07, z + height / 2]);
      const labelX = (x + keyWidth / 2 + width / 2) * dots, labelY = (z + height / 2 - centre + depth / 2) * dots;
      const letter = letters[column]?.trim(), isSpaceBar = row === 5 && column === 4;
      if (letter) pen.fillText(letter, labelX, labelY);
      else if (row === 0) pen.fillRect(labelX - 10, labelY - 6, 20, 12);
      else if (!isSpaceBar) pen.fillRect(labelX - 26, labelY - 3, 52, 6);
      x += keyWidth + gap;
    });
    z += height + gap;
  });

  const texture = new THREE.CanvasTexture(labels);
  texture.colorSpace = THREE.SRGBColorSpace;
  texture.anisotropy = 16;
  const ink = new THREE.MeshBasicMaterial({ map: texture, transparent: true, opacity: night ? 0.75 : 0.5, depthWrite: false });
  addPart(laptop, new THREE.PlaneGeometry(width, depth), ink, [0, top + 0.158, centre], FLAT, false);
}

function addLid(laptop, top, materials, screenPicture, reflections, night) {
  const lid = new THREE.Group();
  lid.position.set(0, top + 0.12, -BODY_DEPTH / 2 + 0.2);
  lid.rotation.x = LID_TILT;
  laptop.add(lid);
  addPart(lid, plate(BODY_WIDTH, LID_HEIGHT, 1.2, 0.5, 0.12), [materials.aluminium, materials.edge], [0, LID_HEIGHT / 2, -0.5]);
  const frame = new THREE.MeshPhysicalMaterial({ color: 0x050607, roughness: 0.12, envMap: reflections, envMapIntensity: 0.8 });
  addPart(lid, sheet(BODY_WIDTH - 0.36, LID_HEIGHT - 0.36, 1.05), frame, [0, LID_HEIGHT / 2, 0.012]);

  // The screen gives its own light: a little less than white paper by day, a little more in the evening.
  const width = BODY_WIDTH - 1.5, height = width / 1.6, middle = LID_HEIGHT - 0.95 - height / 2;
  const light = new THREE.MeshBasicMaterial({ map: screenPicture, color: new THREE.Color(0xffffff).multiplyScalar(night ? 1.45 : 0.9) });
  addPart(lid, sheet(width, height, 0.35), light, [0, middle, 0.02], [0, 0, 0], false);

  // A clear glass layer: only its reflection is added over the picture. It stays weak, so that the chat is easy to read.
  const glass = new THREE.MeshPhysicalMaterial({
    color: 0, roughness: 0.18, envMap: reflections, envMapIntensity: night ? 0.3 : 0.25, transparent: true, depthWrite: false,
    blending: THREE.CustomBlending, blendEquation: THREE.AddEquation, blendSrc: THREE.OneFactor, blendDst: THREE.OneFactor, blendSrcAlpha: THREE.ZeroFactor, blendDstAlpha: THREE.OneFactor
  });
  addPart(lid, sheet(width, height, 0.35), glass, [0, middle, 0.03], [0, 0, 0], false);
  addPart(lid, new THREE.CircleGeometry(0.12, 20), new THREE.MeshBasicMaterial({ color: 0x11181c }), [0, LID_HEIGHT - 0.52, 0.02]);   // the camera

  if (!night) return;
  const glow = new THREE.RectAreaLight(0xbfe9e4, 1.5, width, height);   // in the evening the screen lights the keys
  glow.position.set(0, middle, 0.1);
  glow.rotation.set(0, Math.PI, 0);
  lid.add(glow);
}

export function createLaptop(screenPicture, reflections, night) {
  const metal = (color, metalness, roughness) => new THREE.MeshPhysicalMaterial({ color, metalness, roughness, envMap: reflections, envMapIntensity: night ? 1 : 1.5 });
  const materials = {
    aluminium: metal(0xdfe2e2, 0.82, 0.42),
    edge: metal(0xeef0f0, 0.9, 0.26),
    touchpad: metal(0xdadede, 0.82, 0.34),
    touchpadEdge: new THREE.MeshPhysicalMaterial({ color: 0x7d8283, metalness: 1, roughness: 0.5, envMap: reflections }),
    black: new THREE.MeshPhysicalMaterial({ color: 0x0b0d0e, roughness: 0.55, envMap: reflections, envMapIntensity: 0.35 }),
    key: new THREE.MeshPhysicalMaterial({ color: 0x131618, roughness: 0.5, envMap: reflections, envMapIntensity: 0.5 }),
    rubber: new THREE.MeshStandardMaterial({ color: 0x080909, roughness: 0.9 })
  };
  const laptop = new THREE.Group(), top = FEET_HEIGHT + BODY_THICKNESS;

  addPart(laptop, plate(BODY_WIDTH, BODY_DEPTH, 1.25, BODY_THICKNESS, 0.16), [materials.aluminium, materials.edge], [0, FEET_HEIGHT, 0], FLAT);
  for (const x of [-12.5, 12.5]) for (const z of [-9, 9]) addPart(laptop, new THREE.CylinderGeometry(0.6, 0.6, 0.2, 24), materials.rubber, [x, 0.1, z]);
  addKeyboard(laptop, top, materials, night);
  addPart(laptop, sheet(12.6, 7, 0.4), materials.touchpadEdge, [0, top + 0.003, 6.45], FLAT).castShadow = false;
  addPart(laptop, sheet(12.5, 6.9, 0.38), materials.touchpad, [0, top + 0.006, 6.45], FLAT).castShadow = false;
  addPart(laptop, new THREE.CylinderGeometry(0.42, 0.42, 25, 28), materials.rubber, [0, top - 0.02, -BODY_DEPTH / 2 + 0.32], [0, 0, Math.PI / 2]);   // the hinge
  addLid(laptop, top, materials, screenPicture, reflections, night);
  return laptop;
}
