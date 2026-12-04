// Adds or replaces keys in a resource pair (Arabic neutral + English) without hand-editing XML.
// Usage: node tools/localization/add-resource-keys.cjs <ResourceName> <keys.json> [--create]
// keys.json: { "Key.Name": ["arabic text", "english text"], ... }. Values may contain {0} placeholders.
const fs = require('fs'), path = require('path');
const [name, file, flag] = process.argv.slice(2);
if (!name || !file) { console.error('usage: add-resource-keys.cjs <ResourceName> <keys.json> [--create]'); process.exit(2); }
const dir = path.join(__dirname, '..', '..', 'Orbit.Web', 'Resources');
const keys = JSON.parse(fs.readFileSync(file, 'utf8'));
const esc = (s) => s.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;');
const header = fs.readFileSync(path.join(dir, 'SharedResource.resx'), 'utf8').split('<data ')[0];

function update(target, index) {
  let text = fs.existsSync(target) ? fs.readFileSync(target, 'utf8') : (flag === '--create' ? header + '</root>\r\n' : null);
  if (text === null) { console.error('missing ' + target + ' (use --create)'); process.exit(2); }
  for (const [key, pair] of Object.entries(keys)) {
    if (!Array.isArray(pair) || pair.length < 2 || !pair[0].trim() || !pair[1].trim()) throw new Error('bad pair for ' + key);
    const line = '  <data name="' + key + '" xml:space="preserve"><value>' + esc(pair[index]) + '</value></data>';
    const start = text.indexOf('  <data name="' + key + '" ');
    if (start >= 0) {
      const end = text.indexOf('</data>', start) + '</data>'.length;
      text = text.slice(0, start) + line + text.slice(end);
    } else {
      const at = text.lastIndexOf('</root>');
      text = text.slice(0, at) + line + '\r\n' + text.slice(at);
    }
  }
  fs.writeFileSync(target, text.replace(/\r?\n/g, '\r\n'), 'utf8');
}

update(path.join(dir, name + '.resx'), 0);
update(path.join(dir, name + '.en.resx'), 1);
const marker = path.join(dir, name + '.cs');
if (!fs.existsSync(marker)) fs.writeFileSync(marker, 'namespace Orbit.Web.Resources;\r\n\r\n/// <summary>' + name.replace('Resource', '') + ' workspace UI copy.</summary>\r\npublic sealed class ' + name + ';\r\n');
console.log(name + ': ' + Object.keys(keys).length + ' key(s) written');
