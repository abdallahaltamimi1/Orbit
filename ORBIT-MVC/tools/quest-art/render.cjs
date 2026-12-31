// Renders the ORBIT Quest pictures into Orbit.Web/wwwroot/quest/art. Usage is in README.md.
const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');

const modules = process.env.QUEST_NODE_MODULES;
if (!modules) throw new Error('Set QUEST_NODE_MODULES to a node_modules folder with three 0.180, esbuild and playwright.');
const esbuild = require(path.join(modules, 'esbuild'));
const { chromium } = require(path.join(modules, 'playwright'));

(async () => {
  const bundle = path.join(os.tmpdir(), 'orbit-quest-art.js');
  await esbuild.build({ entryPoints: [path.join(__dirname, 'scene.js')], bundle: true, format: 'iife', outfile: bundle, nodePaths: [modules], logLevel: 'warning' });
  const out = path.join(__dirname, '..', '..', 'Orbit.Web', 'wwwroot', 'quest', 'art');
  fs.mkdirSync(out, { recursive: true });

  const browser = await chromium.launch({ channel: 'msedge', args: ['--use-angle=d3d11', '--enable-gpu', '--ignore-gpu-blocklist'] });
  const page = await browser.newPage();
  page.on('pageerror', (e) => { throw e; });
  await page.setContent('<!doctype html><body></body>');
  await page.addScriptTag({ path: bundle });
  const wanted = process.argv.slice(2);
  for (const name of await page.evaluate(() => window.artNames)) {
    if (wanted.length && !wanted.some((w) => name.startsWith(w))) continue;
    const url = await page.evaluate((n) => window.renderArt(n), name);
    fs.writeFileSync(path.join(out, name + '.webp'), Buffer.from(url.split(',')[1], 'base64'));
  }
  await browser.close();
  console.log('Pictures written to', out);
})();
