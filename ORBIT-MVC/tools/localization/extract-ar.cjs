// Lists every distinct run of Arabic text in a view (text nodes, attributes, string literals), with the lines it appears on.
// node tools/localization/extract-ar.cjs <file>
const fs = require('fs');
const text = fs.readFileSync(process.argv[2], 'utf8').split(/\r?\n/);
const re = /[\u0600-\u06FF][\u0600-\u06FF\s\u060C\u061F:.!\u00B7\u2026\-()\/0-9]*[\u0600-\u06FF.!?:\u061F)]|[\u0600-\u06FF]/g;
const seen = new Map();
text.forEach((line, i) => { for (const m of line.matchAll(re)) { const k = m[0].trim(); if (!seen.has(k)) seen.set(k, []); seen.get(k).push(i + 1); } });
for (const [k, lines] of seen) console.log(JSON.stringify(k), 'L' + lines.join(','));
