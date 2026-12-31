// Palette guard:  node tests/design-palette-scan.cjs
// Fails when a stylesheet, view or script hardcodes one of the RETIRED brand colours (the former Emerald, Lagoon and
// Aqua & Teal identities).
// All brand colour values live in wwwroot/shared/orbit-tokens.css only; everything else uses the --ds-* tokens.
// Neutral colours (white, black, colours inside illustrations) are not policed here; use a token when one exists.
const fs = require('node:fs');
const path = require('node:path');

const root = path.join(__dirname, '..', 'Orbit.Web');
const retired = ['047857', '059669', '10b981', '34d399', '6ee7b7', 'a7f3d0', 'd1fae5', 'ecfdf5', '064e3b', '065f46', '06251d', '0c3027', '03150f',
  '0f766e', '0d9488', '22d3ee', '0891b2', '0e7490', '67e8f9',
  // Lagoon
  '006d68', '54cbbe', 'f5fcfa', '102339', '6fe6cf', '67ecd2', '0b1921', '004d48', 'd6f5ec', 'a8f6e7', '122731',
  // Aqua & Teal
  '4fa3a5', '85ced1', 'dce8eb', '121a24', '2e7577'];
const skippedFolders = new Set(['bin', 'obj', 'node_modules', 'lib']);
const pattern = new RegExp('#(' + retired.join('|') + ')\\b', 'i');
const hits = [];

function scan(folder) {
  for (const entry of fs.readdirSync(folder, { withFileTypes: true })) {
    const file = path.join(folder, entry.name);
    if (entry.isDirectory()) { if (!skippedFolders.has(entry.name)) scan(file); continue; }
    if (!/\.(css|cshtml|js)$/.test(entry.name) || entry.name === 'orbit-tokens.css' || entry.name.endsWith('.bundle.js')) continue;
    fs.readFileSync(file, 'utf8').split('\n').forEach((line, index) => {
      const found = line.match(pattern);
      if (found) hits.push(`${path.relative(root, file)}:${index + 1} uses the retired colour ${found[0]}`);
    });
  }
}
scan(root);
hits.forEach((hit) => console.error('FAIL ' + hit));
console.log(`palette scan: ${hits.length} retired colour literal(s) outside orbit-tokens.css`);
process.exit(hits.length === 0 ? 0 : 1);
