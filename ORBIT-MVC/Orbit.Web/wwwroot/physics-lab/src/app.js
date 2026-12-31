/** One experiment: connects the bench (stage and scene), the controls, the panel and the place where the readings live. */
import { Stage } from "./stage.js";
import * as newton from "./experiments/newton.js";
import * as freefall from "./experiments/freefall.js";
import * as ohm from "./experiments/ohm.js";
import * as pendulum from "./experiments/pendulum.js";
import * as light from "./experiments/light.js";
import { Trace } from "./chart.js";
import { Controls } from "./controls.js";
import { el, figure, readPage, speaker } from "./dom.js";
import { Panel } from "./panel.js";
import { SavedStore, TrialStore } from "./store.js";
import { Tutor } from "./tutor.js";

/** Registry: a new experiment adds its scene here, under the id of its class on the server. */
const scenes = { newton, freefall, ohm, pendulum, light };
/** How the live values of a run are shown. */
const LIVE = {
  t: { unit: "s", decimals: 2 }, speed: { unit: "m/s", decimals: 2 }, travel: { unit: "cm", scale: 100, decimals: 0 }, height: { unit: "cm", scale: 100, decimals: 0 }, angle: { unit: "°", decimals: 0 }, swings: { decimals: 0 },
  volts: { unit: "V", decimals: 2 }, amps: { unit: "mA", scale: 1000, decimals: 1 }, reflected: { unit: "°", decimals: 1 }, refracted: { unit: "°", decimals: 1 }
};

const page = readPage(), { experiment, icons } = page, t = speaker(page.texts), root = document.querySelector("[data-lab]"), find = (name) => root.querySelector(`[data-${name}]`);
const store = page.saved ? new SavedStore(experiment.id, page.session) : new TrialStore(experiment.id);
const say = (message, tone) => window.OrbitUI?.toast(message, tone ? { tone } : undefined);

// ---- The bench -------------------------------------------------------------------------------------------------------------------------------

const host = find("stage"), mood = () => (experiment.id === "light" ? "dim" : document.documentElement.dataset.theme === "dark" ? "evening" : "day");
let stage, scene;
const live = el("dl", { class: "pl-live", dir: "auto" }), tip = el("p", { class: "pl-tip", hidden: true }), plot = el("canvas", {}), curve = el("figure", { class: "pl-trace", "aria-hidden": "true", hidden: true }, el("figcaption", {}), plot), trace = new Trace(plot);

function build() {
  stage = new Stage(host, { mood: mood() });
  scene = scenes[experiment.id].build(stage);
  // The bench stands ready with the first settings while the saved ones are still on their way.
  scene.set(Object.fromEntries([...experiment.variables.map((v) => [v.key, v.default]), ...experiment.choices.map((c) => [c.key, c.options[0].key])]));
  stage.look(scene.view);
  if (scene.trace) curve.firstChild.textContent = `${t(`Live.${scene.trace.y}`)} / ${t(`Live.${scene.trace.x}`)}`;
  Object.assign(scene, {
    onChange: (key, value) => controls.change(key, value), onRun: () => run(), onLive: show, onDone: finished,
    onWatch: ({ running, time }) => { watch.textContent = t(running ? "Watch.Stop" : "Watch.Start"); if (!running) { handTime = time; buttons(); } }
  });
  stage.onHover = (part, event) => {
    const key = part && (page.texts[`Part.${part}.${experiment.id}`] ? `Part.${part}.${experiment.id}` : `Part.${part}`), box = host.getBoundingClientRect();
    tip.hidden = !part || event.pointerType === "touch"; if (tip.hidden) return;
    tip.textContent = t(key); tip.style.left = `${Math.min(event.clientX - box.left + 14, box.width - tip.offsetWidth - 8)}px`; tip.style.top = `${Math.max(event.clientY - box.top - 40, 8)}px`;
  };
  new MutationObserver(() => stage.setLight(mood())).observe(document.documentElement, { attributeFilter: ["data-theme"] });
}

/** The figures at the edge of the bench. They are the display of the running scene; the reading itself comes from the server. */
function show(values) {
  const keys = Object.keys(values).filter((key) => LIVE[key] && !(experiment.id === "light" && (key === "angle" || controls.settings.setup === "mirror" && key === "refracted")));
  if (live.dataset.keys !== keys.join()) { live.dataset.keys = keys.join(); live.replaceChildren(...keys.map((key) => el("div", {}, el("dt", { text: t(`Live.${key}`) }), el("dd", { "data-live": key })))); }
  for (const key of keys) live.querySelector(`[data-live="${key}"]`).replaceChildren(key === "refracted" && values[key] === null ? t("Live.none") : figure(values[key], LIVE[key]));
  if (scene.trace && scene.running) { curve.hidden = false; trace.add(values[scene.trace.x], values[scene.trace.y]); }
}

// ---- Running and recording ----------------------------------------------------------------------------------------------------------------------

let handTime = null, ready = false, allowed = false, busy = false;
const runs = `Run.${experiment.id}` in page.texts;
const controls = new Controls(experiment, (settings) => { handTime = null; ready = !runs; scene.set(settings); clearLive(); buttons(); keep({ settings }); });
const go = el("button", { type: "button", class: "o-btn", onclick: () => run() }), record = el("button", { type: "button", class: "o-btn", text: t("Record"), onclick: () => measure() });
const back = el("button", { type: "button", class: "o-btn ghost", text: t("Reset"), onclick: () => { scene.reset(); handTime = null; ready = false; clearLive(); buttons(); } });
const watch = el("button", { type: "button", class: "o-btn secondary", text: t("Watch.Start"), onclick: () => scene.pressWatch() });

function clearLive() { trace.clear(); curve.hidden = true; if (runs) show(Object.fromEntries({ newton: ["t", "speed", "travel"], freefall: ["t", "height", "speed"], pendulum: ["t", "angle", "swings"] }[experiment.id].map((key) => [key, key === "height" || key === "angle" ? controls.settings[key] : 0]))); }

/** One main button at a time: first run, then record. */
function buttons() {
  const over = store.view?.status === "Completed", full = store.view?.rows.length >= experiment.maxRows;
  go.textContent = t(ready ? "Again" : `Run.${experiment.id}`); go.classList.toggle("secondary", ready); go.disabled = over || busy || scene.running;
  record.disabled = over || busy || !ready || full; record.classList.toggle("secondary", !ready); back.disabled = over || busy;
  controls.disable(over || busy);
}

/** Labs are metered for some plans. The first use of the page asks once; a student is never charged for it. */
async function mayStart() { return allowed ||= window.OrbitMvcSubscriptions ? await window.OrbitMvcSubscriptions.startLab() : true; }

async function run() {
  if (!runs || store.view?.status === "Completed" || scene.running || busy || !await mayStart()) return;
  ready = false; handTime = null; trace.clear();
  if (scene.run().still) { say(t("NotMoved")); ready = true; }
  buttons();
}
function finished() { ready = true; buttons(); }

async function measure() {
  if (busy || !await mayStart()) return;
  if (store.view.prediction === null) { predict(true); return; }
  const before = store.view.findings.filter((f) => f.kind === "Mistake").length;
  const view = await work(() => store.measure({ ...controls.settings }, handTime));
  if (!view) return;
  if (runs) { ready = false; handTime = null; }
  // Something to look at again is marked where the tutor can explain it; nothing pops up over the bench.
  if (view.findings.filter((f) => f.kind === "Mistake").length > before) panel.mark("tutor");
  if (view.missing.every((m) => m === "Conclusion")) panel.mark("conclusion");
  if (matchMedia("(min-width: 901px)").matches) panel.show("rows"); else panel.mark("rows");
  buttons();
}

// ---- Saving -------------------------------------------------------------------------------------------------------------------------------------

const status = find("saved");
let waiting = {}, timer = 0;

/** Settings and texts are saved a moment after the last change, not at every step of a slider. */
function keep(notes) { if (store.view?.status !== "Active") return; Object.assign(waiting, notes); clearTimeout(timer); if (store.saved) status.textContent = t("Saving"); timer = setTimeout(flush, 900); }
async function flush() {
  clearTimeout(timer); if (!Object.keys(waiting).length) return;
  const notes = waiting; waiting = {};
  try { await store.notes(notes); if ("conclusion" in notes) panel.left(store.view.missing); if (store.saved) status.textContent = t("Saved"); } catch (error) { problem(error); }
}

/** One change at a time: saves what is waiting, does the work, and draws the answer. */
async function work(step) {
  busy = true; buttons();
  try { await flush(); const view = await step(); panel.draw(view); if (store.saved) status.textContent = t("Saved"); return view; }
  catch (error) { problem(error); return null; }
  finally { busy = false; buttons(); }
}
function problem(error) {
  if (store.saved) status.textContent = "";
  say(error.message || t("Failed"), "danger");
  if (error.view) { store.view = error.view; panel.draw(error.view); controls.show(error.view.settings); scene.set(error.view.settings); }
}
addEventListener("pagehide", () => { if (store.saved && Object.keys(waiting).length) { clearTimeout(timer); fetch(store.path, { method: "PUT", keepalive: true, credentials: "same-origin", headers: { "Content-Type": "application/json", RequestVerificationToken: document.querySelector('input[name="__RequestVerificationToken"]').value }, body: JSON.stringify(waiting) }); waiting = {}; } });

// ---- The prediction, asked on the bench before the first reading ----------------------------------------------------------------------------------

let question = null;
function predict(urgent = false) {
  if (question) { question.classList.add("urgent"); question.querySelector("button").focus(); return; }
  const close = () => { question.remove(); question = null; };
  question = el("section", { class: "pl-predict", "aria-labelledby": "pl-predict-title" }, el("small", { text: t(urgent ? "PredictFirst" : "BeforeYouStart") }), el("h2", { id: "pl-predict-title", text: experiment.prediction.question }),
    el("div", { class: "pl-options" }, experiment.prediction.options.map((o) => el("button", { type: "button", class: "o-btn secondary", text: o.name, onclick: async () => { if (await work(() => store.notes({ prediction: o.key }))) { close(); if (urgent && ready) measure(); } } }))),
    el("button", { type: "button", class: "o-btn ghost sm", text: t("ExploreFirst"), onclick: close }));
  host.append(question); if (urgent) question.querySelector("button").focus();
}

// ---- The page -------------------------------------------------------------------------------------------------------------------------------------

const tutor = new Tutor({ experiment, saved: page.saved, texts: t, icons, store, prepare: flush });
const panel = new Panel(find("panel"), { experiment, texts: t, icons, tutor, actions: {
  remove: (number) => work(() => store.remove(number)), write: (notes) => { keep(notes); if ("conclusion" in notes) panel.left(store.view.missing); }, repeat: () => begin(true),
  finish: async () => { if (await work(() => store.finish())) panel.pages.conclusion.scrollTop = 0; }
} });

async function begin(again = false) {
  const view = await work(() => store.open(again)); if (!view) return;
  controls.show(view.settings); scene.set(view.settings); ready = !runs; handTime = null; clearLive(); if (!runs) scene.set(view.settings); buttons();
  question?.remove(); question = null;
  if (view.status === "Completed") panel.show("conclusion"); else { panel.show("rows"); if (view.prediction === null) predict(); }
  if (!store.saved) status.textContent = t("NotSaved");
}

function screen() {
  const zoom = (name, sign, act) => el("button", { type: "button", "aria-label": t(name), title: t(name), text: sign, onclick: act });
  host.append(live, curve, tip, el("div", { class: "pl-view" }, zoom("ZoomIn", "+", () => stage.zoom(0.8)), zoom("ZoomOut", "−", () => stage.zoom(1.25)), zoom("Home", "⟲", () => stage.home())));
  find("dock").append(controls.root, el("div", { class: "pl-actions" }, runs && go, record, scene.hasWatch && watch, runs && back));
  const full = find("fullscreen"), toggle = find("panel-toggle");
  const wide = (on) => { root.classList.toggle("wide", on); toggle.setAttribute("aria-pressed", String(!on)); };
  toggle.addEventListener("click", () => wide(!root.classList.contains("wide")));
  full.addEventListener("click", () => (document.fullscreenElement ? document.exitFullscreen() : root.requestFullscreen?.()));
  // The bench takes the whole screen; the panel is one click away. Esc brings everything back.
  document.addEventListener("fullscreenchange", () => { const on = document.fullscreenElement === root; full.setAttribute("aria-pressed", String(on)); wide(on); });
}

async function main() {
  // Two frames, so that the loading picture is on the screen before the graphics card gets its work.
  await new Promise((resolve) => requestAnimationFrame(() => requestAnimationFrame(resolve)));
  try { build(); } catch (error) { console.error(error); find("loading").replaceChildren(el("span", { text: t("NoWebGl") })); return; }
  screen();
  const again = new URLSearchParams(location.search).has("again"); if (again) history.replaceState(null, "", location.pathname);
  await begin(again);
  find("loading").remove(); root.dataset.ready = "true";
}
main();
