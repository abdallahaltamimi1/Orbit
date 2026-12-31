// Localization contract check: node tests/localization-contract.cjs
// 1) every resource has the same keys in the Arabic (neutral) and English files, with no empty values
// 2) every literal key used as L["Key"] in a view (with SharedResource or WorkspaceResource injected) exists in that resource
// 3) no view reads .Value of an HTML localizer lookup that has arguments: that returns "{0}" instead of the number
const fs = require('fs'), path = require('path');
const root = path.join(__dirname, '..', 'Orbit.Web');
const read = (f) => fs.readFileSync(f, 'utf8');
const keys = (f) => {
  const map = new Map();
  for (const m of read(f).matchAll(/<data name="([^"]+)"[^>]*>\s*<value>([\s\S]*?)<\/value>/g)) map.set(m[1], m[2]);
  return map;
};
let failures = 0;
const fail = (msg) => { failures++; console.error('FAIL ' + msg); };
const res = {};
const resourceNames = fs.readdirSync(path.join(root, 'Resources')).filter((f) => /Resource\.resx$/.test(f)).map((f) => f.replace('.resx', ''));
for (const name of resourceNames) {
  const ar = keys(path.join(root, 'Resources', name + '.resx'));
  const en = keys(path.join(root, 'Resources', name + '.en.resx'));
  res[name] = ar;
  for (const k of ar.keys()) if (!en.has(k)) fail(`${name}: "${k}" missing in English`);
  for (const k of en.keys()) if (!ar.has(k)) fail(`${name}: "${k}" missing in Arabic`);
  for (const [k, v] of [...ar, ...en]) if (!v.trim()) fail(`${name}: "${k}" has an empty value`);
  console.log(`${name}: ${ar.size} keys (ar) / ${en.size} keys (en)`);
}
const walk = (dir, out = []) => {
  for (const e of fs.readdirSync(dir, { withFileTypes: true })) {
    if (['bin', 'obj', 'wwwroot', 'Resources'].includes(e.name)) continue;
    const p = path.join(dir, e.name);
    e.isDirectory() ? walk(p, out) : /\.cshtml$/.test(e.name) && out.push(p);
  }
  return out;
};
let used = 0;
for (const file of walk(root)) {
  const text = read(file);
  const injected = /@inject\s+(?:IHtmlLocalizer|IStringLocalizer)<(\w+Resource)>\s+(\w+)/g;
  let m;
  while ((m = injected.exec(text))) {
    const [, resource, variable] = m;
    for (const k of text.matchAll(new RegExp(String.raw`\b${variable}\[\s*"([A-Za-z0-9_.]+)"\s*[\],]`, 'g'))) {
      used++;
      if (!res[resource].has(k[1])) fail(`${path.relative(root, file)}: ${resource} has no key "${k[1]}"`);
    }
  }
}
// An HTML localizer fills its arguments only when it is written to the page, never through .Value or .Name.
const htmlLocalizers = (text) => [...text.matchAll(/@inject\s+IHtmlLocalizer<\w+>\s+(\w+)/g)].map((m) => m[1]);
for (const file of walk(root)) {
  const text = read(file);
  const names = new Set(htmlLocalizers(text));
  for (let dir = path.dirname(file); dir.startsWith(root); dir = path.dirname(dir)) {
    const imports = path.join(dir, '_ViewImports.cshtml');
    if (fs.existsSync(imports)) for (const name of htmlLocalizers(read(imports))) names.add(name);
  }
  for (const name of names) {
    const lost = new RegExp(String.raw`\b${name}\[\s*"[A-Za-z0-9_.]+"\s*,(?:[^\[\]]|\[[^\]]*\])*\]\.(?:Value|Name)\b`, 'g');
    for (const m of text.matchAll(lost)) fail(`${path.relative(root, file)}: ${m[0]} loses its arguments; use IStringLocalizer`);
  }
}
console.log(`view key references checked: ${used}`);
if (failures) { console.error(`${failures} failure(s)`); process.exit(1); }
console.log('localization contract: OK');
