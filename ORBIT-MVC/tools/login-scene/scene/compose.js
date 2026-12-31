// Puts the laptop into the classroom photo, turns the day into an evening for the dark theme, and continues the board upwards
// to make room for the message of the login page.
import { HEIGHT, NOTEBOOK_OUTLINE, pointOnDesk, randomNumbers, SCALE, WIDTH } from "./photo.js";
import { renderLaptop } from "./render.js";

const ADDED = Math.round(520 * SCALE);   // rows of new board above the photo
const RGB = [0, 1, 2];

// Light can only be added and multiplied as real light, not as the colour numbers of a picture file.
const toColour = (light) => { const v = Math.min(1, Math.max(0, light)); return 255 * (v <= 0.0031308 ? 12.92 * v : 1.055 * v ** (1 / 2.4) - 0.055); };
const toLight = (colour) => { const v = colour / 255; return v <= 0.04045 ? v / 12.92 : ((v + 0.055) / 1.055) ** 2.4; };
/** 0 before "from", 1 after "to", and a soft change between them. */
const fade = (from, to, value) => { const v = Math.min(1, Math.max(0, (value - from) / (to - from))); return v * v * (3 - 2 * v); };

let scene;   // the finished picture, a canvas

function newCanvas(width, height) {
  const canvas = document.createElement("canvas");
  canvas.width = width;
  canvas.height = height;
  return canvas;
}

async function photoPixels() {
  const photo = new Image();
  photo.src = "/photo.png";
  await photo.decode();
  const pen = newCanvas(WIDTH, HEIGHT).getContext("2d", { willReadFrequently: true });
  pen.imageSmoothingQuality = "high";
  pen.drawImage(photo, 0, 0, WIDTH, HEIGHT);
  return pen.getImageData(0, 0, WIDTH, HEIGHT).data;
}

function notebookPixels() {
  const pen = newCanvas(WIDTH, HEIGHT).getContext("2d", { willReadFrequently: true });
  pen.scale(SCALE, SCALE);
  pen.filter = "blur(.9px)";
  pen.fill(new Path2D(NOTEBOOK_OUTLINE));
  return pen.getImageData(0, 0, WIDTH, HEIGHT).data;
}

/** One pixel of the photo in the evening: a blue room, a warm lamp near the books and the cool light of the screen. x and y are photo pixels. */
function evening(day, x, y, screenPlace) {
  const window = fade(420, 300, x) * fade(330, 250, y);
  const grey = 0.2126 * day[0] + 0.7152 * day[1] + 0.0722 * day[2];
  const room = [0.068, 0.122, 0.142], sky = [0.018, 0.05, 0.085], lampColour = [0.62, 0.37, 0.17], deskGlow = [0.42, 0.68, 0.68], boardGlow = [0.7, 1, 1];
  const lamp = Math.exp(-(((x - 430) / 400) ** 2 + ((y - 430) / 310) ** 2)) * (1 - window);

  let glow, glowColour;
  if (y > 560) {
    const place = pointOnDesk(x, y), aside = place.x - screenPlace.x, ahead = place.z - screenPlace.z;
    glow = fade(-3, 7, ahead) * 120 / (120 + aside * aside * 0.7 + ahead * ahead);
    glowColour = deskGlow;
  } else {
    glow = fade(430, 820, x) * fade(900, 700, x) * fade(300, 420, y) * 0.05;
    glowColour = boardGlow;
  }
  return RGB.map((k) => (day[k] * 0.78 + grey * 0.22) * (room[k] * (1 - window) + sky[k] * window) + day[k] * lamp * lampColour[k] + day[k] * glow * glowColour[k]);
}

function drawDesk(pixels, photo, notebook, laptop, night) {
  const screenPlace = pointOnDesk(1186, 590);
  for (let row = 0; row < HEIGHT; row++) for (let column = 0; column < WIDTH; column++) {
    const from = (row * WIDTH + column) * 4, to = ((row + ADDED) * WIDTH + column) * 4, x = column / SCALE, y = row / SCALE;
    const rendered = ((HEIGHT - 1 - row) * WIDTH + column) * 4;   // rendered pictures start with their lowest row
    const day = RGB.map((k) => toLight(photo[from + k]));
    const light = night ? evening(day, x, y, screenPlace) : day;

    const uncovered = 1 - notebook[from + 3] / 255;   // the notebook hides the laptop, and no shadow falls on its raised pages
    const covered = laptop.picture[rendered + 3] * uncovered;
    const mirrored = laptop.mirror[rendered + 3] * 0.10 * uncovered * fade(585, 600, y);
    for (const k of RGB) {
      const brightness = y > 470 ? Math.min(1, laptop.shadedDesk[rendered + k] / Math.max(0.02, laptop.openDesk[rendered + k])) : 1;
      let value = light[k] * (1 - (1 - brightness) * uncovered * (night ? 0.75 : 0.92));
      value = value * (1 - mirrored * 0.6) + laptop.mirror[rendered + k] * mirrored;
      value = value * (1 - covered) + laptop.picture[rendered + k] * uncovered;
      pixels[to + k] = toColour(value);
    }
    pixels[to + 3] = 255;
  }
}

/** Blurs one row of colours sideways. */
function blurRow(row, radius) {
  const blurred = new Float32Array(row.length);
  for (let x = 0; x < WIDTH; x++) for (const k of RGB) {
    let sum = 0, count = 0;
    for (let step = -radius; step <= radius; step += 2) { sum += row[Math.min(WIDTH - 1, Math.max(0, x + step)) * 3 + k]; count++; }
    blurred[x * 3 + k] = sum / count;
  }
  return blurred;
}

/** Soft clouds of random numbers between 0 and 1. */
function createClouds(random) {
  const grid = new Float32Array(65536).map(() => random());
  const at = (x, y) => grid[((y & 255) << 8) | (x & 255)];
  return (x, y) => {
    const left = Math.floor(x), top = Math.floor(y), u = fade(0, 1, x - left), v = fade(0, 1, y - top);
    return (at(left, top) * (1 - u) + at(left + 1, top) * u) * (1 - v) + (at(left, top + 1) * (1 - u) + at(left + 1, top + 1) * u) * v;
  };
}

/** The board, its frame and the window grow out of the first rows of the photo. Chalk dust hides that they are new. */
function drawBoardAbove(pixels) {
  const first = new Float32Array(WIDTH * 3), rows = 14;
  for (let x = 0; x < WIDTH; x++) for (const k of RGB) {
    for (let y = 0; y < rows; y++) first[x * 3 + k] += toLight(pixels[((y + ADDED) * WIDTH + x) * 4 + k]) / rows;
  }
  const near = blurRow(first, 14), glass = blurRow(first, 40), wide = blurRow(first, 90);
  const random = randomNumbers(11), clouds = createClouds(random);

  for (let row = 0; row < ADDED; row++) for (let column = 0; column < WIDTH; column++) {
    const x = column / SCALE, y = row / SCALE, up = (ADDED - row) / ADDED, to = (row * WIDTH + column) * 4;
    const board = fade(436, 450, x), frame = fade(392, 400, x) * (1 - board), far = fade(0, 0.6, up), start = fade(0, 0.12, up);
    const along = x * 0.83 + y * 0.5, across = y * 0.86 - x * 0.42;   // the direction in which the board was wiped
    const smears = (clouds(along / 150, across / 46) - 0.5) * 0.16 + (clouds(along / 61 + 40, across / 17) - 0.5) * 0.10 + (clouds(along / 19 + 90, across / 7) - 0.5) * 0.05;
    const texture = (1 - 0.3 * up) * (1 + start * board * smears + (random() - 0.5) * 0.022);
    for (const k of RGB) {
      const i = column * 3 + k;
      const boardLight = (first[i] * (1 - start) + near[i] * start) * (1 - far) + wide[i] * far;
      const windowLight = frame * first[i] + (1 - frame) * (first[i] * (1 - start) + glass[i] * start);
      pixels[to + k] = toColour((board * boardLight + (1 - board) * windowLight) * texture);
    }
    pixels[to + 3] = 255;
  }
}

/** A part of the finished picture as a file (base64). Without a part: all of it. */
async function save({ width, quality, part }) {
  const [x, y, partWidth, partHeight] = part ? part.map((value) => value * SCALE) : [0, 0, scene.width, scene.height];
  const canvas = newCanvas(width, Math.round(width * partHeight / partWidth)), pen = canvas.getContext("2d");
  pen.imageSmoothingQuality = "high";
  pen.drawImage(scene, x, y, partWidth, partHeight, 0, 0, canvas.width, canvas.height);
  const file = await new Promise((done) => canvas.toBlob(done, "image/webp", quality));
  const reader = new FileReader();
  await new Promise((done) => { reader.onload = done; reader.readAsDataURL(file); });
  return reader.result.split(",")[1];
}

/** The two things render-scene.mjs calls. */
window.loginScene = {
  async compose({ screen, night, pictures }) {
    const laptop = await renderLaptop(screen, night, pictures);
    scene = newCanvas(WIDTH, HEIGHT + ADDED);
    const pen = scene.getContext("2d"), image = pen.createImageData(scene.width, scene.height);
    drawDesk(image.data, await photoPixels(), notebookPixels(), laptop, night);
    drawBoardAbove(image.data);
    pen.putImageData(image, 0, 0);
  },
  save
};
