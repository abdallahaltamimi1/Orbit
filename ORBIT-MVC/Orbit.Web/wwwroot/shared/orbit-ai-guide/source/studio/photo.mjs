// Takes a photograph of the robot with real light (a path tracer). Slow, but the best quality for posters and videos:
//   GUIDE_NODE_MODULES=<a node_modules folder with playwright> node photo.mjs out.png [samples] [width] [height]
// It works in short parts, each in a fresh browser: Windows stops a graphics card that works too long, and then only one part is lost.
import { readFileSync, writeFileSync } from "node:fs";
import { createServer } from "node:http";
import { createRequire } from "node:module";
import path from "node:path";
import { fileURLToPath } from "node:url";

const PART = 80, MOST_FAILURES = 4;
const here = path.dirname(fileURLToPath(import.meta.url)), files = { "/": "photo.html", "/robot.glsl": "robot.glsl", "/trace.glsl": "trace.glsl" };
const { chromium } = createRequire(path.join(process.env.GUIDE_NODE_MODULES, "x.js"))("playwright");
const [out, samples = 480, w = 1280, h = 1600] = process.argv.slice(2);
const server = createServer((request, response) => { const file = files[request.url]; if (!file) return response.writeHead(404).end(); response.setHeader("content-type", file.endsWith("html") ? "text/html" : "text/plain").end(readFileSync(path.join(here, file))); });
await new Promise((ready) => server.listen(0, "127.0.0.1", ready));

/** Collects light for one part and returns everything collected so far, or null when the graphics card stopped. */
async function part(light, seed, last) {
  const browser = await chromium.launch({ channel: "msedge", headless: true, args: ["--use-angle=vulkan", "--enable-gpu", "--ignore-gpu-blocklist"] });   // Direct3D needs minutes for the first picture
  try {
    const page = await browser.newPage(); page.setDefaultTimeout(120_000);
    const lost = () => page.evaluate(() => c.getContext("webgl2").isContextLost());
    await page.goto(`http://127.0.0.1:${server.address().port}/`); await page.waitForFunction("window.ready");
    await page.evaluate((o) => start(o), { w: +w, h: +h, eye: [1.15, 1.5, 6.4], aim: [-0.03, 1.02, 0], fov: 0.4, seed });
    if (light) await page.evaluate((text) => give(text), light);
    for (let i = 0; i < PART; i++) { await page.evaluate(() => step(1, 160)); if (await lost()) return null; }
    const sum = await page.evaluate(() => take());
    if (last) writeFileSync(out, Buffer.from((await page.evaluate(() => picture(1.12))).split(",")[1], "base64"));
    return (await lost()) ? null : sum;
  } catch { return null; } finally { await browser.close(); }
}
const parts = Math.ceil(samples / PART); let light = null, failures = 0;
for (let i = 0; i < parts;) {
  const next = await part(light, i * PART + failures * 10_000, i === parts - 1);
  if (next) { light = next; i++; console.log(`part ${i} of ${parts}`); } else if (++failures > MOST_FAILURES) { console.error("The graphics card keeps stopping. Close other 3D programs and try again."); process.exit(1); }
}
server.close();
