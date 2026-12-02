// Merges a JSON file of  "Key": ["arabic", "english"]  into tools/localization/<target>.json.
// node tools/localization/add-keys.cjs <workspace|shared> <extra.json>
const fs = require('fs'), path = require('path');
const [target, extra] = process.argv.slice(2);
const file = path.join(__dirname, target + '.json');
const base = fs.existsSync(file) ? JSON.parse(fs.readFileSync(file, 'utf8')) : {};
const add = JSON.parse(fs.readFileSync(extra, 'utf8'));
let n = 0;
for (const [k, v] of Object.entries(add)) { base[k] = v; n++; }
fs.writeFileSync(file, JSON.stringify(base, null, 2) + '\n');
console.log('merged', n, 'keys into', target);
