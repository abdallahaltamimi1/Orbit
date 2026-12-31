/** Where the readings live. Both stores have the same methods, so the page does not care whether anything is saved. Neither ever calculates a reading: the server does. */
import { send } from "./dom.js";

/** A student: every step is saved at once and is there again after closing the page. */
export class SavedStore {
  saved = true;
  constructor(experiment, session) { this.experiment = experiment; this.session = session; this.queue = Promise.resolve(); }
  get path() { return `/lab/api/sessions/${this.view.id}`; }
  // One request after the other: two quick steps can then never overwrite each other.
  step(work) { const next = this.queue.then(work, work).then((view) => (this.view = view)); this.queue = next.catch(() => {}); return next; }
  open(again = false) { return this.step(() => this.session && !again ? send("GET", `/lab/api/sessions/${this.session}`) : send("POST", "/lab/api/sessions", { experiment: this.experiment, again })); }
  notes(notes) { return this.step(() => send("PUT", this.path, notes)); }
  measure(settings, handTime) { return this.step(() => send("POST", `${this.path}/readings`, { settings, handTime })); }
  remove(number) { return this.step(() => send("DELETE", `${this.path}/readings/${number}`)); }
  finish() { return this.step(() => send("POST", `${this.path}/finish`)); }
}

/** Everybody else: the page keeps the settings and asks the server for the readings each time. Closing the page forgets them. */
export class TrialStore {
  saved = false;
  constructor(experiment) { this.experiment = experiment; this.clear(); }
  clear() { this.rows = []; this.kept = { prediction: null, observation: "", conclusion: "" }; this.last = null; }
  async ask(finish = false) {
    const view = await send("POST", "/lab/api/try", { experiment: this.experiment, rows: this.rows, ...this.kept, finish });
    return (this.view = this.last ? { ...view, settings: this.last } : view);
  }
  open(again = false) { if (again) this.clear(); return this.ask(); }
  notes({ settings, ...notes }) { if (settings) this.last = settings; for (const [key, value] of Object.entries(notes)) if (value !== undefined) this.kept[key] = value; return this.ask(); }
  measure(settings, handTime) { this.last = settings; this.rows.push({ settings, handTime }); return this.ask(); }
  remove(number) { this.rows.splice(number - 1, 1); return this.ask(); }
  finish() { return this.ask(true); }
}
