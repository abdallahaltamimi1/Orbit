// Step 2: draws the login scene with the chat pictures of step 1 and writes the eight pictures of the login page.
// Options for a quick trial: a folder, the number of pictures for the average (few = quick and grainy) and one version:
//   node render-scene.mjs out/trial 30 en-light
import fs from "node:fs";
import path from "node:path";
import { modules, openBrowser, outFolder, serve, toolFolder, versions, webRoot } from "./shared.mjs";

const target = path.resolve(toolFolder, process.argv[2] ?? path.join(webRoot, "login/assets"));
const pictures = Number(process.argv[3] ?? 260);
const wanted = process.argv[4] ? [process.argv[4]] : versions;

// desk-*: wide screens, everything. band-*: phones, the part with the laptop (in photo pixels, counted from the top of the new board).
const files = {
  desk: { width: 2000, quality: 0.82 },
  band: { width: 1300, quality: 0.8, part: [250, 260, 1422, 990] }
};

async function drawVersion(browser, address, version) {
  const page = await browser.newPage();
  page.on("pageerror", (error) => { throw error; });
  await page.goto(`${address}/index.html`);
  await page.waitForFunction("window.loginScene", null, { timeout: 20000 });
  await page.evaluate((options) => window.loginScene.compose(options), { screen: `/screens/screen-${version}.png`, night: version.endsWith("dark"), pictures });
  for (const [name, options] of Object.entries(files)) {
    const content = Buffer.from(await page.evaluate((o) => window.loginScene.save(o), options), "base64");
    fs.writeFileSync(path.join(target, `${name}-${version}.webp`), content);
    console.log(`${name}-${version}.webp`, `${Math.round(content.length / 1024)} KB`);
  }
  await page.close();
}

const missing = wanted.filter((version) => !fs.existsSync(path.join(outFolder, `screen-${version}.png`)));
if (missing.length) { console.error(`Run capture-chat.mjs first. Missing: ${missing.join(", ")}`); process.exit(1); }

fs.mkdirSync(target, { recursive: true });
const server = await serve({ "/": path.join(toolFolder, "scene"), "/three/": path.join(modules, "three"), "/screens/": outFolder, "/photo.png": path.join(webRoot, "channels/assets/english-cover.png") });
const browser = await openBrowser();
// Two at a time: faster than one after the other, and still light enough for the graphics card.
for (const theme of ["light", "dark"]) await Promise.all(wanted.filter((version) => version.endsWith(theme)).map((version) => drawVersion(browser, server.address, version)));
await browser.close();
server.close();
console.log(`Login pictures: ${target}`);
