// Films the reading companion for the assistant's launcher:
//   GUIDE_NODE_MODULES=<a node_modules folder with three 0.180, esbuild and playwright> node export.mjs [stills] [clips]
// Needs ffmpeg for the clips (transparent WebM, VP9). Building ORBIT itself needs none of this.
import { spawn } from "node:child_process";
import { mkdirSync, writeFileSync } from "node:fs";
import { createServer } from "node:http";
import { createRequire } from "node:module";
import path from "node:path";
import { fileURLToPath } from "node:url";

const modules = process.env.GUIDE_NODE_MODULES, wanted = process.argv.slice(2), FPS = 24, SIZE = [264, 188];
if (!modules) { console.error("Set GUIDE_NODE_MODULES to a node_modules folder with three, esbuild and playwright."); process.exit(1); }
const here = path.dirname(fileURLToPath(import.meta.url)), assets = process.env.COMPANION_OUT ?? path.join(here, "../assets"), load = createRequire(path.join(modules, "x.js"));
const { outputFiles } = await load("esbuild").build({ entryPoints: [path.join(here, "scene.js")], bundle: true, format: "esm", target: "es2022", nodePaths: [modules], write: false });
const server = createServer((request, response) => (request.url === "/scene.js" ? response.setHeader("content-type", "text/javascript").end(outputFiles[0].text) : response.setHeader("content-type", "text/html").end('<!doctype html><script type="module" src="/scene.js"></script>')));
await new Promise((ready) => server.listen(0, "127.0.0.1", ready));
const browser = await load("playwright").chromium.launch({ channel: "msedge", headless: true, args: ["--use-angle=d3d11", "--enable-gpu", "--ignore-gpu-blocklist"] });
const page = await browser.newPage(); page.on("pageerror", (error) => console.error(error.message));
await page.goto(`http://127.0.0.1:${server.address().port}/`); await page.waitForFunction("window.companion", null, { timeout: 15000 });
await page.evaluate(([w, h]) => companion.size(w, h), SIZE); mkdirSync(assets, { recursive: true });
const bytes = (data) => Buffer.from(data.slice(data.indexOf(",") + 1), "base64"), frame = (...values) => page.evaluate((v) => companion.frame(...v), values);

if (!wanted.length || wanted.includes("stills"))
  for (const [name, clip, t] of [["beach", "beach", 0], ["reading", "reading", 0], ["looking", "up", 1.2]]) { const file = bytes(await frame(clip, t, "image/webp", 0.9)); writeFileSync(path.join(assets, `${name}.webp`), file); console.log(name, Math.round(file.length / 1024) + " KB"); }
for (const moment of wanted.filter((w) => w.includes("@"))) { const [clip, t] = moment.split("@"); writeFileSync(path.join(assets, `${clip}-${t}.png`), bytes(await frame(clip, +t, "image/png", 1, clip !== "beach"))); }
if (!wanted.length || wanted.includes("clips"))
  for (const [clip, seconds] of Object.entries(await page.evaluate(() => companion.LENGTHS))) {
    const film = spawn("ffmpeg", ["-y", "-loglevel", "error", "-f", "image2pipe", "-framerate", String(FPS), "-c:v", "png", "-i", "-", "-c:v", "libvpx-vp9", "-pix_fmt", "yuva420p", "-crf", "38", "-b:v", "0", "-row-mt", "1", "-cpu-used", "2", "-auto-alt-ref", "0", path.join(assets, `${clip}.webm`)], { stdio: ["pipe", "inherit", "inherit"] });
    const done = new Promise((resolve, reject) => film.on("close", (code) => (code ? reject(new Error(`ffmpeg ${code}`)) : resolve())));
    for (let i = 0; i < Math.round(seconds * FPS); i++) { const data = bytes(await frame(clip, i / FPS)); await new Promise((ready) => film.stdin.write(data, ready)); }
    film.stdin.end(); await done; console.log(clip, seconds + " s");
  }
await browser.close(); server.close();
