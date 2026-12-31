/* The professional portfolio editor (Views/Account/TeachingProfile.cshtml). Each list is drawn from one text field of the form and written back to it, so
   the request is the same as before: one skill per line, and one record per line with its parts separated by " · ". Nothing is saved before "Save changes". */
(() => {
  "use strict";
  const form = document.getElementById("pt-form");
  if (!form) return;
  const data = JSON.parse(document.getElementById("pt-data").textContent);
  const { words, text } = data;
  const DOT = " · ";
  const el = (tag, attributes = {}, ...children) => {
    const node = document.createElement(tag);
    for (const [name, value] of Object.entries(attributes)) node.setAttribute(name, value);
    node.append(...children);
    return node;
  };
  const show = value => words[value] || value;
  // A browser sends every line break as two characters, and the server counts them that way.
  const size = value => value.length + (value.match(/\n/g) || []).length;
  const normalize = value => value.toLowerCase().replace(/[\u064b-\u0670\u0640]/g, "").replace(/[آأإ]/g, "ا").replace(/ى/g, "ي").replace(/ة/g, "ه").trim();

  let dirty = false;
  function changed() {
    dirty = true;
    form.querySelector("[data-pt-dirty]").hidden = false;
  }
  form.addEventListener("input", event => { if (event.target.id !== "pt-skill") changed(); });
  form.addEventListener("change", event => { if (event.target.id !== "pt-skill") changed(); });
  form.addEventListener("orbit:done", () => { dirty = false; });
  form.addEventListener("submit", () => { if (!form.hasAttribute("data-o-async")) dirty = false; });
  window.addEventListener("beforeunload", event => { if (dirty) event.preventDefault(); });
  const write = (field, value) => { field.value = value; changed(); };
  // What cv-reader.js uses to fill the same fields: it adds to the lists below and never replaces them.
  const editor = window.PortfolioEditor = { form, present: data.present, el, normalize, changed, lists: {} };

  /* ---------- Skills ---------- */
  const skills = form.elements.Skills, picker = form.querySelector("[data-pt-picker]"), chips = form.querySelector("[data-pt-chips]");
  const search = document.getElementById("pt-skill"), list = document.getElementById("pt-skill-list"), skillError = form.querySelector("[data-pt-skill-error]");
  const chosen = () => [...new Set(skills.value.split(/[,،;؛\r\n]/u).map(x => x.trim()).filter(Boolean))];
  let active = -1;

  function drawChips() {
    const values = chosen();
    chips.replaceChildren(...values.map((value, index) => {
      const remove = el("button", { type: "button", "aria-label": `${text.remove} ${show(value)}` }, "×");
      remove.addEventListener("click", () => {
        values.splice(index, 1);
        write(skills, values.join("\n"));
        drawChips();
        (chips.children[index] || chips.lastElementChild)?.querySelector("button").focus();
        if (!values.length) search.focus();
      });
      return el("li", {}, el("bdi", {}, show(value)), remove);
    }));
    chips.hidden = !values.length;
  }
  function options() {
    const typed = search.value.trim(), key = normalize(typed), have = new Set(chosen().map(normalize));
    const found = data.skills.filter(value => !have.has(normalize(value)) && (normalize(value).includes(key) || normalize(show(value)).includes(key)))
      .map(value => ({ value, label: show(value) }));
    const known = [...have].includes(key) || data.skills.some(value => normalize(value) === key || normalize(show(value)) === key);
    if (key && !known) found.push({ value: typed, label: `${text.add} “${typed}”` });
    return found;
  }
  function drawOptions() {
    const found = options();
    active = search.value.trim() && found.length ? 0 : -1;
    list.replaceChildren(...found.map((item, index) => {
      const option = el("li", { class: "o-combo-option", role: "option", id: `pt-skill-${index}`, "aria-selected": "false" }, item.label);
      option.addEventListener("mousedown", event => { event.preventDefault(); add(item.value); });
      return option;
    }));
    if (!found.length) list.append(el("li", { class: "o-combo-empty", role: "option", "aria-disabled": "true" }, text.none));
    list.hidden = false;
    search.setAttribute("aria-expanded", "true");
    mark();
  }
  function mark() {
    [...list.children].forEach((option, index) => {
      option.classList.toggle("is-active", index === active);
      if (index === active) option.scrollIntoView?.({ block: "nearest" });
    });
    if (active >= 0) search.setAttribute("aria-activedescendant", `pt-skill-${active}`); else search.removeAttribute("aria-activedescendant");
  }
  function closeList() { list.hidden = true; search.setAttribute("aria-expanded", "false"); search.removeAttribute("aria-activedescendant"); }
  function add(value) {
    const next = [...chosen(), ...value.split(/[,،;؛]/u).map(x => x.trim()).filter(Boolean)].join("\n");
    skillError.hidden = size(next) <= skills.maxLength;
    skillError.textContent = text.full;
    if (!skillError.hidden) return;
    write(skills, next);
    search.value = "";
    drawChips();
    drawOptions();
  }
  search.addEventListener("focus", drawOptions);
  search.addEventListener("click", () => { if (list.hidden) drawOptions(); });
  search.addEventListener("input", drawOptions);
  search.addEventListener("blur", closeList);
  search.addEventListener("keydown", event => {
    const count = options().length;
    if (event.key === "ArrowDown" || event.key === "ArrowUp") {
      event.preventDefault();
      if (list.hidden) drawOptions();
      if (count) active = (active + (event.key === "ArrowDown" ? 1 : active < 0 ? 0 : -1) + count) % count;
      mark();
    } else if (event.key === "Enter") {
      event.preventDefault();   // Enter chooses a skill and never sends the form.
      const item = options()[active];
      if (!list.hidden && item) add(item.value);
    } else if (event.key === "Escape" && !list.hidden) { event.preventDefault(); closeList(); }
  });
  skills.hidden = true;
  picker.hidden = false;
  drawChips();
  // Adds as many as the field has room for, and says how many that were.
  const append = (field, values, more, max) => {
    const all = [...values];
    for (const value of more) if (size([...all, value].join("\n")) <= max) all.push(value);
    if (all.length > values.length) write(field, all.join("\n"));
    return all.length - values.length;
  };
  editor.lists.Skills = { values: chosen, show, append: more => { const count = append(skills, chosen(), more, skills.maxLength); drawChips(); return count; } };

  /* ---------- Biography ---------- */
  const bio = form.elements.Bio, bioBox = form.querySelector("[data-pt-bio]"), bioText = form.querySelector("[data-pt-bio-text]");
  const bioDialog = document.getElementById("pt-bio"), bioInput = document.getElementById("pt-bio-input");
  const drawBio = () => { bioText.textContent = bio.value.trim() || text.empty; bioText.classList.toggle("o-sub", !bio.value.trim()); };
  bioDialog.addEventListener("orbit:open", () => { bioInput.value = bio.value; bioInput.focus(); });
  bioDialog.querySelector("[data-pt-accept]").addEventListener("click", () => {
    if (bio.value !== bioInput.value) write(bio, bioInput.value.trim());
    drawBio();
    bioDialog.close();
  });
  bio.hidden = true;
  bioBox.hidden = false;
  drawBio();
  editor.setBio = value => { write(bio, value); drawBio(); };

  /* ---------- Education, experience, certificates ---------- */
  // Reads the parts back from a line. A line in a teacher's own words has no parts: all of it is the name.
  function parse(line, kinds) {
    const parts = line.split(DOT).map(x => x.trim()).filter(Boolean);
    const record = { kind: "", name: "", place: "", from: "", to: "" };
    const years = /^(\d{4})(?: - (\d{4}|.+))?$/u.exec(parts.at(-1) || "");
    if (parts.length > 1 && years && (!years[2] || /^\d{4}$/.test(years[2]) || years[2] === data.present)) { [record.from, record.to] = [years[1], years[2] || ""]; parts.pop(); }
    if (parts.length > 1 && kinds.includes(parts[0])) record.kind = parts.shift();
    if (parts.length > 1) record.place = parts.pop();
    record.name = parts.join(DOT);
    return record;
  }
  const clean = value => value.replace(/\s*·\s*/g, ", ").replace(/\s+/g, " ").trim();
  function line(record) {
    const period = record.from && record.to ? `${record.from} - ${record.to}` : record.from;
    return [record.kind, clean(record.name), clean(record.place), period].filter(Boolean).join(DOT);
  }
  const display = value => value.split(DOT).map(part => part.endsWith(`- ${data.present}`) ? part.replace(data.present, show(data.present)) : show(part));
  const iconOf = name => document.getElementById(`pt-icon-${name}`).content.cloneNode(true);

  form.querySelectorAll("[data-pt-records]").forEach(section => {
    const name = section.dataset.ptRecords, field = form.elements[name], dialog = document.getElementById(`pt-${name}`);
    const lines = section.querySelector(".pt-lines"), addButton = section.querySelector("[data-pt-add]");
    const part = key => dialog.querySelector(`[data-pt-part="${key}"]`), error = document.getElementById(`pt-${name}-error`);
    const kinds = part("kind") ? [...part("kind").options].map(x => x.value).filter(Boolean) : [];
    const values = () => field.value.split(/\r?\n/).map(x => x.trim()).filter(Boolean);
    let editing = -1;

    function draw() {
      const all = values();
      lines.replaceChildren(...all.map((value, index) => {
        const [first, ...rest] = display(value);
        const edit = el("button", { type: "button", class: "o-iconbtn", "aria-label": `${text.edit}: ${first}`, title: text.edit }, iconOf("edit"));
        const remove = el("button", { type: "button", class: "o-iconbtn", "aria-label": `${text.delete}: ${first}`, title: text.delete }, iconOf("trash"));
        edit.addEventListener("click", () => open(index, edit));
        remove.addEventListener("click", async () => {
          if (!await window.OrbitUI.confirm({ message: text.ask, tone: "danger" })) return;
          write(field, values().filter((_, at) => at !== index).join("\n"));
          draw();
          addButton.focus();
        });
        return el("li", {}, el("div", {}, el("strong", { dir: "auto" }, first), rest.length ? el("span", { dir: "auto" }, rest.join(DOT)) : ""), edit, remove);
      }));
      lines.hidden = !all.length;
    }
    function fail(message, at = part("name")) {
      error.textContent = message;
      error.hidden = !message;
      part("name").setAttribute("aria-invalid", String(!!message));
      if (message) at.focus();
    }
    function open(index, trigger) {
      editing = index;
      const record = index < 0 ? { kind: "", name: "", place: "", from: "", to: data.present } : parse(values()[index], kinds);
      for (const key of ["kind", "name", "place", "from", "to"]) if (part(key)) {
        const control = part(key);
        // Keep historical years that fall outside today's suggested range editable.
        if (control.matches("select[data-o-year-picker]") && record[key] && ![...control.options].some(option => option.value === record[key])) {
          control.add(new Option(record[key], record[key]));
        }
        control.value = record[key];
        control.dispatchEvent(new Event("change", { bubbles: true }));
      }
      // A period with one year only: the end is that year too, never "present" by accident.
      if (part("to") && !record.to) {
        part("to").value = record.from || data.present;
        part("to").dispatchEvent(new Event("change", { bubbles: true }));
      }
      fail("");
      window.OrbitUI.open(dialog, trigger);
    }
    dialog.querySelector("[data-pt-accept]").addEventListener("click", () => {
      const value = Object.fromEntries(["kind", "name", "place", "from", "to"].map(key => [key, part(key)?.value.trim() || ""]));
      if (!value.name) return fail(error.dataset.missing);
      if (/^\d{4}$/.test(value.to) && value.from && Number(value.to) < Number(value.from)) return fail(text.order, part("to"));
      if (!value.from) value.to = "";
      if (value.from && value.from === value.to) value.to = "";
      const all = values();
      if (editing < 0) all.push(line(value)); else all[editing] = line(value);
      const next = all.join("\n");
      if (size(next) > Number(section.dataset.max)) return fail(text.full);
      write(field, next);
      draw();
      dialog.close();
    });
    // Enter in a dialog accepts it, as in any other form.
    dialog.addEventListener("keydown", event => { if (event.key === "Enter" && event.target.tagName === "INPUT") { event.preventDefault(); dialog.querySelector("[data-pt-accept]").click(); } });
    addButton.addEventListener("click", () => open(-1, addButton));
    addButton.hidden = false;
    field.hidden = true;
    draw();
    editor.lists[name] = { values, line, show: value => display(value).join(DOT), append: more => { const count = append(field, values(), more, Number(section.dataset.max)); draw(); return count; } };
  });
})();
