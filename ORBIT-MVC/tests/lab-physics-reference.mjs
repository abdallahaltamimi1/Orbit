// The page moves the equipment with physics.js; the server calculates every reading with LabPhysics.cs.
//   node tests/lab-physics-reference.mjs           writes what physics.js gives for many settings
//   node tests/lab-physics-reference.mjs --check   fails when the saved file no longer fits physics.js
// LabChecks.cs compares the same settings with the server, so the two can never drift apart.
import fs from "node:fs";
import * as P from "../Orbit.Web/wwwroot/physics-lab/src/physics.js";

const file = new URL("./lab-physics-reference.json", import.meta.url), rows = [];
const add = (experiment, settings, values) => rows.push({ experiment, settings, values });
const range = (from, to, step) => Array.from({ length: Math.round((to - from) / step) + 1 }, (_, i) => Number((from + i * step).toFixed(6)));

for (const cart of range(0.25, 1.25, 0.25)) for (const hanging of [0.01, 0.03, 0.05, 0.1]) for (const friction of ["none", "light", "strong"]) for (const distance of [0.2, 0.6, 0.8]) {
  const time = P.newton({ cart, hanging, friction, distance }).time;
  add("newton", { cart, hanging, friction, distance }, { time: time === null ? null : P.reading(time, 0.001) });
}
for (const height of range(0.2, 1.5, 0.05)) for (const ball of Object.keys(P.BALLS)) add("freefall", { height, ball }, { time: P.reading(P.freefall({ height, ball }).time, 0.0001) });
for (const voltage of range(0, 12, 0.5)) for (const component of ["r47", "r100", "r220", "lamp"]) for (const [meters, circuit] of [["right", "closed"], ["swapped", "closed"], ["right", "open"]]) {
  const { volts, amps } = P.ohm({ voltage, component, meters, circuit });
  add("ohm", { voltage, component, meters, circuit }, { volts: P.reading(volts, 0.01), amps: P.reading(amps, 0.0001) });
}
for (const length of range(0.2, 1.2, 0.1)) for (const angle of [5, 10, 30, 60]) for (const swings of [1, 5, 20]) add("pendulum", { length, angle, swings, bob: "brass" }, { time: P.reading(P.pendulum({ length, angle, swings }).time, 0.001) });
for (const angle of range(0, 80, 4)) for (const material of Object.keys(P.INDEX)) for (const setup of ["mirror", "into", "out"]) {
  const { reflected, refracted } = P.light({ setup, angle, material });
  add("light", { setup, angle, material }, { reflected, refracted: refracted === null ? null : P.reading(refracted, 0.5) });
}

const text = JSON.stringify(rows).replaceAll("},{\"experiment", "},\n{\"experiment") + "\n";
if (process.argv.includes("--check")) {
  if (!fs.existsSync(file) || fs.readFileSync(file, "utf8").replaceAll("\r\n", "\n") !== text) { console.error("tests/lab-physics-reference.json does not fit physics.js. Run the script without --check."); process.exit(1); }
  console.log(`Laboratory reference OK (${rows.length} settings).`);
} else { fs.writeFileSync(file, text); console.log(`${rows.length} settings written.`); }
