const fs=require('node:fs');
const [source,root,route,name]=process.argv.slice(2);
const html=fs.readFileSync(source+'/'+route,'utf8');
const match=html.match(/<html\s+([^>]+)>[\s\S]*?<head>([\s\S]*?)<\/head>[\s\S]*?<body([^>]*)>([\s\S]*?)<\/body>/i);
if(!match)throw Error('Unexpected page structure: '+route);
const escape=value=>value.replaceAll('@','@@');
const literal=value=>JSON.stringify(value.replace(/\r?\n\s*/g,' '));
fs.writeFileSync(root+'/Orbit.Web/Views/Public/'+name+'.cshtml','@{\n    Layout = "_OrbitLayout";\n    ViewData["HtmlAttributes"] = '+literal(match[1])+';\n    ViewData["BodyAttributes"] = '+literal(match[3])+';\n    ViewData["AssetBase"] = "/'+route+'";\n}\n@section Head {\n'+escape(match[2])+'\n}\n'+escape(match[4]));
