// Replaces exact Arabic literals in a view with localizer calls and appends the keys to a resource source file.
// node tools/localization/apply-loc.cjs <view> <map.json> <workspace|shared>
// map.json: [ ["arabic literal", "Resource.Key", "English text"], ... ]   (longest literals are replaced first)
const fs = require('fs'), path = require('path');
const [view, mapFile, target = 'workspace'] = process.argv.slice(2);
let src = fs.readFileSync(view, 'utf8');
const map = JSON.parse(fs.readFileSync(mapFile, 'utf8')).sort((a, b) => b[0].length - a[0].length);
const resFile = path.join(__dirname, target + '.json');
const res = fs.existsSync(resFile) ? JSON.parse(fs.readFileSync(resFile, 'utf8')) : {};
let n = 0;
for (const [ar, key, en] of map) {
  if (!src.includes(ar)) { console.log('not found:', ar); continue; }
  src = src.split(ar).join(`@L["${key}"]`);
  res[key] = [ar, en]; n++;
}
const marker = target === 'shared' ? 'SharedResource' : 'WorkspaceResource';
if (!src.includes('IHtmlLocalizer<' + marker + '>')) {
  const inject = `@using Microsoft.AspNetCore.Mvc.Localization\n@using Orbit.Web.Resources\n@inject IHtmlLocalizer<${marker}> L\n`;
  src = /^@model[^\n]*\n/.test(src) ? src.replace(/^(@model[^\n]*\n)/, `$1${inject}`) : inject + src;
}
fs.writeFileSync(view, src);
fs.writeFileSync(resFile, JSON.stringify(res, null, 2) + '\n');
console.log('replaced', n, 'literals in', view);
