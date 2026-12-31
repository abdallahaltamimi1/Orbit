/** The panel beside the bench: readings with their graph, the conclusion, and the tutor. It draws what the server sent and calculates nothing. */
import { el, figure, icon } from "./dom.js";
import { graphOf } from "./chart.js";

export class Panel {
  constructor(host, { experiment, texts: t, icons, tutor, actions }) {
    Object.assign(this, { host, experiment, t, icons, tutor, actions }); this.graph = experiment.graphs[0].key;
    this.pages = { rows: el("div", { class: "pl-page" }), conclusion: el("div", { class: "pl-page" }), tutor: el("div", { class: "pl-page pl-page-tutor" }, tutor.root) };
    const names = { rows: t("Rows"), conclusion: t("Conclude"), tutor: tutor.saved ? t("Tutor") : t("Guide") };
    this.tabs = Object.keys(this.pages).map((key) => el("button", { type: "button", class: "o-tab", role: "tab", id: `pl-tab-${key}`, "aria-controls": `pl-page-${key}`, "data-tab": key, onclick: () => this.show(key), onkeydown: (e) => this.arrow(e) }, el("span", { text: names[key] }), el("i", { class: "pl-dot", hidden: true })));
    for (const [key, page] of Object.entries(this.pages)) { page.id = `pl-page-${key}`; page.setAttribute("role", "tabpanel"); page.setAttribute("aria-labelledby", `pl-tab-${key}`); }
    host.replaceChildren(el("div", { class: "o-tabs pl-tabs", role: "tablist" }, this.tabs), ...Object.values(this.pages));
    this.conclusion(); this.show("rows");
  }

  show(key) {
    this.open = key;
    for (const tab of this.tabs) { const on = tab.dataset.tab === key; tab.setAttribute("aria-selected", String(on)); tab.tabIndex = on ? 0 : -1; if (on) tab.querySelector(".pl-dot").hidden = true; }
    for (const [name, page] of Object.entries(this.pages)) page.hidden = name !== key;
  }
  arrow(event) {
    const step = { ArrowLeft: -1, ArrowRight: 1 }[event.key]; if (!step) return;
    const forward = getComputedStyle(this.host).direction === "rtl" ? -step : step, next = this.tabs[(this.tabs.indexOf(event.currentTarget) + forward + this.tabs.length) % this.tabs.length];
    this.show(next.dataset.tab); next.focus();
  }
  /** A quiet mark on a tab that has something new. */
  mark(key) { if (this.open !== key) this.tabs.find((tab) => tab.dataset.tab === key).querySelector(".pl-dot").hidden = false; }

  draw(view) {
    this.view = view; this.finished = view.status === "Completed";
    this.pages.rows.replaceChildren(...(view.rows.length ? [this.graphs(), this.findings(), this.table()] : [this.start()]).filter(Boolean));
    this.drawConclusion();
  }

  start() {
    const { t, experiment } = this;
    return el("div", { class: "pl-start" }, el("h2", { text: t("Aim") }), el("p", { text: experiment.aim }), el("h2", { text: t("HowTo") }), el("p", { text: experiment.howTo }), el("p", { class: "pl-small", text: t("Empty") }));
  }

  graphs() {
    const { t, experiment, view } = this, list = experiment.graphs.map((g) => ({ ...g, drawn: graphOf(experiment, view, g) })).filter((g) => g.drawn);
    if (!list.length) return null;
    const shown = list.find((g) => g.key === this.graph) ?? list[0], { svg, fit } = shown.drawn;
    const choose = list.length > 1
      ? el("select", { class: "o-select", "aria-label": t("Graph"), onchange: (e) => { this.graph = e.target.value; this.draw(this.view); } }, list.map((g) => el("option", { value: g.key, text: g.name, selected: g === shown })))
      : el("h2", { text: shown.name });
    return el("section", { class: "pl-graphs" }, choose, svg, fit && el("p", { class: "pl-fit" }, slope(shown, fit, t), el("span", { text: fit.meaning })));
  }

  findings() {
    const { t, view } = this; if (!view.findings.length) return null;
    return el("ul", { class: "pl-findings", "aria-label": t("Findings") }, view.findings.map((f) => el("li", { "data-kind": f.kind }, el("strong", { text: t(`Kind.${f.kind}`) }), " ", el("span", { text: f.text }))));
  }

  table() {
    const { t, experiment, view, finished } = this;
    // A column that never changed only takes room: the setting is visible under the bench.
    const varied = (key) => new Set(view.rows.map((r) => r.settings[key])).size > 1;
    const variables = experiment.variables.filter((v, i) => i === 0 || varied(v.key)), choices = experiment.choices.filter((c) => varied(c.key));
    const columns = experiment.columns.filter((c) => c.key !== "hand" || view.rows.some((r) => r.values.hand !== null));
    const head = (c) => el("th", { scope: "col" }, c.name, c.unit && el("small", {}, el("bdi", { text: c.unit })));
    return el("div", { class: "o-tablewrap" }, el("table", { class: `o-table pl-table${variables.length + choices.length + columns.length > 5 ? " dense" : ""}` },
      el("thead", {}, el("tr", {}, el("th", { scope: "col", text: t("Number") }), variables.map(head), choices.map(head), columns.map(head), !finished && el("td", {}))),
      el("tbody", {}, view.rows.map((row) => el("tr", {}, el("td", { text: String(row.number) }), variables.map((v) => el("td", {}, figure(row.settings[v.key], { ...v, unit: "" }))), choices.map((c) => el("td", { text: c.options.find((o) => o.key === row.settings[c.key]).name })),
        columns.map((c) => el("td", {}, figure(row.values[c.key], { ...c, unit: "" }))),
        !finished && el("td", {}, el("button", { type: "button", class: "o-btn ghost icon sm", "aria-label": t("Remove", row.number), title: t("Remove", row.number), onclick: () => this.actions.remove(row.number) }, icon(this.icons, "trash"))))))));
  }

  // ---- Conclusion: the text boxes stay in the page while it is drawn again, so nothing is lost while typing ------------------------------------

  conclusion() {
    const { t, actions } = this;
    const box = (key) => el("textarea", { class: "o-textarea", rows: "4", maxlength: "1000", id: `pl-${key}`, dir: "auto", oninput: (e) => actions.write({ [key]: e.target.value }) });
    this.boxes = { observation: box("observation"), conclusion: box("conclusion") };
    this.above = el("div", {}); this.below = el("div", { class: "pl-finish" });
    this.pages.conclusion.append(this.above, el("div", { class: "o-field" }, el("label", { for: "pl-observation", text: t("Observation") }), this.boxes.observation), el("div", { class: "o-field" }, el("label", { for: "pl-conclusion", text: t("Conclusion") }), this.boxes.conclusion), this.below);
  }

  drawConclusion() {
    const { t, view, experiment, finished, actions, boxes } = this;
    for (const key of ["observation", "conclusion"]) { if (document.activeElement !== boxes[key]) boxes[key].value = view[key]; boxes[key].readOnly = finished; }
    const chosen = experiment.prediction.options.find((o) => o.key === view.prediction)?.name;
    if (finished) {
      const o = view.outcome;
      this.above.replaceChildren(el("section", { class: `pl-result ${o.right ? "right" : "wrong"}` }, el("h2", { text: t(o.right ? "Right" : "Wrong") }), el("p", { text: experiment.prediction.question }),
        el("dl", { class: "pl-outcome" }, el("div", {}, el("dt", { text: t("Expected") }), el("dd", { text: o.chosen })), !o.right && el("div", {}, el("dt", { text: t("Happened") }), el("dd", { text: o.correct }))), el("p", { text: o.why })));
      this.below.replaceChildren(el("section", {}, el("h2", { text: t("Law") }), el("p", { text: o.law })), el("div", { class: "pl-row" }, view.id && el("a", { class: "o-btn", href: `/lab/report/${view.id}`, text: t("OpenReport") }), el("button", { type: "button", class: "o-btn secondary", text: t("Repeat"), onclick: actions.repeat })));
      return;
    }
    this.above.replaceChildren(...(chosen ? [el("p", { class: "pl-predicted" }, el("small", { text: t("YourPrediction") }), el("span", { text: chosen }))] : []));
    this.left(view.missing);
  }

  /** What is missing. The conclusion counts as soon as it is written, before it is saved. */
  left(missing) {
    const { t, view, experiment, actions } = this, written = this.boxes.conclusion.value.trim().length > 0;
    const left = missing.filter((m) => m !== "Conclusion").concat(written ? [] : ["Conclusion"]);
    this.below.replaceChildren(left.length
      ? el("div", { class: "pl-missing" }, el("strong", { text: t("Missing") }), el("ul", {}, left.map((m) => el("li", { text: m === "Rows" ? t("Missing.Rows", view.rows.length, experiment.minimumRows) : t(`Missing.${m}`) }))))
      : "", el("button", { type: "button", class: "o-btn", text: t("Finish"), disabled: left.length > 0, onclick: actions.finish }));
  }
}

/** "Slope 4.899 m/s²": in SI units, where it is the resistance or half of g, whatever the axes show. */
export function slope(definition, fit, t) {
  return el("strong", {}, `${t("Slope")} `, el("bdi", { dir: "ltr", text: `${Number(fit.slope.toPrecision(4))} ${definition.slopeUnit}`.trim() }));
}
