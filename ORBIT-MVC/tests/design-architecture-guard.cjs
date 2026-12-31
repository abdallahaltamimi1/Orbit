// Design architecture guard:  node tests/design-architecture-guard.cjs
// Keeps the shared UI in one place. See docs/UI-COMPONENTS.md.
//
// Hard rules fail at once: conflicting design documents, a changed palette, a stylesheet linked twice, a second sidebar built in
// JavaScript, export colours outside OrbitDeckTheme.cs, missing focus or reduced-motion support in a shared stylesheet.
//
// Older pages still hold local colours, restyled shared classes and hand-made toasts. Those are counted per file in
// design-architecture-baseline.json and may only go DOWN. After an owner-approved exception or a cleanup, record the new numbers with:
//   node tests/design-architecture-guard.cjs --update-baseline
const fs = require('node:fs');
const path = require('node:path');

const repo = path.join(__dirname, '..', '..');
const mvc = path.join(__dirname, '..');
const web = path.join(mvc, 'Orbit.Web');
const baselineFile = path.join(__dirname, 'design-architecture-baseline.json');
const update = process.argv.includes('--update-baseline');
const failures = [];
const fail = (rule, message) => failures.push(`${rule}: ${message}`);
const read = (file) => fs.readFileSync(file, 'utf8');

function walk(folder, pattern, found = []) {
  if (!fs.existsSync(folder)) return found;
  for (const entry of fs.readdirSync(folder, { withFileTypes: true })) {
    const file = path.join(folder, entry.name);
    if (entry.isDirectory()) { if (!/^(bin|obj|node_modules|lib)$/.test(entry.name)) walk(file, pattern, found); }
    else if (pattern.test(entry.name) && !/\.min\.|bundle/.test(entry.name)) found.push(file);
  }
  return found;
}
const name = (file) => path.relative(web, file).replace(/\\/g, '/');
const views = [...walk(path.join(web, 'Views'), /\.cshtml$/), ...walk(path.join(web, 'Areas'), /\.cshtml$/)];
const styles = walk(path.join(web, 'wwwroot'), /\.css$/);
const scripts = walk(path.join(web, 'wwwroot'), /\.js$/);

// 1. The design documents must describe the same identity. A retired name may appear only on a line that says it is retired.
for (const doc of [path.join(repo, 'AGENTS.md'), path.join(mvc, 'docs', 'ORBIT-UI.md'), path.join(mvc, 'docs', 'DESIGN-SYSTEM.md'), path.join(mvc, 'docs', 'UI-COMPONENTS.md')]) {
  if (!fs.existsSync(doc)) continue;
  const text = read(doc);
  if (!/Aqua Horizon/.test(text) || !/Midnight Orbit/.test(text)) fail('documents', `${path.basename(doc)} does not name the approved identity (Aqua Horizon and Midnight Orbit)`);
  for (const line of text.split('\n')) {
    const old = line.match(/Lagoon|Meridian(?!\.css)|Emerald|Aqua (&|and) Teal|First Light|Deep Space/i);   // meridian.css is only a historical file name
    if (old && !/retired/i.test(line)) fail('documents', `${path.basename(doc)} presents the retired "${old[0]}" without saying it is retired`);
  }
}

// 2. The palette changes only with the owner's approval: update these lists in the same approved change.
const tokens = read(path.join(web, 'wwwroot', 'shared', 'orbit-tokens.css')).toUpperCase();
for (const colour of ['#062F3B', '#006B73', '#20D5CF', '#DDF5F4', '#F3F9FA', '#FFFFFF', '#102F3B', '#617D86', '#07141F', '#102630', '#06212D', '#9BB7C2'])
  if (!tokens.includes(colour)) fail('palette', `approved colour ${colour} is no longer in orbit-tokens.css`);
const theme = read(path.join(web, 'Ai', 'TeacherStudio', 'PresentationEngine', 'Theme', 'OrbitDeckTheme.cs'));
for (const [role, colour] of [['Primary', '006B73'], ['Accent', '20D5CF'], ['Navy', '062F3B'], ['BgLight', 'F3F9FA']])
  if (!theme.includes(`${role} = "${colour}"`)) fail('palette', `export colour ${role} differs from the web palette (${colour})`);
// The slide icons are pictures with their colour baked in, which no text scan can see.
const iconRoot = path.join(web, 'Ai', 'TeacherStudio', 'PresentationEngine', 'Assets', 'Icons');
for (const [tint, colour] of [['teal', '006B73'], ['navy', '062F3B'], ['white', 'FFFFFF']]) {
  const off = fs.readdirSync(path.join(iconRoot, tint)).filter((file) => file.endsWith('.png') && solidColour(path.join(iconRoot, tint, file)) !== colour);
  if (off.length) fail('palette', `${off.length} ${tint} slide icon(s) are not ${colour}, for example ${off[0]}`);
}
// The colour of the first solid pixel of an 8-bit RGBA PNG.
function solidColour(file) {
  const png = fs.readFileSync(file), data = [];
  for (let at = 8; at < png.length; at += 12 + png.readUInt32BE(at))
    if (png.toString('ascii', at + 4, at + 8) === 'IDAT') data.push(png.subarray(at + 8, at + 8 + png.readUInt32BE(at)));
  const width = png.readUInt32BE(16) * 4, raw = require('zlib').inflateSync(Buffer.concat(data));
  const above = Buffer.alloc(width), line = Buffer.alloc(width);
  for (let y = 0; y < png.readUInt32BE(20); y++) {
    const filter = raw[y * (width + 1)];
    for (let x = 0; x < width; x++) {
      const left = x >= 4 ? line[x - 4] : 0, up = above[x], corner = x >= 4 ? above[x - 4] : 0;
      const guess = left + up - corner, a = Math.abs(guess - left), b = Math.abs(guess - up), c = Math.abs(guess - corner);
      const predicted = [0, left, up, (left + up) >> 1, a <= b && a <= c ? left : b <= c ? up : corner][filter];
      line[x] = (raw[y * (width + 1) + 1 + x] + predicted) & 255;
      if (x % 4 === 3 && line[x] === 255) return line.toString('hex', x - 3, x).toUpperCase();
    }
    line.copy(above);
  }
  return null;
}
for (const asset of ['orbit-logo.svg', 'orbit-logo-dark.svg', 'orbit-symbol.svg', 'orbit-symbol-dark.svg', 'favicon.svg'])
  if (!fs.existsSync(path.join(web, 'wwwroot', 'brand', asset))) fail('logo', `wwwroot/brand/${asset} is missing`);

// 3. A shared stylesheet is linked once.
const shellSheets = /shared\/(portal-shell|workspace-shell|orbit-components|orbit-ui|orbit-tokens|meridian)\.css/;
for (const file of views) {
  const text = read(file);
  const links = [...text.matchAll(/<link\b[^>]*rel="stylesheet"[^>]*href="~?\.{0,2}([^"?]+)/g)].map((match) => match[1]);
  const twice = links.filter((href, index) => links.indexOf(href) !== index);
  // Two links to one file are allowed only when they sit in different branches of the view, which this cannot see: none do today.
  if (twice.length) fail('stylesheets', `${name(file)} links ${twice[0]} twice`);
  const hasShell = /ViewData\["Shell"\]\s*=\s*"(full|rail)"/.test(text) && !/_OrbitLayout\.cshtml$/.test(file);
  if (!hasShell) continue;
  for (const line of text.split('\n'))
    if (/<link\b/.test(line) && shellSheets.test(line) && !line.includes('WorkspaceShell.Active'))
      fail('stylesheets', `${name(file)} links a shell stylesheet the layout already links: ${line.trim().slice(0, 90)}`);
}

// 4. The server renders the only sidebar, and menu items come from WorkspaceNavigation.cs.
for (const file of scripts) {
  const text = read(file);
  if (/\.id\s*=\s*["']orbit-rail["']/.test(text) || /id=["']orbit-rail["']/.test(text))
    fail('sidebar', `${name(file)} builds a sidebar in JavaScript`);
}

// 5. Exports take their colours from one theme file.
const exportCode = [...walk(path.join(web, 'Reports'), /\.cs$/), ...walk(path.join(web, 'Ai', 'TeacherStudio'), /\.cs$/)];
for (const file of exportCode) {
  if (/OrbitDeckTheme\.cs$/.test(file)) continue;
  const literal = read(file).match(/"#?[0-9A-Fa-f]{6}"/);
  if (literal && /[A-Fa-f]|999999|000000|FFFFFF/.test(literal[0])) fail('exports', `${name(file)} holds the colour ${literal[0]}; add it to OrbitDeckTheme.cs`);
}

// 6. Shared styles keep visible keyboard focus and respect reduced motion.
for (const sheet of ['orbit-components.css', 'orbit-ui.css', 'workspace-shell.css']) {
  const text = read(path.join(web, 'wwwroot', 'shared', sheet));
  if (!text.includes(':focus-visible')) fail('accessibility', `${sheet} has no :focus-visible style`);
  if (!text.includes('prefers-reduced-motion')) fail('accessibility', `${sheet} has no reduced-motion rule`);
}

// 7. Counted debt: may only go down.
const sharedStyles = /shared\/(orbit-tokens|orbit-components|orbit-ui|orbit-combo|workspace-shell|portal-shell|ai-chatbot)\.css$/;
const counts = { colours: {}, overrides: {}, layers: {}, toasts: {}, unnamedDialogs: {}, imagesWithoutAlt: {}, unnamedIconButtons: {} };
const add = (kind, file, count) => { if (count) counts[kind][name(file)] = count; };
for (const file of styles) {
  if (sharedStyles.test(name(file))) continue;
  const text = read(file).replace(/\/\*[\s\S]*?\*\//g, '');
  add('colours', file, (text.match(/#[0-9a-fA-F]{3,8}\b(?![^{}]*\{)|rgba?\(/g) || []).length);
  add('overrides', file, (text.match(/(^|[\s,}>+~])(#orbit-rail|#orbit-mobile-toggle|\.o-(btn|card|input|select|modal|table|badge|pagehead|state|kpi|toast)|\.oc-[a-z]+)(?=[\s.:,{[#>])[^{}]*\{/g) || []).length);
  add('layers', file, (text.match(/z-index:\s*-?\d+/g) || []).length);
}
for (const file of views) {
  const text = read(file);
  add('colours', file, (text.match(/style="[^"]*(#[0-9a-fA-F]{3,8}\b|rgba?\()[^"]*"/g) || []).length);
  add('unnamedDialogs', file, (text.match(/<dialog\b(?![^>]*aria-label)[^>]*>/g) || []).length);
  add('imagesWithoutAlt', file, (text.match(/<img\b(?![^>]*\balt\s*=)[^>]*>/g) || []).length);
  add('unnamedIconButtons', file, (text.match(/<button\b(?=[^>]*o-iconbtn)(?![^>]*(aria-label|title))[^>]*>/g) || []).length);
}
for (const file of scripts)
  if (!/orbit-ui\.js$/.test(file)) add('toasts', file, (read(file).match(/function\s+(toast|showToast)\s*\(/g) || []).length);

if (update) {
  fs.writeFileSync(baselineFile, JSON.stringify(counts, null, 1) + '\n');
  console.log('Baseline recorded.');
} else if (!fs.existsSync(baselineFile)) {
  fail('baseline', 'design-architecture-baseline.json is missing');
} else {
  const allowed = JSON.parse(read(baselineFile));
  for (const [kind, files] of Object.entries(counts))
    for (const [file, count] of Object.entries(files))
      if (count > (allowed[kind]?.[file] ?? 0)) fail(kind, `${file} has ${count}, the recorded limit is ${allowed[kind]?.[file] ?? 0}`);
}

failures.forEach((message) => console.error('FAIL ' + message));
const total = Object.fromEntries(Object.entries(counts).map(([kind, files]) => [kind, Object.values(files).reduce((a, b) => a + b, 0)]));
console.log(`design architecture guard: ${failures.length} failure(s). Recorded debt: ${Object.entries(total).map(([k, v]) => `${k} ${v}`).join(', ')}`);
process.exit(failures.length ? 1 : 0);
