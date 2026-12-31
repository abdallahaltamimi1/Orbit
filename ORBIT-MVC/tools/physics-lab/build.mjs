// Builds the laboratory: wwwroot/physics-lab/src -> lab.js and report.js. Run it after every change in src:
//   LAB_NODE_MODULES=<a node_modules folder with three 0.180 and esbuild> node tools/physics-lab/build.mjs
// The built files stay in the project, so building ORBIT itself needs neither Node nor these packages.
// three.js is MIT licensed; its notice stays at the end of lab.js. All models, textures and pictures are ORBIT's own and are drawn by the code in src.
import { createRequire } from "node:module";
import path from "node:path";
import { fileURLToPath } from "node:url";

const modules = process.env.LAB_NODE_MODULES;
if (!modules) { console.error("Set LAB_NODE_MODULES to a node_modules folder with three and esbuild."); process.exit(1); }
const { build } = createRequire(path.join(modules, "x.js"))("esbuild");
const lab = fileURLToPath(new URL("../../Orbit.Web/wwwroot/physics-lab", import.meta.url));
const { metafile } = await build({
  entryPoints: { lab: path.join(lab, "src/app.js"), report: path.join(lab, "src/report.js") }, outdir: lab, bundle: true, minify: true, format: "esm", target: "es2022",
  nodePaths: [modules], legalComments: "eof", metafile: true, logLevel: "warning"
});
for (const [file, { bytes }] of Object.entries(metafile.outputs)) console.log(path.basename(file), Math.round(bytes / 1024) + " KB");
