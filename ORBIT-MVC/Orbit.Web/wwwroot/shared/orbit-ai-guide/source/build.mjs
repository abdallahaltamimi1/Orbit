// Builds the 3D view: source/view.js -> assets/orbit-ai-guide-3d.js. Run it after every change in this folder:
//   GUIDE_NODE_MODULES=<a node_modules folder with three 0.180 and esbuild> node build.mjs
// The built file stays in the project, so building ORBIT itself needs neither Node nor these packages.
// three.js is MIT licensed; its notice stays at the end of the built file. The robot is ORBIT's own and is made by the code here.
import { createRequire } from "node:module";
import path from "node:path";
import { fileURLToPath } from "node:url";

const modules = process.env.GUIDE_NODE_MODULES;
if (!modules) { console.error("Set GUIDE_NODE_MODULES to a node_modules folder with three and esbuild."); process.exit(1); }
const here = path.dirname(fileURLToPath(import.meta.url)), { build } = createRequire(path.join(modules, "x.js"))("esbuild");
const { metafile } = await build({
  entryPoints: [path.join(here, "view.js")], outfile: path.join(here, "../assets/orbit-ai-guide-3d.js"), bundle: true, minify: true, format: "esm", target: "es2022",
  nodePaths: [modules], legalComments: "eof", metafile: true,
  define: { "window.__THREE__": "window.__ORBIT_GUIDE_THREE__" },    // the home page has its own three.js; without this both would complain
  logLevel: "warning"
});
for (const [file, { bytes }] of Object.entries(metafile.outputs)) console.log(path.basename(file), Math.round(bytes / 1024) + " KB");
