/* Fills the portfolio form from a CV (Views/Account/_CvReader.cshtml). The server reads the file and answers with suggestions. This dialog compares them with
   the form: what is already there is left out, a different value is shown but not chosen, and the chosen ones are added. "Save changes" saves as before. */
(() => {
  "use strict";
  const editor = window.PortfolioEditor, dialog = document.getElementById("pt-cv-reader"), opener = document.getElementById("pt-cv-open");
  if (!editor || !dialog || !opener) return;
  const { form, el, normalize } = editor;
  const find = name => dialog.querySelector(`[data-cv-${name}]`);
  const text = JSON.parse(find("texts").textContent), say = (key, value) => text[key].replace("{0}", value);
  const state = find("state"), problem = find("problem"), groups = find("groups"), apply = find("apply"), ai = find("ai"), name = find("name");
  const file = document.getElementById("pt-cv-file"), upload = form.elements.cv, token = form.elements.__RequestVerificationToken.value;
  let items = [], current = {}, request = 0;

  // The words of a text without marks, so that two spellings of the same name are equal.
  const key = value => normalize(value).replace(/ؤ/g, "و").replace(/ئ/g, "ي").replace(/[^\p{L}\p{N}]+/gu, " ").trim().split(" ").filter(word => word !== "the").map(word => word.replace(/^ال(?=.{3})/u, "")).join(" ");
  const inside = (part, whole) => ` ${key(whole)} `.includes(` ${key(part)} `);

  /** True when a line of the list already says the same: the name, the place and the years, whoever wrote the line. */
  const known = (record, lines) => lines.some(line => inside(record.name, line) && (!record.place || inside(record.place, line)) &&
    (!record.from || !/\d{4}/.test(line) || line.includes(record.from)) && (!record.kind || line.split(" · ").length < 2 || line.startsWith(record.kind) || ![...kinds()].some(kind => line.startsWith(kind))));
  const kinds = () => [...document.querySelectorAll("#pt-Education-kind option, #pt-Certifications-kind option")].map(option => option.value).filter(Boolean);

  /** One value of the form, such as the degree. An empty field is filled; another value is only offered. */
  function single(group, label, value, shown, field, now, set) {
    if (value === null || value === undefined || value === "" || !shown) return;
    if (field ? field.value === String(value) : key(now || "") === key(String(value))) return void skipped++;
    items.push({ group, id: label, title: shown, note: [label, now ? say("Current", now) : ""].filter(Boolean).join(" · "), on: !now, use: () => { set(String(value)); return 1; } });
  }
  // By name: the searchable subject list also has a visible box with the same id, which form.elements would return as well.
  const named = field => form.querySelector(`[name="${field}"]`);
  const select = field => ({ shown: value => [...field.options].find(option => option.value === String(value))?.text, now: field.value ? field.selectedOptions[0].text : "",
    set: value => { field.value = value; field.dispatchEvent(new Event("change", { bubbles: true })); } });
  function contact(field, value) {
    form.querySelector("[data-pt-contact]").hidden = false;
    field.disabled = false;
    field.value = value;
    editor.changed();
  }

  let skipped = 0;
  function collect(found) {
    for (const [field, label, value] of [["PrimarySubjectId", "Subject", found.subjectId], ["Qualification", "Degree", found.qualification], ["ExperienceYears", "Years", found.experienceYears]]) {
      const target = named(field), choice = select(target);
      single("main", text[label], value, value === null ? "" : choice.shown(value), target, choice.now, choice.set);
    }
    for (const [field, label] of [["Contact", "contact"], ["Location", "location"]]) {
      const target = named(field);
      single("contact", text[field], found[label], found[label], null, target.disabled ? current[label] : target.value, value => contact(target, value));
    }
    single("bio", "", found.bio, found.bio, null, form.elements.Bio.value.trim(), editor.setBio);
    for (const [list, records] of [["Education", found.education], ["Positions", found.positions], ["Certifications", found.certifications]]) for (const record of records) {
      const line = editor.lists[list].line(record);
      if (known(record, editor.lists[list].values())) skipped++;
      else if (!known(record, items.filter(item => item.group === list).map(item => item.line))) items.push({ group: list, id: line, line, title: editor.lists[list].show(line), on: true });
    }
    const skills = editor.lists.Skills;
    for (const skill of found.skills) {
      if (skills.values().some(value => key(value) === key(skill) || key(skills.show(value)) === key(skill))) skipped++;
      else if (!items.some(item => item.group === "Skills" && key(item.line) === key(skill))) items.push({ group: "Skills", id: skill, line: skill, title: skills.show(skill), on: true });
    }
  }

  function draw(unclear) {
    groups.replaceChildren(...[...dialog.querySelectorAll("template[data-cv-group]")].flatMap(template => {
      const own = items.filter(item => item.group === template.dataset.cvGroup);
      if (!own.length) return [];
      const group = template.content.cloneNode(true).firstElementChild;
      group.dataset.group = template.dataset.cvGroup;
      group.querySelector("ul").append(...own.map(item => {
        const box = el("input", { type: "checkbox" });
        box.checked = item.on;
        box.addEventListener("change", () => { item.on = box.checked; ready(); });
        return el("li", {}, el("label", { class: "o-check" }, box, el("span", {}, el("span", { dir: "auto" }, item.title), item.note ? el("small", { dir: "auto" }, item.note) : "")));
      }));
      return [group];
    }));
    state.textContent = [items.length ? text.Found : skipped ? text.NothingNew : text.Nothing, skipped && items.length ? say("Skipped", skipped) : "", unclear ? say("Unclear", unclear) : ""].filter(Boolean).join(" ");
    ready();
  }
  const ready = () => { apply.disabled = !items.some(item => item.on); };
  function fail(message) {
    problem.hidden = !message;
    problem.querySelector("span").textContent = message || "";
  }

  async function post(url, body) {
    let response;
    try { response = await fetch(url, { method: "POST", body, headers: { RequestVerificationToken: token, Accept: "application/json" }, redirect: "error" }); }
    catch { throw new Error(text.Failed); }
    const answer = await response.json().catch(() => null);
    if (!response.ok || !answer) throw new Error(answer?.message || text.Failed);
    return answer;
  }

  async function read(source) {
    const mine = ++request;
    [items, skipped, current] = [[], 0, {}];
    groups.replaceChildren();
    fail("");
    ready();
    if (ai) ai.hidden = true;
    name.textContent = source ? source.name : dialog.dataset.hasCv === "true" ? name.dataset.saved : "";
    state.textContent = "";
    if (!source && dialog.dataset.hasCv !== "true") return;
    if (source && (!source.size || source.size > Number(dialog.dataset.max))) return fail(text.NotSupported);
    state.textContent = text.Reading;
    dialog.setAttribute("aria-busy", "true");
    const body = new FormData();
    if (source) body.append("file", source);
    try {
      const answer = await post("/account/teaching-profile/cv", body);
      if (mine !== request) return;   // another file was chosen meanwhile
      current = answer.current || {};
      collect(answer.found);
      draw(answer.found.unclear);
      if (ai && answer.shared) {
        document.getElementById("pt-cv-shared").value = answer.shared;
        find("agree").checked = false;
        find("ask").disabled = true;
        ai.hidden = false;
      }
    } catch (error) {
      if (mine !== request) return;
      state.textContent = "";
      fail(error.message);
    } finally { if (mine === request) dialog.removeAttribute("aria-busy"); }
  }

  opener.hidden = false;
  opener.addEventListener("click", () => {
    window.OrbitUI.open(dialog, opener);
    file.value = "";
    read(upload?.files[0]);
  });
  file.addEventListener("change", () => { if (file.files[0]) read(file.files[0]); });
  dialog.addEventListener("close", () => { request++; dialog.removeAttribute("aria-busy"); });

  apply.addEventListener("click", () => {
    const chosen = items.filter(item => item.on);
    chosen.filter(item => item.use).forEach(item => item.use());
    let full = false;
    for (const [list, target] of Object.entries(editor.lists)) {
      const lines = chosen.filter(item => item.group === list).map(item => item.line);
      if (lines.length && target.append(lines) < lines.length) full = true;
    }
    dialog.close();
    window.OrbitUI.toast(full ? text.Full : text.Added, { tone: full ? "warning" : "success" });
  });

  /* ---------- The optional AI reading ---------- */
  if (!ai) return;
  const agree = find("agree"), ask = find("ask"), shared = document.getElementById("pt-cv-shared");
  agree.addEventListener("change", () => { ask.disabled = !agree.checked; });
  ask.addEventListener("click", async () => {
    const mine = request, before = items.length;
    fail("");
    ask.disabled = agree.disabled = shared.disabled = true;
    state.textContent = text.AiWorking;
    dialog.setAttribute("aria-busy", "true");
    try {
      const body = new FormData();
      body.append("shared", shared.value);
      body.append("agreed", String(agree.checked));
      const { found } = await post("/account/teaching-profile/cv/ai", body);
      if (mine !== request) return;
      // The first reading wins for a single value: a second suggestion for the same field would only be confusing.
      const taken = new Set(items.map(item => item.group === "main" ? item.id : ""));
      const more = { ...found, contact: null, location: null, bio: null };
      const old = skipped;
      collect(more);
      items = items.filter((item, index) => index < before || !taken.has(item.id));
      skipped = old;
      draw(0);
      if (items.length === before) state.textContent = text.AiNothing;
      ai.hidden = true;
    } catch (error) {
      if (mine !== request) return;
      draw(0);
      fail(error.message);
    } finally {
      ask.disabled = !agree.checked;
      agree.disabled = shared.disabled = false;
      if (mine === request) dialog.removeAttribute("aria-busy");
    }
  });
})();
