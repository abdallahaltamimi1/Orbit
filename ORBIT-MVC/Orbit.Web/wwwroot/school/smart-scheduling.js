/* Smart Timetable. Shared controls, requests, three stages and job progress. */
(() => {
  "use strict";
  const page = document.querySelector("[data-ss]");
  if (!page) return;
  const panel = page.querySelector("#ss-panel");
  const jobBox = page.querySelector("[data-ss-job]");
  const texts = JSON.parse(page.querySelector("[data-ss-texts]").textContent);
  const icons = page.querySelector("[data-ss-icons]").content;
  const token = page.querySelector('input[name="__RequestVerificationToken"]').value;
  const reduce = matchMedia("(prefers-reduced-motion: reduce)");
  const base = page.dataset.ss;
  const PERIODS = 7;

  /** The text for a key, with {0}, {1} filled in. */
  const t = (key, ...values) => (texts[key] ?? key).replace(/\{(\d)\}/g, (_, at) => values[at] ?? "");

  /** Builds an element. Texts are always set as text, so a name from the database can never become markup. */
  function h(tag, props = {}, ...children) {
    const node = document.createElement(tag);
    for (const [name, value] of Object.entries(props)) {
      if (value === null || value === undefined || value === false) continue;
      if (name.startsWith("on")) node.addEventListener(name.slice(2), value);
      else if (name === "class") node.className = value;
      else if (name === "value") node.value = value;
      else if (name === "style") Object.entries(value).forEach(([key, part]) => node.style.setProperty(key, part));
      else node.setAttribute(name, value === true ? "" : value);
    }
    for (const child of children.flat(3)) if (child !== null && child !== undefined && child !== false) node.append(child);
    return node;
  }
  const icon = (name) => icons.querySelector(`[data-icon="${name}"]`).firstElementChild.cloneNode(true);
  const button = (label, onclick, kind = "", symbol = null, props = {}) => h("button", { type: "button", class: `o-btn ${kind}`, onclick, ...props }, symbol && icon(symbol), label);
  const iconButton = (label, symbol, onclick, props = {}) => h("button", { type: "button", class: "o-iconbtn", "aria-label": label, title: label, onclick, ...props }, icon(symbol));
  /** A select. Rows: [value, text] or {label, rows} for a group. */
  function select(rows, value, onchange, props = {}) {
    const option = ([key, text, off]) => h("option", { value: key ?? "", selected: String(key ?? "") === String(value ?? ""), disabled: off }, text);
    return h("select", { class: "o-select", onchange: (event) => onchange(event.target.value || null, event.target), ...props },
      rows.map((row) => Array.isArray(row) ? option(row) : h("optgroup", { label: row.label }, row.rows.map(option))));
  }
  let fields = 0;
  function field(label, control, kind = "", hint = null) {
    const id = `ss-f${++fields}`;
    control.id = id;
    return h("div", { class: `o-field ${kind}` }, h("label", { class: "o-label", for: id }, label), control, hint && h("span", { class: "o-hint" }, hint));
  }
  const empty = (title, text, ...actions) => h("div", { class: "o-card ss-card" }, h("div", { class: "o-state" }, h("span", { class: "o-ico neutral" }, icon("info")), h("h3", {}, title), text && h("p", {}, text), actions.length > 0 && h("div", { class: "ss-row" }, actions)));
  /** Buttons of which one is chosen. */
  const segments = (rows, value, onpick, label) => h("div", { class: "o-seg", role: "group", "aria-label": label }, rows.map(([key, text]) => h("button", { type: "button", "aria-pressed": String(key === value), onclick: () => onpick(key) }, text)));

  const say = (text) => { page.querySelector("[data-ss-say]").textContent = text; };
  const toast = (text, tone = "success") => window.OrbitUI.toast(text, { tone });

  // ---- Requests ----------------------------------------------------------------------------------------------------------------------------
  /** The answer of the server, or an error with its reason. Error fields: status, code, issues. */
  async function request(path, body) {
    let response;
    const upload = body instanceof FormData;
    try {
      response = await fetch(base + path, body === undefined ? { headers: { Accept: "application/json" }, cache: "no-store" } :
        { method: "POST", headers: { ...(!upload && { "Content-Type": "application/json" }), Accept: "application/json", RequestVerificationToken: token }, body: upload ? body : JSON.stringify(body) });
    } catch { throw Object.assign(new Error(t("LoadFailed")), { status: 0 }); }
    const data = response.headers.get("content-type")?.includes("json") ? await response.json() : null;
    if (response.ok && data) return data;
    throw Object.assign(new Error(data?.message || t("Failed")), { status: response.status, code: data?.code, issues: data?.issues || [] });
  }

  /** Runs one change: the control is busy meanwhile, and a refusal is shown with the reason that the server gave. */
  async function run(control, work) {
    if (control?.getAttribute("aria-busy") === "true") return false;
    control?.setAttribute("aria-busy", "true");
    try { await work(); return true; }
    catch (error) {
      toast(error.message, error.status === 409 || error.status === 422 ? "warning" : "danger");
      if (error.code === "Stale") { await load(); toast(t("Plan.Reloaded"), "info"); }
      return false;
    } finally { control?.removeAttribute("aria-busy"); }
  }

  // ---- State -------------------------------------------------------------------------------------------------------------------------------
  const app = {
    page, panel, t, h, icon, button, iconButton, select, field, empty, segments, say, toast, request, run, reduce, PERIODS,
    data: null, plans: { Timetable: null }, job: null, blocked: { Timetable: [] },
    panels: {}, tab: "setup",
    by: {},   // the school's lists as maps, by id
    name: (list, id) => app.by[list]?.get(id)?.name ?? "",
    subjectOf: (id) => app.name("subjects", id),
    slot: (day, period) => day * PERIODS + period - 1,
    canEdit: () => app.data?.canEdit === true
  };
  window.OrbitPlanning = app;

  /** Reads the school again, and the open proposals with it. */
  async function load() {
    const data = await request("/state");
    app.data = data;
    for (const list of ["grades", "sections", "subjects", "teachers", "resources", "assignments"]) app.by[list] = new Map(data[list].map((row) => [row.id, row]));
    const times = data.plans.filter(row => row.kind === "Timetable");
    const open = times.find(row => row.id === app.plans.Timetable?.head.id)
      ?? times.find(row => row.status === "Draft") ?? times.find(row => row.status === "Applied");
    app.plans.Timetable = open ? await request(`/plans/${open.id}`) : null;
    render();
    if (data.job?.kind === "Timetable" && !app.job) follow(data.job);
  }
  app.load = load;

  /** Puts a proposal on the page. The panel compares it with the earlier one to animate what changed. */
  app.show = (plan) => {
    app.previous = app.plans[plan.head.kind]?.head.id === plan.head.id ? app.plans[plan.head.kind] : null;
    app.plans[plan.head.kind] = plan;
    render();
    app.previous = null;
  };
  app.openPlan = async (id) => app.show(await request(`/plans/${id}`));

  // ---- Tabs --------------------------------------------------------------------------------------------------------------------------------
  const tabs = [...page.querySelectorAll("[data-ss-tab]")];
  function go(key, enter = true) {
    if (!Object.hasOwn(app.panels, key)) return;
    if (app.reviewDirty && key !== "review") { toast(t("Flow.Unsaved"), "warning"); return; }
    if (app.tab === "setup" && app.dirty && key !== "setup") { toast(t("Flow.Unsaved"), "warning"); return; }
    app.tab = key;
    try { history.replaceState(history.state, "", `#${key}`); } catch { /* the address is only a convenience */ }
    render(enter);
  }
  app.go = go;
  tabs.forEach((tab, at) => {
    tab.addEventListener("click", () => go(tab.dataset.ssTab));
    tab.addEventListener("keydown", (event) => {
      const step = { ArrowRight: 1, ArrowLeft: -1 }[event.key];
      const next = event.key === "Home" ? 0 : event.key === "End" ? tabs.length - 1 : step ? (at + step * (document.documentElement.dir === "rtl" ? -1 : 1) + tabs.length) % tabs.length : null;
      if (next === null) return;
      event.preventDefault();
      go(tabs[next].dataset.ssTab);
      tabs.find(item => item.dataset.ssTab === app.tab).focus();
    });
  });

  function render(enter = false) {
    for (const tab of tabs) {
      const chosen = tab.dataset.ssTab === app.tab;
      tab.setAttribute("aria-selected", String(chosen));
      tab.tabIndex = chosen ? 0 : -1;
      if (chosen) { panel.setAttribute("aria-labelledby", tab.id); if (enter) tab.scrollIntoView({ block: "nearest", inline: "nearest" }); }
    }
    if (!app.data) return;
    panel.setAttribute("aria-busy", "false");
    const conflicts = app.plans.Timetable?.issues.filter(issue => issue.level === "Conflict").length ?? 0;
    dot("review", conflicts);
    // The scroll position and the focused control survive a redraw after a change.
    const focus = panel.contains(document.activeElement) ? document.activeElement.dataset.keep : null;
    panel.toggleAttribute("data-enter", enter && !reduce.matches);
    panel.replaceChildren(...[app.data.canEdit ? null : h("div", { class: "o-alert info" }, icon("info"), h("span", {}, t("ReadOnly"))),
      app.tab !== "setup" && app.data.sections.length === 0 ? empty(t("NoSections"), null, h("a", { class: "o-btn secondary", href: `${page.dataset.years}/sections` }, t("OpenSections"))) : app.panels[app.tab]()].flat().filter(Boolean));
    if (focus) panel.querySelector(`[data-keep="${CSS.escape(focus)}"]`)?.focus({ preventScroll: true });
    app.after?.();
    app.after = null;
  }
  app.render = render;
  function dot(key, count, quiet = false) {
    const node = page.querySelector(`[data-ss-dot="${key}"]`);
    node.hidden = count === 0;
    node.textContent = count;
    node.classList.toggle("quiet", quiet);
  }

  // ---- Work that runs on the server -----------------------------------------------------------------------------------------------------------
  const stages = ["Reading", "Validating", "Searching", "Verifying", "Saving"];
  app.generate = (control, input) => run(control, async () => {
    app.blocked[input.kind] = [];
    const job = await request("/generate", input);
    follow(job);
    render();
  });

  app.follow = follow;
  /** Asks every second how far the work is. All figures come from the solver; nothing here is estimated. */
  async function follow(job) {
    app.job = job;
    const id = job.id;
    drawJob(job);
    let failures = 0;
    while (!job.over) {
      await new Promise((resolve) => setTimeout(resolve, 450));
      try { job = await request(`/jobs/${id}`); failures = 0; }
      catch (error) {
        if (error.status === 404 || ++failures >= 5) { app.job = null; jobBox.hidden = true; toast(t("Job.Failed"), "danger"); render(); return; }
        continue;
      }
      app.job = job;
      drawJob(job);
    }
    app.job = null;
    jobBox.hidden = true;
    if (job.state === "Done") {
      if (job.adjusts) app.adjusted(job);
      app.plans.Timetable = null;
      try {
        await load();
        if (app.plans.Timetable?.head.id !== job.planId) await app.openPlan(job.planId);
        if (app.tab === "timetable") go("review");
      } catch (error) { toast(error.message, "danger"); return; }
      toast(t("Job.Done"));
      return;
    }
    if (job.adjusts) { app.adjusted(job); render(); return; }
    app.blocked[job.kind] = job.issues ?? [];
    app.explained = job.explanation ?? null;
    if (job.state === "Blocked" && !app.dirty) go("timetable");
    const limit = app.blocked[job.kind].some(issue => issue.code === "SearchLimit");
    toast(t(limit ? "Job.SearchLimit" : `Job.${job.state}`), limit || job.state === "Cancelled" ? "info" : "warning");
    render();
  }

  function drawJob(job) {
    const { progress } = job;
    const at = job.state === "Explaining" ? 1 : stages.indexOf(job.state);
    if (jobBox.dataset.id !== job.id) {
      jobBox.dataset.id = job.id;
      jobBox.dataset.state = "";
      jobBox.replaceChildren(
        h("div", { class: "ss-row" }, h("strong", { "data-now": true }), h("span", { class: "ss-note", "data-figures": true }), button(t("Job.Stop"), (event) => run(event.currentTarget, () => request(`/jobs/${job.id}/cancel`, {})), "secondary sm ss-push", "x")),
        h("div", { class: "o-progress", role: "progressbar", "aria-valuemin": 0, "aria-valuemax": 100, "aria-label": t("Job.Searching") }, h("i", { style: { "inline-size": "0%" } })),
        h("ol", { class: "ss-stages" }, stages.map((stage) => h("li", { "data-stage": stage }, t(`Job.${stage}`)))));
    }
    jobBox.hidden = false;
    jobBox.querySelector(".o-progress").hidden = !progress?.required;
    if (jobBox.dataset.state !== job.state) { jobBox.dataset.state = job.state; say(t(`Job.${job.state}`)); }
    jobBox.querySelector("[data-now]").textContent = t(`Job.${job.state}`);
    jobBox.querySelector("[data-figures]").textContent = [
      progress && t("Job.Placed", progress.placed, progress.required), progress && progress.solutions > 1 && t("Job.Solutions", progress.solutions),
      job.state === "Searching" && t("Job.Time", Math.round(job.seconds), job.limitSeconds)].filter(Boolean).join(" · ");
    const share = progress?.required ? Math.round(100 * progress.placed / progress.required) : 0;
    jobBox.querySelector(".o-progress").setAttribute("aria-valuenow", share);
    jobBox.querySelector(".o-progress > i").style.setProperty("inline-size", `${share}%`);
    jobBox.querySelectorAll("[data-stage]").forEach((node, stage) => { node.className = stage < at ? "done" : stage === at ? "now" : ""; });
  }

  // ---- Start -------------------------------------------------------------------------------------------------------------------------------
  async function start() {
    try {
      await load();
      const wanted = location.hash === "#assign" ? "setup" : location.hash.slice(1);
      const initial = app.plans.Timetable ? "review" : app.job ? "timetable" : "setup";
      go(Object.hasOwn(app.panels, wanted) ? wanted : initial, false);
    } catch (error) {
      panel.setAttribute("aria-busy", "false");
      panel.replaceChildren(empty(error.message, null, button(t("Retry"), start, "secondary", "refresh")));
    }
  }
  // The other two files register their panels first.
  if (document.readyState === "complete") start(); else document.addEventListener("DOMContentLoaded", start);
})();
