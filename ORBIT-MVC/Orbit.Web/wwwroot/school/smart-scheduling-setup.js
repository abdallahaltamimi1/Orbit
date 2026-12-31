/* One local draft for grade requirements and teacher limits. Only Save sends changes. */
(() => {
  "use strict";
  const app = window.OrbitPlanning;
  if (!app) return;
  const { t, h, icon, button, iconButton, select, field, empty, toast, request, run, PERIODS } = app;
  const { digits, valid } = app.workloadValue;
  const tr = (key, ...args) => t("Bulk." + key, ...args);
  const range = (from, to) => Array.from({ length: to - from + 1 }, (_, at) => from + at);
  const number = text => text === "" || text == null ? null : Number(text);
  const keyOf = (grade, subject) => grade + "/" + subject;
  const edits = new Map();
  let version;
  function reset() { edits.clear(); app.dirty = false; version = null; }
  window.addEventListener("beforeunload", e => {
    if (app.dirty) { e.preventDefault(); e.returnValue = ""; }
  });

  app.panels.setup = () => {
    const { data, by } = app;
    const { week, subjects, teachers, sections } = data;
    const grades = data.workloadGrades;
    const canEdit = app.canEdit();
    const capacity = week.open.length;
    const active = teachers.filter(row => row.active);
    const defaults = new Map();
    const overrides = new Map();
    const sectionNeeds = new Map();
    const teaching = new Map(teachers.map(row => [row.id, []]));
    for (const row of data.assignments) teaching.get(row.teacherId)?.push(row);
    for (const row of data.needs) {
      if (!by.subjects.has(row.subjectId)) continue;
      const key = keyOf(row.gradeId, row.subjectId);
      if (row.sectionId == null) defaults.set(key, String(row.periods));
      else if (by.sections.has(row.sectionId)) {
        sectionNeeds.set(keyOf(row.sectionId, row.subjectId), row.periods);
        if (!overrides.has(key)) overrides.set(key, []);
        overrides.get(key).push(row);
      }
    }
    for (const teacher of teachers) defaults.set(teacher.id, digits(teacher.maxPerWeek));
    const original = key => defaults.get(key) ?? "";
    const read = key => edits.get(key) ?? original(key);
    const inputs = new Map(), totals = new Map(), loads = new Map();
    const gradeGrid = app.workloadGrid("grade", 0, change);
    const teacherGrid = app.workloadGrid("teacher", 1, change);
    const summary = h("span", { class: "wl-status", role: "status" });
    const warnings = h("div", { class: "wl-errors", role: "alert", hidden: true });
    const limitError = h("div", { class: "wl-errors", role: "alert", hidden: true }, tr("Range", 1));
    const shortages = h("span", { class: "o-badge warning", hidden: true });
    const saveButton = button(tr("Save"), e => commit(e.currentTarget), "", "check", { "data-work-save": true });
    const discard = button(tr("Discard"), async () => {
      if (await window.OrbitUI.confirm({ message: tr("DiscardAsk"), ok: tr("Discard") })) { reset(); app.render(); }
    }, "ghost");
    const editWeekButton = button(t("Edit"), editWeek, "secondary sm ss-push", "edit");
    const days = new Set(week.open.map(slot => Math.floor(slot / PERIODS))).size;
    const content = [
      h("div", { class: "o-card ss-card ss-row ss-week-summary" },
        h("span", { class: "o-ico" }, icon("calendar")), h("strong", {}, t("Setup.Week")),
        h("span", { class: "ss-note" }, t("Week.Summary", days, capacity)), canEdit && editWeekButton),
      matrix(), roster(),
      h("div", { class: "o-card ss-card ss-stack wl-footer" }, h("div", { class: "ss-row" },
        canEdit && summary, h("div", { class: "ss-row ss-push" }, canEdit && discard, canEdit && saveButton,
          button(t("Flow.Continue"), () => app.go("timetable"), "secondary ss-next", "arrow"))))
    ];
    recalculate();
    return content;

    function change(pairs) {
      if (!canEdit) return;
      for (const [key, raw] of pairs) {
        const input = inputs.get(key);
        if (!input) continue;
        const text = digits(raw);
        const exception = overrides.get(key)?.some(n => n.periods !== number(text));
        if (text === original(key) && !exception) edits.delete(key);
        else edits.set(key, text);
        if (input.value !== text) input.value = text;
      }
      recalculate();
    }
    function show(node, text) {
      if (node.textContent === text) return;
      if (node.textContent && !app.reduce.matches)
        node.animate([{ opacity: .55, transform: "translateY(2px)" }, { opacity: 1, transform: "none" }], { duration: 165 });
      node.textContent = text;
    }
    function recalculate() {
      app.dirty = edits.size > 0;
      version = app.dirty ? version ?? data.workloadVersion : null;
      let bad = false, badLimit = false;
      const errors = new Set();
      for (const [key, input] of inputs) {
        const min = key.includes("/") ? 0 : 1;
        const invalid = !valid(read(key), min);
        input.setAttribute("aria-invalid", String(invalid));
        input.classList.toggle("changed", edits.has(key));
        input.setCustomValidity(invalid ? tr("Range", min) : "");
        if (invalid) {
          if (min === 1) badLimit = true;
          else errors.add(tr("Range", min));
          bad = true;
        }
      }
      const changed = new Set([...edits.keys()].map(k => k.split("/")[0]));
      const sums = new Map();
      for (const grade of grades) {
        let sum = 0;
        for (const subject of subjects) {
          const val = read(keyOf(grade.id, subject.id));
          if (valid(val, 0)) sum += Number(val);
        }
        sums.set(grade.id, sum);
        const total = totals.get(grade.id);
        if (!total) continue;
        show(total, sum + " / " + capacity);
        total.classList.toggle("over", sum > capacity);
        if (sum > capacity) {
          errors.add(grade.name + " · " + tr("Over", sum - capacity));
          if (changed.has(grade.id)) bad = true;
        }
      }
      const sectionSums = new Map();
      for (const [key, rows] of overrides) {
        if (edits.has(key)) continue;
        for (const n of rows) {
          const sum = sectionSums.get(n.sectionId) ?? sums.get(n.gradeId);
          sectionSums.set(n.sectionId, sum + n.periods - Number(original(key)));
        }
      }
      for (const [id, sum] of sectionSums) {
        if (sum <= capacity) continue;
        errors.add(app.name("sections", id) + " · " + tr("Over", sum - capacity));
        if (changed.has(by.sections.get(id).gradeId)) bad = true;
      }
      let over = 0;
      for (const [id, refs] of loads) {
        let required = 0, missing = 0;
        for (const a of teaching.get(id)) {
          const key = keyOf(by.sections.get(a.sectionId).gradeId, a.subjectId);
          const section = sectionNeeds.get(keyOf(a.sectionId, a.subjectId));
          const value = !edits.has(key) && section != null ? String(section) : read(key);
          if (!value || !valid(value, 0)) missing++;
          else required += Number(value);
        }
        show(refs.count, String(required));
        refs.missing.hidden = missing === 0;
        refs.missing.textContent = missing ? tr("Unknown", missing) : "";
        const limit = read(id);
        const available = limit && valid(limit, 1) ? Math.min(Number(limit), capacity) : null;
        const balance = available === null ? null : available - required;
        const short = balance !== null && balance < 0;
        if (short) over++;
        refs.balance.className = "wl-balance " + (short ? "short" : missing || balance === null ? "unset" : "free");
        show(refs.balance, short ? tr("Short", -balance) : missing ? "—" : balance === null ? tr("Missing") : tr("Left", balance));
      }
      shortages.hidden = over === 0;
      shortages.textContent = tr("Shortages", over);
      limitError.hidden = !badLimit;
      warnings.hidden = errors.size === 0;
      warnings.textContent = [...errors].join(" · ");
      summary.textContent = bad ? tr("Fix") : app.dirty ? tr("Pending", edits.size) : tr("Unchanged");
      saveButton.disabled = bad || !app.dirty;
      editWeekButton.disabled = app.dirty;
      discard.disabled = !app.dirty;
    }

    function commit(control) {
      return run(control, async () => {
        const body = { version, grades: [], teachers: [], replaceExceptions: false };
        let replaced = 0;
        for (const [key, text] of edits) {
          if (key.includes("/")) {
            const [gradeId, subjectId] = key.split("/");
            body.grades.push({ gradeId, subjectId, periods: number(text) });
            if (overrides.get(key)?.some(n => n.periods !== number(text))) replaced++;
          } else body.teachers.push({ teacherId: key, maxPerWeek: number(text) });
        }
        if (replaced) {
          if (!await window.OrbitUI.confirm({ message: tr("Replace", replaced), ok: tr("Apply") })) return;
          body.replaceExceptions = true;
        }
        app.panel.inert = true;
        try {
          await request("/workloads", body);
          reset();
          app.blocked.Timetable = [];
          await app.load();
          toast(t("Saved"));
        } finally { app.panel.inert = false; }
      });
    }

    function excel(kind) {
      const url = "/workloads/" + kind;
      const file = h("input", { type: "file", accept: ".xlsx", hidden: true });
      const open = button(tr("Import"), () => file.click(), "secondary sm", "upload", { title: tr("SheetHint") });
      file.addEventListener("change", () => {
        const selected = file.files[0];
        if (!selected) return;
        file.value = "";
        run(open, async () => {
          if (selected.size > 2097152 || !/\.xlsx$/i.test(selected.name)) { toast(tr("SheetHint"), "warning"); return; }
          const form = new FormData();
          form.append("file", selected);
          const incoming = await request(url + "/import", form);
          if (!open.isConnected || incoming.version !== data.workloadVersion || data !== app.data) { toast(tr("Reload"), "warning"); return; }
          const pairs = kind === "subjects" ? incoming.grades.map(g => [keyOf(g.gradeId, g.subjectId), g.periods])
            : incoming.teachers.map(row => [row.teacherId, row.maxPerWeek]);
          change(pairs.filter(([key, v]) => digits(v) !== read(key)));
          toast(tr("Imported", pairs.length), "info");
        });
      });
      return [h("a", { class: "o-btn ghost sm", href: app.page.dataset.ss + url + "/template", title: tr("SheetHint") },
        icon("download"), tr("Template")), canEdit && file, canEdit && open];
    }
    function heading(name, kind, symbol, info) {
      return h("div", { class: "ss-row wl-heading" }, h("h3", {}, icon(symbol), tr(name)), info,
        h("div", { class: "ss-row ss-push" }, excel(kind)));
    }
    function cell(grid, r, c, key, label) {
      const input = grid.input(r, c, key, read(key), label);
      inputs.set(key, input);
      const rows = overrides.get(key)?.filter(n => n.periods !== number(original(key)));
      const detail = rows?.map(n => app.name("sections", n.sectionId) + " · " + n.periods).join(" / ");
      if (detail) {
        input.title = detail;
        input.setAttribute("aria-description", detail);
      }
      return h("td", { class: "wl-number" }, input, detail && h("button", { type: "button", class: "wl-mark",
        title: detail, "aria-label": tr("Exception") + " " + detail, onclick: () => toast(detail, "info") }, "•"));
    }
    function wrap(name, head, body, foot) {
      if (name === "Teachers") {
        for (const row of body) {
          for (const i of [3, 4, 5]) row.children[i].dataset.label = head[i];
        }
      }
      return h("div", { class: "wl-scroll", tabindex: 0, role: "region", "aria-label": tr(name) },
        h("table", { class: "wl-table wl-" + name, "aria-label": tr(name) },
          h("thead", {}, h("tr", {}, head.map(text => h("th", { scope: "col" }, text)))),
          h("tbody", {}, body), foot && h("tfoot", {}, foot)));
    }
    function matrix() {
      if (!subjects.length || !grades.length) return empty(!grades.length ? tr("EmptyGrade") : t("Needs.NoSubjects"));
      const body = subjects.map((subject, r) => h("tr", {}, h("th", { scope: "row" }, subject.name),
        grades.map((g, c) => cell(gradeGrid, r, c, keyOf(g.id, subject.id), subject.name + " · " + g.name))));
      const foot = h("tr", {}, h("th", { scope: "row" }, tr("Total")), grades.map(g => {
        const total = h("strong", { dir: "ltr", "data-total": g.id });
        totals.set(g.id, total);
        return h("td", {}, total);
      }));
      return h("section", { class: "o-card ss-card ss-stack wl-sheet" },
        heading("Subjects", "subjects", "book", h("span", { class: "o-badge" }, tr("GradeCount", grades.length))),
        canEdit && h("p", { class: "ss-note" }, tr("SubjectsHint")),
        canEdit && h("div", { class: "ss-row wl-actions" },
          grades.length > 1 && button(tr("Copy"), copyGrades, "secondary sm", "file"),
          button(tr("Timetable"), fromTimetable, "secondary sm", "calendar"),
          gradeGrid.all),
        wrap("Subjects", [t("Needs.Subject"), ...grades.map(g => g.name)], body, foot),
        gradeGrid.tools, warnings,
        h("div", { class: "ss-row ss-note" }, h("span", {}, tr("ClearHint")), body.some(row => row.querySelector(".wl-mark")) && h("span", { class: "wl-legend" }, tr("ExceptionHint"))));
    }
    function roster() {
      if (!teachers.length) return empty(tr("EmptyTeacher"));
      const limit = h("input", { class: "o-input wl-default", type: "text", inputmode: "numeric", "aria-label": tr("Default"), placeholder: "—" });
      const apply = () => {
        const text = digits(limit.value);
        if (!text || !valid(text, 1)) { limit.setCustomValidity(tr("Range", 1)); limit.reportValidity(); return; }
        change(active.map(row => [row.id, text]));
      };
      limit.addEventListener("input", () => limit.setCustomValidity(""));
      limit.addEventListener("keydown", event => { if (event.key === "Enter") apply(); });
      const body = [...active, ...teachers.filter(t => !t.active)].map((teacher, index) => {
        const list = new Map();
        for (const a of teaching.get(teacher.id)) {
          if (!list.has(a.subjectId)) list.set(a.subjectId, []);
          list.get(a.subjectId).push(app.name("sections", a.sectionId));
        }
        const count = h("strong", { class: "wl-required" });
        const missing = h("small", { class: "wl-missing" });
        const balance = h("span", { title: tr("LimitHint") });
        loads.set(teacher.id, { count, missing, balance });
        const specialty = teacher.specialization || teacher.subjects?.map(id => app.subjectOf(id)).filter(Boolean).join(" · ");
        return h("tr", { "data-work-teacher": teacher.id },
          h("th", { scope: "row" }, teacher.name, !teacher.active && h("small", {}, tr("Inactive"))),
          h("td", {}, specialty || "—"),
          h("td", { class: "wl-assign" }, list.size ? [...list].map(([subject, classes]) =>
            h("div", {}, h("strong", {}, app.subjectOf(subject)), " · ", classes.join(document.documentElement.dir === "rtl" ? "، " : ", "))) : tr("Unassigned")),
          h("td", {}, count, missing),
          teacher.active ? cell(teacherGrid, index, 0, teacher.id, teacher.name + " · " + tr("Max")) : h("td", {}, teacher.maxPerWeek ?? "—"),
          h("td", {}, balance));
      });
      return h("section", { class: "o-card ss-card ss-stack wl-sheet" },
        heading("Teachers", "teachers", "users", shortages),
        h("p", { class: "ss-note" }, tr("TeacherHint")),
        h("div", { class: "ss-row wl-actions" },
          canEdit && active.length > 0 && [h("label", { class: "ss-row" }, tr("Default"), limit),
            button(tr("ApplyAll"), apply, "secondary sm"), teacherGrid.all],
          h("a", { class: "o-link ss-push", href: app.page.dataset.years + "/teachers" }, t("Flow.Teachers"))),
        wrap("Teachers", ["Teacher", "Specialty", "Assignments", "Required", "Max", "Balance"].map(key => tr(key)), body),
        teacherGrid.tools, limitError, h("p", { class: "ss-note" }, tr("LimitHint")));
    }
    function copyGrades() {
      let source = grades[0].id;
      const destinations = h("div", { class: "wl-choices" });
      function options() {
        destinations.replaceChildren(...grades.filter(g => g.id !== source).map(g =>
          h("label", { class: "o-check" }, h("input", { type: "checkbox", value: g.id }), g.name)));
      }
      options();
      dialog(tr("Copy"), [field(tr("From"), select(grades.map(g => [g.id, g.name]), source, id => { source = id; options(); })),
        h("strong", {}, tr("To")), destinations, h("p", { class: "ss-note" }, tr("CopyHint"))], tr("Apply"), () => {
        const chosen = [...destinations.querySelectorAll("input:checked")];
        if (!chosen.length) { toast(tr("Choose"), "warning"); return false; }
        change(chosen.flatMap(g => subjects.map(s => [keyOf(g.value, s.id), read(keyOf(source, s.id))])));
        return true;
      });
    }
    function fromTimetable() {
      const saved = new Map();
      for (const lesson of data.saved) {
        if (!by.subjects.has(lesson.subjectId) || !by.sections.has(lesson.sectionId)) continue;
        if (!saved.has(lesson.sectionId)) saved.set(lesson.sectionId, { draft: [], published: [] });
        saved.get(lesson.sectionId)[lesson.published ? "published" : "draft"].push(lesson);
      }
      if (!saved.size) { toast(tr("NoneSaved"), "info"); return; }
      const pick = new Map();
      const fields = grades.flatMap(g => {
        const options = sections.filter(s => s.gradeId === g.id && saved.has(s.id)).map(s =>
          [s.id, s.name + " · " + tr(saved.get(s.id).draft.length ? "Draft" : "Published")]);
        if (options.length === 0) return [];
        const initial = options.length === 1 ? options[0][0] : null;
        pick.set(g.id, initial);
        return field(g.name, select([[null, tr("Skip")], ...options], initial, id => pick.set(g.id, id)));
      });
      dialog(tr("Timetable"), [h("p", { class: "ss-note" }, tr("SourceHint")), fields], tr("Preview"), () => {
        const values = new Map();
        for (const [grade, id] of pick) {
          if (!id) continue;
          const own = saved.get(id);
          for (const row of own.draft.length ? own.draft : own.published) {
            const key = keyOf(grade, row.subjectId);
            values.set(key, (values.get(key) ?? 0) + 1);
          }
        }
        if (!values.size) { toast(tr("ChooseSection"), "warning"); return false; }
        change([...values]);
        return true;
      });
    }
  };


  // Keep the saved break and previously closed slots when changing day lengths.
  function editWeek() {
    const week = app.data.week;
    const periods = [...week.periodsPerDay];
    let pause = week.breakAfter;
    const options = range(0, PERIODS).map(n => [n, String(n)]);
    dialog(t("Setup.Week"), [
      h("p", { class: "ss-note" }, t("Week.Hint")),
      h("div", { class: "ss-week-fields" }, week.days.map((name, day) =>
        field(name, select(options, periods[day], value => { periods[day] = Number(value); }))),
        field(t("Week.Break"), select([[null, t("None")], ...options.slice(1,-1)], pause, value => { pause = number(value); }))),
      week.blocked.length > 0 && h("p", { class: "ss-note" }, t("Week.ClosedCount", week.blocked.length))
    ], t("Save"), control => {
      if (!periods.some(n => n > 0)) { toast(t("Flow.NoWeek"), "warning"); return false; }
      return run(control, async () => {
        await request("/week", { periodsPerDay: periods, blocked: week.blocked, breakAfter: pause });
        app.blocked.Timetable = [];
        await app.load();
        toast(t("Saved"));
      });
    });
  }

  /** A dialog that is made when it is needed and removed when it closes. */
  function dialog(title, body, ok, onok) {
    const node = document.createElement("dialog");
    node.className = "o-modal";
    node.setAttribute("aria-labelledby", "ss-dialog-title");
    const form = h("form", { method: "dialog", onsubmit: async (event) => { event.preventDefault(); if (await onok(event.submitter)) node.close(); } },
      h("div", { class: "o-modal-h" }, h("h2", { id: "ss-dialog-title" }, title), iconButton(t("Close"), "x", () => node.close())),
      h("div", { class: "o-modal-b ss-stack" }, body),
      h("div", { class: "o-modal-f" }, button(t("Cancel"), () => node.close(), "secondary"), h("button", { type: "submit", class: "o-btn" }, ok)));
    node.append(form);
    node.addEventListener("close", () => node.remove());
    app.page.append(node);
    node.showModal();
  }
})();
