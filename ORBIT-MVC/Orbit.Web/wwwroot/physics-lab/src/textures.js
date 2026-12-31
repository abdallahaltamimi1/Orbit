/* Surfaces of the laboratory, painted in code: wood, resin, metal, labels and displays. Original work, so there is no image to download and no licence to keep. */
import * as THREE from "three";

/** Smooth noise that repeats without a seam. */
function noise(cells, seed) {
  const table = new Float32Array(cells * cells);
  let state = seed * 7919 + 17;
  for (let i = 0; i < table.length; i++) { state = (state * 16807) % 2147483647; table[i] = state / 2147483647; }
  const ease = (t) => t * t * (3 - 2 * t);
  return (u, v) => {
    const x = u * cells, y = v * cells, xi = Math.floor(x), yi = Math.floor(y), fx = ease(x - xi), fy = ease(y - yi);
    const at = (a, b) => table[((b % cells + cells) % cells) * cells + (a % cells + cells) % cells];
    return (at(xi, yi) * (1 - fx) + at(xi + 1, yi) * fx) * (1 - fy) + (at(xi, yi + 1) * (1 - fx) + at(xi + 1, yi + 1) * fx) * fy;
  };
}
function layered(cells, seed, layers = 4) {
  const parts = Array.from({ length: layers }, (_, i) => noise(cells * 2 ** i, seed + i));
  return (u, v) => { let sum = 0, weight = 0.5, all = 0; for (const part of parts) { sum += part(u, v) * weight; all += weight; weight /= 2; } return sum / all; };
}

function canvas(width, height, draw) {
  const element = document.createElement("canvas");
  element.width = width; element.height = height;
  draw(element.getContext("2d"), width, height);
  return element;
}
function pixels(width, height, colour) {
  return canvas(width, height, (ctx) => {
    const image = ctx.createImageData(width, height);
    for (let y = 0, i = 0; y < height; y++) for (let x = 0; x < width; x++, i += 4) {
      const [r, g, b] = colour(x / width, y / height, x, y);
      image.data[i] = r; image.data[i + 1] = g; image.data[i + 2] = b; image.data[i + 3] = 255;
    }
    ctx.putImageData(image, 0, 0);
  });
}
export function texture(source, { colour = true, repeat, sharp = 8 } = {}) {
  const map = new THREE.CanvasTexture(source);
  if (colour) map.colorSpace = THREE.SRGBColorSpace;
  map.anisotropy = sharp;
  if (repeat) { map.wrapS = map.wrapT = THREE.RepeatWrapping; map.repeat.set(...repeat); }
  return map;
}

const mix = (a, b, t) => a.map((value, i) => value + (b[i] - value) * t);

/** Long grain with darker rings, for shelves and the edge of the bench. */
export function wood(light = [196, 156, 112], dark = [140, 98, 62], repeat = [1, 1], size = 384) {
  const slow = layered(3, 5), fine = layered(64, 9, 2);
  return texture(pixels(size, size, (u, v) => {
    const bend = slow(u * 0.5, v) * 0.35, ring = 0.5 + 0.5 * Math.sin((v + bend) * 70), grain = fine(u * 0.06, v * 1.9);
    return mix(light, dark, Math.min(1, Math.max(0, ring * 0.35 + grain * 0.75 - 0.15)));
  }), { repeat });
}
/** The black epoxy resin of a laboratory bench: nearly even, with fine specks. */
export function resin(repeat) {
  const slow = layered(4, 21), fine = layered(128, 3, 1);
  const surface = (u, v, x, y) => { const speck = ((x * 73 + y * 179 + x * y) % 97) === 0 ? 14 : 0, n = slow(u, v) * 9 + fine(u, v) * 7 + speck; return [40 + n, 46 + n, 50 + n]; };
  return {
    map: texture(pixels(384, 384, surface), { repeat }),
    roughnessMap: texture(pixels(256, 256, (u, v) => { const n = 118 + slow(u, v) * 70 + fine(u, v) * 18; return [n, n, n]; }), { colour: false, repeat })
  };
}
/** Fine parallel scratches, as on milled aluminium. */
export function brushed(repeat = [1, 1]) {
  const fine = layered(256, 13, 1), slow = layered(6, 4);
  return texture(pixels(256, 256, (u, v) => { const n = 120 + fine(u * 0.015, v) * 90 + slow(u, v) * 24; return [n, n, n]; }), { colour: false, repeat });
}
export function plaster(base, repeat) {
  const slow = layered(5, 31), fine = layered(90, 8, 2);
  return texture(pixels(256, 256, (u, v) => { const n = (slow(u, v) - 0.5) * 8 + (fine(u, v) - 0.5) * 7; return base.map((c) => c + n); }), { repeat });
}
export function floorTiles(repeat) {
  const slow = layered(4, 77), chip = layered(110, 41, 2);
  return texture(pixels(256, 256, (u, v) => {
    const seam = Math.min(u, v, 1 - u, 1 - v) < 0.006 ? -34 : 0, c = chip(u, v), n = (slow(u, v) - 0.5) * 14 + (c > 0.66 ? -26 : c < 0.33 ? 14 : 0) + seam;
    return [188 + n, 186 + n, 178 + n];
  }), { repeat });
}

/** A soft dark spot. Laid under an object it joins the object to the bench, where real light hardly reaches. */
export const contactShadow = () => texture(canvas(128, 128, (ctx) => {
  const spot = ctx.createRadialGradient(64, 64, 0, 64, 64, 64);
  spot.addColorStop(0, "rgba(0,0,0,.85)"); spot.addColorStop(0.45, "rgba(0,0,0,.5)"); spot.addColorStop(1, "rgba(0,0,0,0)");
  ctx.fillStyle = spot; ctx.fillRect(0, 0, 128, 128);
}));
/** Bright in the middle, for the glow of a lamp or a laser spot. */
export const glow = () => texture(canvas(128, 128, (ctx) => {
  const spot = ctx.createRadialGradient(64, 64, 0, 64, 64, 64);
  spot.addColorStop(0, "rgba(255,255,255,1)"); spot.addColorStop(0.18, "rgba(255,255,255,.55)"); spot.addColorStop(0.5, "rgba(255,255,255,.12)"); spot.addColorStop(1, "rgba(255,255,255,0)");
  ctx.fillStyle = spot; ctx.fillRect(0, 0, 128, 128);
}));

/** A free drawing as a texture, for scales, dials and labels. */
export const drawing = (width, height, draw, options) => texture(canvas(width, height, draw), options);

/** A metric scale: a line for each millimetre, a longer one for each half centimetre, a number for each centimetre or ten. */
export function scale(lengthCm, { numbersEvery = 10, background = "#f3efe2", ink = "#1b2a30", pixelsPerCm = 40, height = 80, millimetres = true } = {}) {
  return drawing(Math.round(lengthCm * pixelsPerCm), height, (ctx, width) => {
    ctx.fillStyle = background; ctx.fillRect(0, 0, width, height);
    ctx.fillStyle = ink; ctx.font = `600 ${height * 0.36}px Inter, Arial, sans-serif`; ctx.textAlign = "center"; ctx.textBaseline = "alphabetic";
    const parts = millimetres ? 10 : 2;
    for (let i = 0; i <= lengthCm * parts; i++) {
      const whole = i % parts === 0, half = i % (parts / 2) === 0, x = i / parts * pixelsPerCm;
      ctx.fillRect(x - (whole ? 1.5 : 0.8), 0, whole ? 3 : 1.6, height * (whole ? 0.42 : half ? 0.32 : 0.2));
      const cm = i / parts;
      if (whole && cm % numbersEvery === 0 && cm > 0 && cm < lengthCm) ctx.fillText(String(cm), x, height * 0.86);
    }
  }, { sharp: 16 });
}

/* ---- Displays with seven-segment digits ---------------------------------------------------------------------------------- */
const SEGMENTS = { 0: "abcdef", 1: "bc", 2: "abged", 3: "abgcd", 4: "fgbc", 5: "afgcd", 6: "afgedc", 7: "abc", 8: "abcdefg", 9: "abcdfg", "-": "g", " ": "", E: "afged", r: "eg", o: "gcde", n: "egc" };

/** A display that is painted again only when its text changes. */
export class Display {
  constructor({ digits = 5, lit = "#ff5a3c", ghost = "rgba(255,90,60,.07)", back = "#160a08", label = "", lcd = false }) {
    this.options = { digits, lit: lcd ? "#141d18" : lit, ghost: lcd ? "rgba(20,29,24,.07)" : ghost, back: lcd ? "#a9b8a2" : back, label };
    this.canvas = canvas(56 * digits + 40, 128, () => {});
    this.texture = texture(this.canvas);
    this.text = null;
    this.show("");
  }
  show(text, unit = this.options.label) {
    if (this.text === text + unit) return;
    this.text = text + unit;
    const { digits, lit, ghost, back } = this.options, ctx = this.canvas.getContext("2d"), { width, height } = this.canvas;
    ctx.fillStyle = back; ctx.fillRect(0, 0, width, height);
    const cells = [];
    for (const letter of text) if (letter === "." && cells.length) cells.at(-1).point = true; else cells.push({ letter });
    while (cells.length < digits) cells.unshift({ letter: " " });
    cells.slice(-digits).forEach((cell, i) => this.digit(ctx, 14 + i * 56, 20, cell, lit, ghost));
    if (unit) { ctx.fillStyle = lit; ctx.font = "600 26px Inter, Arial"; ctx.textAlign = "right"; ctx.fillText(unit, width - 8, height - 6); }
    this.texture.needsUpdate = true;
  }
  digit(ctx, x, y, { letter, point }, lit, ghost) {
    const w = 36, h = 78, t = 8, on = SEGMENTS[letter] ?? "";
    const bar = (name, bx, by, bw, bh) => { ctx.fillStyle = on.includes(name) ? lit : ghost; ctx.beginPath(); ctx.roundRect(bx, by, bw, bh, 3); ctx.fill(); };
    ctx.save(); ctx.transform(1, 0, -0.08, 1, y * 0.08 + 4, 0);
    bar("a", x + t / 2, y, w - t, t); bar("g", x + t / 2, y + h / 2 - t / 2, w - t, t); bar("d", x + t / 2, y + h - t, w - t, t);
    bar("f", x - 1, y + t / 2, t, h / 2 - t / 2 - 1); bar("b", x + w - t + 1, y + t / 2, t, h / 2 - t / 2 - 1);
    bar("e", x - 1, y + h / 2 + 1, t, h / 2 - t / 2 - 1); bar("c", x + w - t + 1, y + h / 2 + 1, t, h / 2 - t / 2 - 1);
    ctx.fillStyle = point ? lit : ghost; ctx.beginPath(); ctx.arc(x + w + 9, y + h - 4, 5, 0, 7); ctx.fill();
    ctx.restore();
  }
}
