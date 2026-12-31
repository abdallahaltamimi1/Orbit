// What the two steps of the login scene share: where the project is, the browser, and a small web server for local files.
import fs from "node:fs";
import http from "node:http";
import path from "node:path";
import { createRequire } from "node:module";
import { fileURLToPath } from "node:url";

export const toolFolder = fileURLToPath(new URL(".", import.meta.url));
export const webProject = path.join(toolFolder, "../../Orbit.Web");
export const webRoot = path.join(webProject, "wwwroot");
/** Working files. .gitignore keeps this folder out of Git; it can be deleted at any time. */
export const outFolder = path.join(toolFolder, "out");
/** The four versions of the login scene. */
export const versions = ["ar-light", "ar-dark", "en-light", "en-dark"];

/** Playwright and three.js are not part of ORBIT. They are borrowed from a node_modules folder on this computer. */
export const modules = process.env.SCENE_NODE_MODULES;
if (!modules) {
  console.error("Set SCENE_NODE_MODULES to a node_modules folder with playwright and three 0.180.");
  process.exit(1);
}

export function openBrowser() {
  const { chromium } = createRequire(path.join(modules, "x.js"))("playwright");
  return chromium.launch({ channel: "msedge", headless: true, args: ["--use-angle=d3d11", "--enable-gpu", "--ignore-gpu-blocklist"] });
}

const contentTypes = { ".html": "text/html; charset=utf-8", ".js": "text/javascript", ".css": "text/css", ".png": "image/png", ".webp": "image/webp", ".svg": "image/svg+xml", ".ttf": "font/ttf", ".woff2": "font/woff2" };

/**
 * Serves local files on a free port of this computer only.
 * folders: { "/three/": "C:/..." } - the longest matching address wins. pages: { "/chat": () => "<html>..." } - pages made in memory.
 */
export async function serve(folders, pages = {}) {
  const prefixes = Object.keys(folders).sort((a, b) => b.length - a.length);
  const server = http.createServer((request, response) => {
    const address = decodeURIComponent(new URL(request.url, "http://localhost").pathname);
    if (pages[address]) return response.writeHead(200, { "Content-Type": contentTypes[".html"] }).end(pages[address]());

    const prefix = prefixes.find((candidate) => address.startsWith(candidate));
    const file = prefix && path.join(folders[prefix], address.slice(prefix.length));
    if (!file || !fs.existsSync(file) || !fs.statSync(file).isFile()) return response.writeHead(404).end();
    response.writeHead(200, { "Content-Type": contentTypes[path.extname(file)] ?? "application/octet-stream" }).end(fs.readFileSync(file));
  });
  await new Promise((ready) => server.listen(0, "127.0.0.1", ready));
  return { address: `http://127.0.0.1:${server.address().port}`, close: () => server.close() };
}
