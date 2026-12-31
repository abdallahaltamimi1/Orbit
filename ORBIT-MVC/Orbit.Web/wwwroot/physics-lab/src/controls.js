/** The controls under the bench: one slider for each variable, one choice for each option. Moving the equipment by hand moves the same controls. */
import { el, figure } from "./dom.js";

export class Controls {
  constructor(experiment, onChange) {
    this.experiment = experiment; this.onChange = onChange; this.settings = {}; this.parts = {};
    this.root = el("div", { class: "pl-controls" }, experiment.variables.map((v) => this.slider(v)), experiment.choices.map((c) => this.choice(c)));
  }

  slider(variable) {
    const id = `pl-${variable.key}`, value = el("output", { for: id });
    const input = el("input", { type: "range", id, min: String(variable.min), max: String(variable.max), step: String(variable.step), oninput: () => this.change(variable.key, Number(input.value)) });
    this.parts[variable.key] = (now) => {
      input.value = String(now); value.replaceChildren(figure(now, variable)); input.setAttribute("aria-valuetext", value.textContent);
      input.style.setProperty("--at", `${(now - variable.min) / (variable.max - variable.min) * 100}%`);
    };
    return el("div", { class: "pl-control", "data-control": variable.key }, el("label", { for: id, text: variable.name }), value, input);
  }

  choice(choice) {
    const id = `pl-${choice.key}`;
    if (choice.options.length > 3) {
      const select = el("select", { class: "o-select", id, onchange: () => this.change(choice.key, select.value) }, choice.options.map((o) => el("option", { value: o.key, text: o.name })));
      this.parts[choice.key] = (now) => { select.value = now; };
      return el("div", { class: "pl-control", "data-control": choice.key }, el("label", { for: id, text: choice.name }), select);
    }
    const buttons = choice.options.map((o) => el("button", { type: "button", "data-value": o.key, text: o.name, onclick: () => this.change(choice.key, o.key) }));
    this.parts[choice.key] = (now) => { for (const button of buttons) button.setAttribute("aria-pressed", String(button.dataset.value === now)); };
    return el("div", { class: "pl-control", "data-control": choice.key }, el("span", { id, text: choice.name }), el("div", { class: "o-seg", role: "group", "aria-labelledby": id }, buttons));
  }

  /** From a control or from a hand on the equipment. A number goes to the nearest step inside the range, as on a real instrument. */
  change(key, raw) {
    const variable = this.experiment.variables.find((v) => v.key === key);
    const value = variable ? Number((variable.min + Math.round((Math.min(variable.max, Math.max(variable.min, raw)) - variable.min) / variable.step) * variable.step).toFixed(6)) : raw;
    if (this.disabled || value === this.settings[key]) return;
    this.show({ ...this.settings, [key]: value });
    this.onChange(this.settings, key);
  }

  show(settings) {
    this.settings = { ...settings };
    for (const [key, value] of Object.entries(settings)) this.parts[key]?.(value);
    // A mirror has no material: that choice would do nothing.
    this.root.querySelector('[data-control="material"]')?.toggleAttribute("hidden", settings.setup === "mirror");
  }

  disable(disabled) { this.disabled = disabled; for (const control of this.root.querySelectorAll("input, select, button")) control.disabled = disabled; }
}
