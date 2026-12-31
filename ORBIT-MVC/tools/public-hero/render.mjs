// Draws the eight device pictures of the homepage hero (four devices, Arabic and English) from captured ORBIT screens.
//   node render.mjs <folder with the screens> [target folder]
import fs from "node:fs";
import { createRequire } from "node:module";
import path from "node:path";
import { modules, serve, toolFolder, webRoot } from "../login-scene/shared.mjs";

const here = path.join(toolFolder, "../public-hero");
const screens = path.resolve(process.argv[2] ?? "");
const target = path.resolve(process.argv[3] ?? path.join(webRoot, "public-site/assets"));

const devices = {
  laptop: { width: 1500, screens: ["teacher-lesson-{}.png"] },
  tablet: { width: 1000, screens: ["school-tablet-{}.png"] },
  phone: { width: 520, screens: ["student-channel-{}.png"] },
  slides: { width: 900, screens: ["slide-{}-1.png", "slide-{}-2.png"] }
};

// Flat pictures for the rest of the homepage: [source, x, y, width, height] in the captured picture's own pixels, and the
// size to save. Arabic pages keep the sidebar on the right, English pages on the left, so their cuts differ.
const flats = {
  "shot-teacher": { size: [880, 660], ar: ["cut-teacher-ar.png", 0, 0, 1520, 1140], en: ["cut-teacher-en.png", 0, 0, 1520, 1140] },
  "shot-student": { size: [880, 660], ar: ["student-channel-ar.png", 0, 840, 780, 585], en: ["student-channel-en.png", 0, 840, 780, 585] },
  "shot-school": { size: [880, 660], ar: ["cut-school-ar.png", 0, 1195, 1520, 1140], en: ["cut-school-en.png", 0, 1210, 1520, 1140] },
  "shot-slide1": { size: [960, 540], ar: ["slide-ar-2.png"], en: ["slide-en-2.png"] },
  "shot-slide2": { size: [960, 540], ar: ["slide-ar-4.png"], en: ["slide-en-4.png"] }
};

const wanted = [...Object.values(devices).flatMap((d) => d.screens), ...Object.values(flats).flatMap((f) => [f.ar[0], f.en[0]].map((file) => file.replace(/-(ar|en)\b/, "-{}")))].flatMap((file) => ["ar", "en"].map((language) => file.replace("{}", language)));
const missing = wanted.filter((file) => !fs.existsSync(path.join(screens, file)));
if (!process.argv[2] || missing.length) {
  console.error(`Give the folder with the captured screens. Missing: ${missing.join(", ")}`);
  process.exit(1);
}

fs.mkdirSync(target, { recursive: true });
const server = await serve({ "/": path.join(here, "scene"), "/login-scene/": path.join(here, "../login-scene/scene"), "/three/": path.join(modules, "three"), "/screens/": screens });
// Vulkan, not the Direct3D of the login scene: with Direct3D some of these pictures came out empty on this computer.
const { chromium } = createRequire(path.join(modules, "x.js"))("playwright");
const browser = await chromium.launch({ channel: "msedge", headless: true, args: ["--use-angle=vulkan", "--ignore-gpu-blocklist"] });
// One fresh page for every picture, so that nothing of the picture before is left in the graphics card.
for (const language of ["ar", "en"]) {
  for (const [name, settings] of Object.entries(devices)) {
    const page = await browser.newPage();
    page.on("pageerror", (error) => { throw error; });
    page.on("console", (message) => { if (message.type() === "error" || message.type() === "warning") console.log(message.text().slice(0, 300)); });
    await page.goto(`${server.address}/index.html`);
    await page.waitForFunction("window.photograph", null, { timeout: 30000 });
    const result = await page.evaluate((options) => window.photograph(options), {
      name, width: settings.width, mirror: language === "ar" ? -1 : 1,
      screens: settings.screens.map((file) => `/screens/${file.replace("{}", language)}`)
    });
    if (result.width < 320) throw new Error(`${name}-${language} came out empty. Run the script again.`);
    const content = Buffer.from(result.data, "base64");
    fs.writeFileSync(path.join(target, `${name}-${language}.webp`), content);
    console.log(`${name}-${language}.webp ${result.width}x${result.height} ${Math.round(content.length / 1024)} KB`);
    await page.close();
  }
}
const cutter = await browser.newPage();
await cutter.goto(`${server.address}/index.html`);
for (const language of ["ar", "en"]) {
  for (const [name, flat] of Object.entries(flats)) {
    const [file, ...area] = flat[language];
    const data = await cutter.evaluate(async ([address, area, size]) => {
      const image = new Image();
      image.src = address;
      await image.decode();
      const [x, y, width, height] = area.length ? area : [0, 0, image.width, image.height];
      const canvas = document.createElement("canvas");
      [canvas.width, canvas.height] = size;
      const pen = canvas.getContext("2d");
      pen.imageSmoothingQuality = "high";
      pen.drawImage(image, x, y, width, height, 0, 0, ...size);
      return canvas.toDataURL("image/webp", 0.86).split(",")[1];
    }, [`/screens/${file}`, area, flat.size]);
    fs.writeFileSync(path.join(target, `${name}-${language}.webp`), Buffer.from(data, "base64"));
    console.log(`${name}-${language}.webp`);
  }
}
await browser.close();
server.close();
