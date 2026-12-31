// Makes the pictures, clips and the model in ../assets from the same code as the live robot:
//   GUIDE_NODE_MODULES=<a node_modules folder with three 0.180, esbuild and playwright> node export.mjs stills
//   ... node export.mjs objects                the instruments alone, for buttons
//   ... node export.mjs clips [state ...]      transparent WebM (VP9), needs ffmpeg
//   ... node export.mjs model                  glTF with skeleton and animations
import { spawn } from "node:child_process";
import { mkdirSync, writeFileSync } from "node:fs";
import { createServer } from "node:http";
import { createRequire } from "node:module";
import path from "node:path";
import { fileURLToPath } from "node:url";

const modules = process.env.GUIDE_NODE_MODULES, [what = "stills", ...only] = process.argv.slice(2);
if (!modules) { console.error("Set GUIDE_NODE_MODULES to a node_modules folder with three, esbuild and playwright."); process.exit(1); }
const here = path.dirname(fileURLToPath(import.meta.url)), assets = path.join(here, "../assets"), load = createRequire(path.join(modules, "x.js"));
const left = { target: { x: -1, y: 0 } }; const right = { target: { x: 1, y: 0 } };
/** The best moment of every state for a still picture, in seconds. */
const MOMENTS = { idle: 1.6, speaking: 1.2, listening: 1.5, thinking: 3.0, pointing: 1.1, welcome: 1.4, wave: 0.88, success: 0.85, celebrate: 1.1 };
/** How long a clip is. States that play once have the length of the contract. */
const LENGTHS = { idle: 8, speaking: 6, listening: 6, thinking: 7, pointing: 5.2, enter: 1.5, welcome: 3, wave: 2.2, success: 1.7, celebrate: 3.4, exit: 0.9 };
const FPS = 30;

const { outputFiles } = await load("esbuild").build({ entryPoints: [path.join(here, "studio/stage.js")], bundle: true, format: "esm", target: "es2022", nodePaths: [modules], write: false });
const server = createServer((request, response) => (request.url === "/stage.js" ? response.setHeader("content-type", "text/javascript").end(outputFiles[0].text) : response.setHeader("content-type", "text/html").end('<!doctype html><script type="module" src="/stage.js"></script>')));
await new Promise((ready) => server.listen(0, "127.0.0.1", ready));
const browser = await load("playwright").chromium.launch({ channel: "msedge", headless: true, args: ["--use-angle=d3d11", "--enable-gpu", "--ignore-gpu-blocklist"] });
const page = await browser.newPage(); page.on("pageerror", (error) => console.error(error.message));
await page.goto(`http://127.0.0.1:${server.address().port}/`); await page.waitForFunction("window.stage");
const bytes = (data) => Buffer.from(data.slice(data.indexOf(",") + 1), "base64");

if (what === "stills") {
  mkdirSync(path.join(assets, "stills"), { recursive: true }); await page.evaluate(() => stage.size(640, 800));
  for (const [state, time] of Object.entries(MOMENTS)) {
    const file = bytes(await page.evaluate(([s, t, o]) => stage.still(s, t, o), [state, time, state === "pointing" ? left : {}]));
    writeFileSync(path.join(assets, "stills", `${state}.webp`), file); console.log(state, Math.round(file.length / 1024) + " KB");
    // The still robot points to the other side as well, so without movement it does not point away from things either.
    if (state === "pointing") writeFileSync(path.join(assets, "stills", "pointing-right.webp"), bytes(await page.evaluate(([s, t, o]) => stage.still(s, t, o), [state, time, right])));
  }
  writeFileSync(path.join(assets, "stills", "face.webp"), bytes(await page.evaluate(() => stage.face(240))));
}
if (what === "objects") {
  /** The moment at which an instrument explains itself best. */
  const BEST = { book: 1.35, board: 4.2, school: 3.2, cradle: 1.6, molecule: 1.1, helix: 0.5, solid: 0.6, armillary: 1, gears: 0.4, counter: 6.1, prism: 3 };
  mkdirSync(path.join(assets, "objects"), { recursive: true });
  for (const name of await page.evaluate(() => stage.objects)) { const file = bytes(await page.evaluate(([n, t]) => stage.object(n, t, 320), [name, BEST[name]])); writeFileSync(path.join(assets, "objects", `${name}.webp`), file); console.log(name, Math.round(file.length / 1024) + " KB"); }
}
if (what === "clips") {
  mkdirSync(path.join(assets, "clips"), { recursive: true }); await page.evaluate(() => stage.size(720, 900));
  for (const [state, seconds] of Object.entries(LENGTHS)) {
    if (only.length && !only.includes(state)) continue;
    const film = spawn("ffmpeg", ["-y", "-loglevel", "error", "-f", "image2pipe", "-framerate", String(FPS), "-c:v", "png", "-i", "-", "-c:v", "libvpx-vp9", "-pix_fmt", "yuva420p", "-crf", "24", "-b:v", "0", "-row-mt", "1", "-cpu-used", "3", "-auto-alt-ref", "0", path.join(assets, "clips", `${state}.webm`)], { stdio: ["pipe", "inherit", "inherit"] });
    const done = new Promise((resolve, reject) => film.on("close", (code) => (code ? reject(new Error(`ffmpeg ${code}`)) : resolve())));
    const add = (data) => new Promise((ready) => film.stdin.write(bytes(data), ready));
    await add(await page.evaluate(([s, o]) => stage.begin(s, o, s === "enter" ? null : "idle"), [state, state === "pointing" ? left : {}]));
    for (let i = 1; i < seconds * FPS; i++) await add(await page.evaluate((fps) => stage.next(fps), FPS));
    film.stdin.end(); await done; console.log(state, seconds + " s");
  }
}
if (what === "model") {
  const file = bytes("," + await page.evaluate((lengths) => stage.model(lengths), LENGTHS));
  writeFileSync(path.join(assets, "orbit-ai-guide.glb"), file); console.log("orbit-ai-guide.glb", Math.round(file.length / 1024) + " KB");
}
await browser.close(); server.close();
