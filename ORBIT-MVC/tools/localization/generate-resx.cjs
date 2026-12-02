// Generates Orbit.Web/Resources/<Name>.resx (Arabic, neutral) and <Name>.en.resx from tools/localization/<name>.json.
// Each JSON entry is  "Key": ["arabic", "english"].  Run:  node tools/localization/generate-resx.cjs
const fs = require('fs'), path = require('path');
const here = __dirname, out = path.join(here, '..', '..', 'Orbit.Web', 'Resources');
fs.mkdirSync(out, { recursive: true });
const esc = s => String(s).replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;');
const head = `<?xml version="1.0" encoding="utf-8"?>
<root>
  <resheader name="resmimetype"><value>text/microsoft-resx</value></resheader>
  <resheader name="version"><value>2.0</value></resheader>
  <resheader name="reader"><value>System.Resources.ResXResourceReader, System.Windows.Forms, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089</value></resheader>
  <resheader name="writer"><value>System.Resources.ResXResourceWriter, System.Windows.Forms, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089</value></resheader>
`;
const sources = { shared: 'SharedResource', workspace: 'WorkspaceResource' };
for (const [file, name] of Object.entries(sources)) {
  const p = path.join(here, file + '.json');
  if (!fs.existsSync(p)) continue;
  const map = JSON.parse(fs.readFileSync(p, 'utf8'));
  const keys = Object.keys(map);
  for (const [i, suffix] of [[0, ''], [1, '.en']]) {
    const body = keys.map(k => `  <data name="${esc(k)}" xml:space="preserve"><value>${esc(map[k][i])}</value></data>`).join('\n');
    fs.writeFileSync(path.join(out, name + suffix + '.resx'), head + body + '\n</root>\n', 'utf8');
  }
  console.log(name + ': ' + keys.length + ' keys');
}
