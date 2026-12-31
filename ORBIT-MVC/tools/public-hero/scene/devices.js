// The things on the homepage hero, as 3D models in centimetres: a laptop, a tablet, a phone and two printed lesson slides.
// None of them carries a maker's logo. Their screens show real ORBIT pages with invented demonstration data.
import * as THREE from "three";
import { createLaptop } from "/login-scene/laptop.js";

const loader = new THREE.TextureLoader();

async function picture(address) {
  const texture = await loader.loadAsync(address);
  texture.colorSpace = THREE.SRGBColorSpace;
  texture.anisotropy = 16;
  return texture;
}

function canvasTexture(width, height, draw) {
  const canvas = document.createElement("canvas");
  canvas.width = width;
  canvas.height = height;
  draw(canvas.getContext("2d"));
  const texture = new THREE.CanvasTexture(canvas);
  texture.colorSpace = THREE.SRGBColorSpace;
  texture.anisotropy = 16;
  return texture;
}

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

/** A flat face with rounded corners that a picture covers from edge to edge. */
function face(width, height, radius) {
  const geometry = new THREE.ShapeGeometry(roundedRectangle(width, height, radius), 20);
  const { position, uv } = geometry.attributes;
  for (let i = 0; i < position.count; i++) uv.setXY(i, position.getX(i) / width + 0.5, position.getY(i) / height + 0.5);
  return geometry;
}

function add(parent, geometry, material, position = [0, 0, 0], shadows = true) {
  const part = new THREE.Mesh(geometry, material);
  part.position.set(...position);
  part.castShadow = part.receiveShadow = shadows;
  parent.add(part);
  return part;
}

/** A flat device: metal edge, black glass front and a screen that gives its own light. */
function slab({ width, height, radius, thickness, border, screen, reflections }) {
  const group = new THREE.Group(), bevel = thickness * 0.22;
  const metal = new THREE.MeshPhysicalMaterial({ color: 0xd8dcdd, metalness: 0.9, roughness: 0.3, envMap: reflections, envMapIntensity: 1.3 });
  const glass = new THREE.MeshPhysicalMaterial({ color: 0x07090a, roughness: 0.1, envMap: reflections, envMapIntensity: 0.6 });
  const body = new THREE.ExtrudeGeometry(roundedRectangle(width - 2 * bevel, height - 2 * bevel, radius - bevel), { depth: thickness - 2 * bevel, bevelEnabled: true, bevelSize: bevel, bevelThickness: bevel, bevelSegments: 6, curveSegments: 24 });
  body.translate(0, 0, bevel - thickness);
  add(group, body, metal);
  add(group, face(width - 0.22, height - 0.22, radius - 0.11), glass, [0, 0, 0.006], false);
  add(group, face(width - 2 * border, height - 2 * border, Math.max(radius - border, 0.3)), new THREE.MeshBasicMaterial({ map: screen, color: new THREE.Color(0.92, 0.92, 0.92) }), [0, 0, 0.014], false);
  return group;
}

/** Stands a flat device on the floor and leans it back a little. */
function standing(body, height, lean) {
  const holder = new THREE.Group();
  body.position.y = height / 2;
  const tilt = new THREE.Group();
  tilt.rotation.x = -lean;
  tilt.add(body);
  holder.add(tilt);
  return holder;
}

async function tablet(screens, reflections) {
  const width = 27, height = 20;
  const body = slab({ width, height, radius: 1.5, thickness: 0.7, border: 0.75, screen: await picture(screens[0]), reflections });
  return standing(body, height, 0.12);
}

/** The phone screen is the captured page under a plain status bar, as on a real phone. */
async function phoneScreen(address) {
  const image = await new THREE.ImageLoader().loadAsync(address);
  const bar = Math.round(image.width * 0.092);
  return canvasTexture(image.width, image.height + bar, (pen) => {
    pen.fillStyle = "#ffffff";
    pen.fillRect(0, 0, image.width, bar);
    pen.fillStyle = "#062f3b";
    pen.font = `600 ${Math.round(bar * 0.46)}px Segoe UI`;
    pen.textBaseline = "middle";
    pen.fillText("9:41", image.width * 0.09, bar * 0.56);
    for (let i = 0; i < 4; i++) pen.fillRect(image.width * 0.73 + i * bar * 0.17, bar * (0.7 - i * 0.08), bar * 0.11, bar * (0.08 + i * 0.08));
    pen.strokeStyle = "#062f3b";
    pen.lineWidth = bar * 0.045;
    pen.strokeRect(image.width * 0.84, bar * 0.4, bar * 0.6, bar * 0.3);
    pen.fillRect(image.width * 0.84 + bar * 0.07, bar * 0.45, bar * 0.4, bar * 0.2);
    pen.drawImage(image, 0, bar);
  });
}

async function phone(screens, reflections) {
  const screen = await phoneScreen(screens[0]), border = 0.28, width = 7.5;
  const height = (width - 2 * border) * screen.image.height / screen.image.width + 2 * border;
  const body = slab({ width, height, radius: 1.25, thickness: 0.82, border, screen, reflections });
  add(body, new THREE.CircleGeometry(0.11, 24), new THREE.MeshBasicMaterial({ color: 0x05080a }), [0, height / 2 - border - 0.27, 0.02], false);
  const metal = new THREE.MeshPhysicalMaterial({ color: 0xcfd4d5, metalness: 0.9, roughness: 0.35, envMap: reflections });
  for (const [y, length] of [[3.2, 1.7], [1.2, 1.7]]) add(body, new THREE.BoxGeometry(0.12, length, 0.34), metal, [-width / 2 - 0.02, y, -0.41]);
  add(body, new THREE.BoxGeometry(0.12, 2.4, 0.34), metal, [width / 2 + 0.02, 2.2, -0.41]);
  return standing(body, height, 0.09);
}

/** A printed page that carries one slide of the lesson, with the white margin of a handout. */
async function page(address, width) {
  const image = await new THREE.ImageLoader().loadAsync(address);
  const margin = Math.round(image.width * 0.035);
  const texture = canvasTexture(image.width + margin * 2, image.height + margin * 2, (pen) => {
    pen.fillStyle = "#ffffff";
    pen.fillRect(0, 0, image.width + margin * 2, image.height + margin * 2);
    pen.drawImage(image, margin, margin);
    pen.strokeStyle = "rgba(6,47,59,.14)";
    pen.strokeRect(margin, margin, image.width, image.height);
  });
  const height = width * texture.image.height / texture.image.width;
  const paper = new THREE.MeshLambertMaterial({ map: texture, color: 0x999999, emissive: 0xffffff, emissiveMap: texture, emissiveIntensity: 0.55 });
  const group = new THREE.Group();
  const sheet = add(group, new THREE.BoxGeometry(width, height, 0.08), [...Array(4).fill(new THREE.MeshLambertMaterial({ color: 0xe8ecec })), paper, new THREE.MeshLambertMaterial({ color: 0xdde2e2 })]);
  sheet.position.y = height / 2;
  return group;
}

async function slides(screens, reflections, mirror) {
  const group = new THREE.Group();
  const behind = await page(screens[1], 17), front = await page(screens[0], 18);
  behind.position.set(3.4 * mirror, 2.6, -2.2);
  behind.rotation.set(-0.42, 0.02 * mirror, -0.07 * mirror);
  front.position.set(-1.2 * mirror, 0, 0.6);
  front.rotation.set(-0.42, 0, 0.03 * mirror);
  group.add(behind, front);
  return group;
}

/** How far each thing is turned, seen in the left-to-right page. The right-to-left page turns it the other way. */
const TURN = { laptop: -0.2, tablet: -0.34, phone: -0.3, slides: 0.3 };

export async function device(name, screens, reflections, mirror) {
  const object = name === "laptop" ? createLaptop(await picture(screens[0]), reflections, false)
    : await ({ tablet, phone, slides })[name](screens, reflections, mirror);
  const turned = new THREE.Group();
  turned.rotation.y = TURN[name] * mirror;
  turned.add(object);
  return turned;
}
