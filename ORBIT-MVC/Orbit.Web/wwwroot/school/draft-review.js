/* Smart drafts use an in-memory working copy. Every edit round-trips to the school validator. */
(() => {
  const app = window.OrbitPlanning;
  if (!app) return;
  const { h, button, t, select, segments, icon, toast } = app;
  const tr = name => t("Edit4." + name);
  const key = l => l.assignmentId + "/" + l.slot;
  let state;
  window.addEventListener("beforeunload", e => {
    if (app.reviewDirty) { e.preventDefault(); e.returnValue = ""; }
  });
  app.reviewDraft = (base, otherPlans, publish, findings) => {
    if (state?.base !== base) state = { base, current: base, undo: [], redo: [], by: "class", grade: null, day: 0 };
    const s = state, own = s.preview || s.current;
    const can = app.canEdit() && base.head.status === "Draft";
    const edit = can && !s.preview;
    const dirty = s.current !== base;
    app.reviewDirty = Boolean(dirty || s.preview || s.busy);
    const courses = new Map(base.courses.map(c => [c.assignmentId, c]));
    const course = l => courses.get(l.assignmentId);
    const lessons = own.lessons.filter(l => course(l));
    const sections = app.data.sections.filter(c => base.sections.includes(c.id));
    const grades = app.data.grades.filter(g => sections.some(c => c.gradeId === g.id));
    const scope = sections.filter(c => !s.grade || c.gradeId === s.grade);
    const teachers = app.data.teachers.filter(row => base.courses.some(c => c.teacherId === row.id));
    if (!scope.some(c => c.id === s.section)) s.section = scope[0]?.id;
    s.teacher ??= teachers[0]?.id;
    const week = app.data.week;
    const period = slot => week.days[Math.floor(slot / 7)] + " · " + t("Week.Period", slot % 7 + 1);
    const describe = l => [app.subjectOf(course(l).subjectId), app.name("teachers", course(l).teacherId),
      app.name("sections", course(l).sectionId), period(l.slot)].join(" · ");
    const row = (...children) => h("div", { class: "ss-row" }, children);
    const action = (name, fn, disabled = false, style = "secondary sm") => button(tr(name), fn, style, null, { disabled: disabled || !!s.busy, "data-editor": name });
    const changeView = (name, value) => { s[name] = value; s.pick = s.error = null; app.render(true); };
    const choose = (name, rows, title) => select(rows.map(c => [c.id, c.name]), s[name], id => changeView(name, id),
      { "aria-label": title, "data-keep": "review-" + name, style: { "inline-size": "auto", "max-inline-size": "100%" } });
    const fixed = new Set(base.lessons.filter(l => l.locked).map(key));
    const original = new Set(base.lessons.map(l => key(l) + l.locked));
    const changed = own.lessons.filter(l => !original.has(key(l) + l.locked)).length;
    const was = base.away?.length ? new Set(base.before.map(key)) : null;
    const picked = lessons.find(l => key(l) === s.pick);
    const placed = new Map(), busy = new Map();
    for (const l of lessons) {
      placed.set(course(l).sectionId + "/" + l.slot, l);
      busy.set(course(l).teacherId + "/" + l.slot, l);
    }
    const at = (id, slot) => placed.get(id + "/" + slot);
    const count = pattern => own.issues.filter(i => pattern.test(i.code)).length;
    const blocks = own.issues.filter(i => i.level !== "Wish").length;
    const metric = (name, value, bad = false) => h("div", { class: bad ? "worse" : "" }, h("dt", {}, tr(name)), h("dd", {}, value));
    const missing = base.courses.reduce((n,c) => n + Math.max(0, c.periods - lessons.filter(l => l.assignmentId === c.assignmentId).length), 0);
    const info = h("div", { class: "ss-note dr-info", role: "status" }, s.error || (picked ? describe(picked) : tr("Inspect")));
    function accept(next) {
      s.undo.push(s.current);
      if (s.undo.length > 50) s.undo.shift();
      s.redo = [];
      s.current = next;
      s.preview = null;
      s.pick = null;
    }
    async function send(mode, list = own.lessons, history) {
      if (s.busy || !can) return;
      s.busy = mode;
      app.reviewDirty = true;
      s.error = s.pick = null;
      const old = new Map([...app.panel.querySelectorAll("[data-pos]")].map(n => [n.dataset.pos,n.getBoundingClientRect()]));
      app.panel.inert = true;
      info.classList.add("dr-busy");
      info.textContent = mode === "regenerate" ? t("Job.Searching") : mode === "save" ? t("Job.Saving") : tr("Busy");
      try {
        const answer = await app.request("/plans/" + base.head.id + "/review/" + mode, { version: base.head.version, lessons: list });
        if (mode === "save") {
          app.plans.Timetable = answer;
          s.current = base;
          toast(t("Saved"));
        } else {
          const next = { ...base, ...answer };
          if (mode === "regenerate") s.preview = next;
          else if (history) {
            const other = history === s.undo ? s.redo : s.undo;
            other.push(s.current);
            s.current = history.pop() === base ? base : next;
          } else accept(next);
        }
      } catch (e) { s.error = e.message; toast(e.message, "warning"); }
      finally {
        app.panel.inert = false;
        s.busy = null;
        app.render();
        if (!s.error && !app.reduce.matches) {
          for (const n of app.panel.querySelectorAll("[data-pos]")) {
            const from = old.get(n.dataset.pos), to = n.getBoundingClientRect();
            if (from && (from.left !== to.left || from.top !== to.top))
              n.animate([{transform:"translate("+(from.left-to.left)+"px,"+(from.top-to.top)+"px)"},{transform:"none"}],{duration:230,easing:"ease-out"});
          }
          app.panel.querySelector(".dr-status")?.animate([{opacity:.55},{opacity:1}],{duration:240});
        }
      }
    }
    const reason = (l, slot) => {
      if (!week.open.includes(slot)) return t("Time.Closed");
      const c = course(l), swap = at(c.sectionId, slot);
      if (l.locked || fixed.has(key(l)) || swap && (swap.locked || fixed.has(key(swap)))) return tr("Locked");
      const unavailable = (teacher, time) => app.by.teachers.get(teacher)?.unavailable?.includes(time) || base.away?.some(x => x.teacherId === teacher && x.slots.includes(time));
      if (unavailable(c.teacherId,slot)) return tr("Unavailable")+" · "+app.name("teachers", c.teacherId);
      if (swap && unavailable(course(swap).teacherId,l.slot)) return tr("Unavailable")+" · "+app.name("teachers", course(swap).teacherId);
      const occupied = busy.get(c.teacherId + "/" + slot);
      if (occupied && occupied !== swap) return tr("Conflict") + " · " + describe(occupied);
      if (swap) {
        const back = busy.get(course(swap).teacherId + "/" + l.slot);
        if (back && back !== l) return tr("Conflict") + " · " + describe(back);
      }
      return "";
    };
    function move(l, slot) {
      if (slot === l.slot) { changeView("pick", null); return; }
      const why = reason(l, slot);
      if (why) { info.textContent = why; info.classList.add("dr-invalid"); return; }
      const swap = at(course(l).sectionId, slot);
      send("validate", lessons.map(item => item === l ? {...item,slot} : item === swap ? {...item,slot:l.slot} : item));
    }
    let drag;
    function paint(source) {
      for (const node of app.panel.querySelectorAll("[data-dest]")) {
        const slot = Number(node.dataset.dest);
        const active = source && source.slot !== slot;
        const why = active && reason(source, slot);
        node.classList.toggle("can", Boolean(active && !why));
        node.classList.toggle("cannot", Boolean(why));
        node.title = active ? why || tr(at(course(source).sectionId,slot) ? "Swap" : "Open") : node.getAttribute("aria-label");
      }
    }
    const occurrences = new Map();
    function cell(day, p) {
      const slot = day * 7 + p;
      const l = s.by === "teacher" ? busy.get(s.teacher + "/" + slot) : at(s.section, slot);
      const open = week.open.includes(slot);
      const name = l ? describe(l) : period(slot) + " · " + t(open ? "Time.Free" : "Time.Closed");
      const idx = l && (occurrences.get(l.assignmentId) || 0);
      if (l) occurrences.set(l.assignmentId, idx + 1);
      const node = h("button", { type:"button", class:"sp-cell" + (!l ? " sp-empty" : "") + (!open ? " closed" : "") +
        ((s.preview ? l && !s.current.lessons.some(x => key(x) === key(l)) : l && was && !was.has(key(l))) ? " moved" : ""),
        disabled: !l && !open, "data-dest":slot, "data-keep":"dest-"+slot, "data-pos":l && l.assignmentId+"-"+idx,
        "aria-pressed":String(!!l && picked === l), "aria-label":name, title:name,
        onclick: () => {
          if (edit && picked) move(picked, slot);
          else if (l) { s.pick = key(l); s.error = null; app.render(); }
        }
      }, h("strong", {}, l ? app.subjectOf(course(l).subjectId) : t(open ? "Time.Free" : "Time.Closed")),
        l && h("small", {}, s.by === "teacher" ? app.name("sections",course(l).sectionId) : app.name("teachers",course(l).teacherId)),
        l?.locked && h("span", {class:"ss-cell-lock"},icon("lock")));
      if (edit) {
        if (l && !l.locked && !fixed.has(key(l))) {
          node.draggable = true;
          node.ondragstart = e => { drag = l; e.dataTransfer.setData("text/plain",key(l)); paint(l); };
          node.ondragend = () => { drag = null; paint(picked); };
        }
        node.ondragover = e => {
          if (!drag) return;
          const why = reason(drag,slot);
          info.textContent = why || node.title;
          info.classList.toggle("dr-invalid", !!why);
          if (!why) e.preventDefault();
        };
        node.ondrop = e => { e.preventDefault(); if (drag) move(drag,slot); };
      }
      return node;
    }
    const days = (tag, fn) => week.days.map((name,d) => h(tag, {"data-day":d,class:s.day === d ? "on" : ""},fn(d)));
    function timetable() {
      if (s.by === "school") return h("div",{class:"dr-overview"},scope.map(c => {
        const all = lessons.filter(l => course(l).sectionId === c.id);
        return h("button",{type:"button",onclick:()=>{s.section=c.id;changeView("by","class");}},
          h("strong",{},c.name), h("span",{}, all.length+" "+tr("Place")),
          h("div",{},week.days.map((day,i)=>h("small",{},day+" · "+all.filter(l=>Math.floor(l.slot/7)===i).length))));
      }));
      return [h("div",{class:"o-seg ss-days"},week.days.map((day,i)=>h("button",{type:"button","aria-pressed":String(i===s.day),onclick:()=>{s.day=i;app.render();}},day))),
        h("div",{class:"sp-grid-wrap ss-grid"},h("table",{class:"sp-grid"},
          h("thead",{},h("tr",{},h("th",{},"#"),days("th",d=>week.days[d]))),
          h("tbody",{},Array.from({length:Math.max(...week.periodsPerDay)},(_,p)=>h("tr",{},h("th",{scope:"row"},p+1),days("td",d=>cell(d,p)))))))];
    }
    if (picked && edit) app.after = () => paint(picked);
    const delta = s.preview && lessons.filter(l => !s.current.lessons.some(x=>key(x)===key(l)));
    const modes = [["school",tr("School")],["class",t("Time.ByClass")],["teacher",t("Time.ByTeacher")]];
    return [
      h("section",{class:"o-card ss-card ss-stack dr-editor"},
        row(segments(modes,s.by,id=>changeView("by",id),tr("School")),
          s.by !== "teacher" && choose("grade",[{id:null,name:tr("All")},...grades],t("Needs.Grade")),
          s.by === "class" && choose("section",scope,t("Time.Class")),
          s.by === "teacher" && choose("teacher",teachers,t("Time.Teacher")), !app.reviewDirty && otherPlans()),
        h("dl",{class:"ss-quality dr-summary"},
          metric("Required",lessons.length+" / "+own.quality.required),metric("Missing",missing,missing),
          metric("Teacher",count(/^TeacherConflict/)),metric("Section",count(/^SectionConflict/)),
          metric("Load",count(/Week|TooMany|Full|Requirement|Capacity|TeacherDay/)),metric("Locks",lessons.filter(l=>l.locked).length),metric("Pending",changed)),
        row(h("strong",{class:"o-badge dr-status "+(blocks?"warning":"success")},tr(blocks?"Blocked":"Valid")+" · "+tr("Warn")+" "+(own.issues.length-blocks)),
          edit && [action("Undo",()=>send("validate",s.undo.at(-1).lessons,s.undo),!s.undo.length),
            action("Redo",()=>send("validate",s.redo.at(-1).lessons,s.redo),!s.redo.length),
            action("Regen",()=>send("regenerate"),!!app.job,"secondary sm ss-push"),
            action("Save",()=>send("save"),!dirty || !!blocks,"sm"),
            dirty && action("Reset",()=>{state=null;app.render();})]),
        s.preview && h("div",{class:"ss-stack dr-preview"},row(h("strong",{},tr("Review")),action("Reject",()=>{s.preview=null;s.pick=null;app.render();}),action("Accept",()=>{accept(s.preview);app.render();},false,"sm")),
          h("details",{},h("summary",{},delta.length?tr("Diff")+" · "+delta.length:tr("Same")),delta.map(l=>h("p",{},describe(l))))),
        row(info,picked && action("Close",()=>changeView("pick",null)),
          edit && picked && button(t(picked.locked?"Unlock":"Lock"),()=>send("validate",lessons.map(l=>l===picked?{...l,locked:!l.locked}:l)),"secondary sm","lock")),
        timetable()),
      own.issues.length>0 && h("div",{class:"o-card ss-card"},findings(own.issues,false)),
      !app.reviewDirty && publish(base)
    ];
  };
})();
