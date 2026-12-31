/* Smart Timetable. Generate from existing assignments, then edit and publish a proposal. */
(() => {
  "use strict";
  const app = window.OrbitPlanning;
  if (!app) return;
  const { t, h, icon, button, iconButton, select, field, empty, segments, toast, request, run, PERIODS } = app;
  const view = { by: "class", section: null, teacher: null, compare: false, day: 0, picked: null, trouble: null };
  const plan = (kind) => app.plans[kind];
  const draft = (kind) => plan(kind)?.head.status === "Draft" && app.canEdit();
  const range = (from, to) => Array.from({ length: to - from + 1 }, (_, at) => from + at);

  /** Sends one change of a proposal and shows the answer. A refusal can name the periods that are in the way. */
  const change = (kind, action, body, control) => run(control, async () => {
    const now = plan(kind);
    try { app.show(await request(`/plans/${now.head.id}/${action}`, { version: now.head.version, ...body })); }
    catch (error) {
      if (error.issues?.length) { view.trouble = new Set(error.issues.map((issue) => issue.slot).filter((slot) => slot !== null && slot !== undefined)); app.render(); setTimeout(() => { view.trouble = null; app.render(); }, 2600); }
      throw error;
    }
  });
  /** Other open proposals of this kind. */
  function others(kind) {
    const rows = app.data.plans.filter((row) => row.kind === kind && row.id !== plan(kind)?.head.id);
    const when = new Intl.DateTimeFormat(document.documentElement.lang || undefined, { dateStyle: "medium", timeStyle: "short" });
    return rows.length > 0 && select([[null, t("Plan.Open")], ...rows.map((row) => [row.id, `${t(`Status.${row.status}`)} · ${when.format(new Date(/Z|[+]/.test(row.at) ? row.at : `${row.at}Z`))}`])], null, (id, control) => id && run(control, () => app.openPlan(id)), { class: "o-select ss-other", "aria-label": t("Plan.Open") });
  }
  const status = (own) => h("span", { class: `o-badge dot ${{ Applied: "success", Published: "success" }[own.head.status] ?? "info"}` }, t(`Status.${own.head.status}`));

  /** Elements with the same data-move key travel from their old place to the new one. */
  function animateFrom(before) {
    if (!before || app.reduce.matches) return;
    for (const node of app.panel.querySelectorAll("[data-move]")) {
      const [old, now] = [before.get(node.dataset.move), node.getBoundingClientRect()];
      if (!old || Math.abs(old.left - now.left) + Math.abs(old.top - now.top) < 2) continue;
      node.animate([{ transform: `translate(${old.left - now.left}px, ${old.top - now.top}px)`, zIndex: 2 }, { transform: "none", zIndex: 2 }], { duration: 300, easing: "cubic-bezier(.16,1,.3,1)" });
    }
  }
  const places = () => new Map([...app.panel.querySelectorAll("[data-move]")].map((node) => [node.dataset.move, node.getBoundingClientRect()]));

  let dragged = null;
  function dragSource(node, what, onstart) {
    node.addEventListener("dragstart", (event) => { dragged = what; event.dataTransfer.effectAllowed = "move"; event.dataTransfer.setData("text/plain", ""); node.classList.add("dragging"); onstart?.(); });
    node.addEventListener("dragend", () => { dragged = null; node.classList.remove("dragging"); app.panel.querySelectorAll(".can, .cannot, .is-over").forEach((other) => other.classList.remove("can", "cannot", "is-over")); });
  }
  function dropTarget(node, accepts, ondrop) {
    node.addEventListener("dragover", (event) => { if (!dragged || !accepts()) return; event.preventDefault(); node.classList.add("is-over"); });
    node.addEventListener("dragleave", () => node.classList.remove("is-over"));
    node.addEventListener("drop", (event) => { if (!dragged || !accepts()) return; event.preventDefault(); node.classList.remove("is-over"); ondrop(); });
  }

  /** What the server wrote about this result, from the result itself. It is only read: the button opens a text and nothing else. */
  function explain(result) {
    if (!result) return null;
    const list = (title, lines) => lines.length > 0 && [title && h("h4", {}, title), h("ul", {}, lines.map((line) => h("li", {}, line)))];
    const text = h("div", { class: "ss-explain ss-stack", role: "region", "aria-label": t("Smart.Help"), "data-kind": result.kind, hidden: true },
      h("h4", {}, result.title), list(null, result.facts), list(t("Smart.Steps"), result.steps), h("p", { class: "ss-note" }, t("Smart.Note")));
    const open = button(t("Smart.Help"), () => { text.hidden = !text.hidden; open.setAttribute("aria-expanded", String(!text.hidden)); }, "secondary sm", "info", { "aria-expanded": "false" });
    return h("div", { class: "ss-stack" }, h("div", { class: "ss-row" }, open), text);
  }

  /** The search ended without an answer. That is not a conflict, so it is not shown as one. */
  const searchLimit = (issues) => issues.some((issue) => issue.code === "SearchLimit");

  app.panels.timetable = () => {
    const sections = app.data.sections.map(s => s.id);
    const scope = new Set(sections);
    const assignments = app.data.assignments.filter(row => scope.has(row.sectionId));
    const ready = app.canEdit();
    const start = event => app.generate(event.currentTarget, { kind: "Timetable", mode: "Smart", sections, weeklyOnly: true });
    const metric = (label, value) => h("div", {}, h("dt", {}, t(label)), h("dd", {}, value));
    return [
      h("section", { class: "o-card ss-card ss-stack" },
        h("div", { class: "ss-row" }, h("h3", {}, t("Flow.Overview")),
          h("a", { class: "o-link ss-push", href: app.page.dataset.years + "/teachers" }, t("Flow.Teachers"))),
        h("dl", { class: "ss-quality" },
          metric("Flow.Classes", sections.length),
          metric("Flow.Subjects", new Set(assignments.map(row => row.subjectId)).size),
          metric("Flow.TeachersCount", new Set(assignments.map(row => row.teacherId)).size)),
        !assignments.length && h("p", { class: "o-alert warning" }, icon("alert"), t("Flow.NoAssignments") + " " + t("Flow.Check")),
        ready && h("p", { class: "ss-note" }, t("Flow.Draft")),
        searchLimit(app.blocked.Timetable) ? h("div", { class: "o-alert info", role: "status", "data-ss-limit": true }, icon("info"), h("div", {}, h("strong", {}, t("Job.SearchLimit")), h("p", {}, app.blocked.Timetable[0].text)))
          : app.blocked.Timetable.length > 0 && findings(app.blocked.Timetable, false),
        app.blocked.Timetable.length > 0 && explain(app.explained),
        h("div", { class: "ss-row" }, button(t("Flow.Back"), () => app.go("setup"), "secondary"),
          h("div", { class: "ss-row ss-push" },
            ready && button(t("Time.Generate"), start, "ss-generate", "calendar", { disabled: Boolean(app.job) })))),
      plan("Timetable") && h("div", { class: "ss-row" }, status(plan("Timetable")),
        button(t("Tab.Review"), () => app.go("review"), "secondary ss-push", "edit"))
    ];
  };

  app.panels.review = () => [(plan("Timetable") || app.data.saved.length > 0) && app.instruction(), reviewed()].flat();
  function reviewed() {
    const own = plan("Timetable");
    if (!own) return empty(t("Time.Empty"), t("Time.EmptyText"),
      app.canEdit() && button(t("Tab.Timetable"), () => app.go("timetable"), "", "calendar"),
      others("Timetable"), app.data.saved.length > 0 &&
        h("a", { class: "o-btn secondary", href: app.page.dataset.years + "/timetables" }, t("Flow.Saved")));
    if (own.weeklyOnly && own.head.status === "Draft")
      return [!app.reviewDirty && app.changes(own), app.reviewDraft(own, () => others("Timetable"), reviewTimetable, findings)].flat();
    if (view.planId !== own.head.id) {
      view.planId = own.head.id;
      view.picked = view.trouble = null;
      view.compare = false;
    }
    const known = own.sections.filter((id) => app.by.sections.has(id)).sort((a, b) => app.data.sections.findIndex((row) => row.id === a) - app.data.sections.findIndex((row) => row.id === b));
    if (!known.includes(view.section)) view.section = known[0];
    const teachers = [...new Set(own.courses.map((course) => course.teacherId))].sort((a, b) => app.name("teachers", a).localeCompare(app.name("teachers", b)));
    if (!teachers.includes(view.teacher)) view.teacher = teachers[0];
    const edit = draft("Timetable") && !view.compare;
    const before = places();
    app.after = () => { animateFrom(before); };
    const pick = view.by === "class" ? select(known.map((id) => [id, app.name("sections", id)]), view.section, (id) => { view.section = id; view.picked = null; app.render(); }, { "aria-label": t("Time.Class"), "data-keep": "time-section" }) :
      select(teachers.map((id) => [id, app.name("teachers", id)]), view.teacher, (id) => { view.teacher = id; view.picked = null; app.render(); }, { "aria-label": t("Time.Teacher"), "data-keep": "time-teacher" });
    pick.style.setProperty("inline-size", "auto");
    const locked = own.lessons.filter((lesson) => lesson.locked).length;
    return [
      h("div", { class: "o-card ss-card ss-stack" },
        h("div", { class: "ss-row" }, status(own), own.proven && h("span", { class: "o-badge" }, t("Time.Best")),
          segments([["class", t("Time.ByClass")], ["teacher", t("Time.ByTeacher")]], view.by, (by) => { view.by = by; view.picked = null; app.render(); }, t("Time.ByClass")), pick,
          h("div", { class: "ss-row ss-push" }, own.before.length > 0 && h("button", { type: "button", class: "o-chip", "data-keep": "compare", "aria-pressed": String(view.compare), onclick: () => { view.compare = !view.compare; view.picked = null; app.render(); } }, t("Time.Compare")),
            edit && button(t(locked ? "Time.UnlockAll" : "Time.LockAll"), (event) => change("Timetable", "lock", { locked: !locked }, event.currentTarget), "secondary sm", "lock"),
            others("Timetable"))),
        edit && h("p", { class: "ss-note", role: "status" }, view.picked ? t("Time.Picked", app.subjectOf(courseOf(own, view.picked.assignmentId)?.subjectId)) : t("Time.MoveHint")),
        h("div", { class: "o-seg ss-days", role: "group", "aria-label": t("Rules.Days") }, app.data.week.days.map((name, day) => h("button", { type: "button", "aria-pressed": String(day === view.day), onclick: () => { view.day = day; app.render(); } }, name))),
        view.compare ? h("div", { class: "ss-two" }, h("div", { class: "ss-stack" }, h("h3", {}, t("Time.Before")), grid(own, own.before, false, own.lessons)), h("div", { class: "ss-stack" }, h("h3", {}, t("Time.After")), grid(own, own.lessons, false))) : grid(own, own.lessons, edit),
        edit && view.by === "class" && tray(own)),
      own.issues.length > 0 && h("section", { class: "o-card ss-card ss-stack" },
        h("h3", {}, t("Flow.Issues")), findings(own.issues, true)),
      reviewTimetable(own),
      h("div", { class: "ss-row" }, button(t("Flow.Back"), () => app.go("timetable"), "secondary"))
    ];
  };

  const courseOf = (own, id) => own.courses.find((course) => course.assignmentId === id);
  const key = (lesson) => `${lesson.assignmentId} ${lesson.slot}`;

  function quality(own) {
    const [now, old] = [own.quality, own.qualityBefore];
    const better = { placed: 1 };   // in all other figures less is better
    return h("dl", { class: "ss-quality" }, ["placed", "teacherGaps", "classGaps"].map((name) => {
      const difference = old ? (now[name] - old[name]) * (better[name] ?? -1) : 0;
      return h("div", { class: difference > 0 ? "better" : difference < 0 ? "worse" : "" }, h("dt", {}, t(`Quality.${name[0].toUpperCase()}${name.slice(1)}`)),
        h("dd", {}, name === "placed" ? `${now.placed}/${now.required}` : now[name], difference !== 0 && h("s", {}, h("span", { class: "o-sr-only" }, `${t("Time.Before")} `), old[name])));
    }));
  }

  function grid(own, lessons, edit, against = own.before) {
    const mine = lessons.map((lesson) => ({ lesson, course: courseOf(own, lesson.assignmentId) })).filter(({ course }) => course && (view.by === "class" ? course.sectionId === view.section : course.teacherId === view.teacher));
    const at = new Map();
    for (const row of mine) at.set(row.lesson.slot, [...(at.get(row.lesson.slot) ?? []), row]);
    const other = new Set(against.map(key));
    const open = new Set(app.data.week.open);
    const trouble = view.trouble ?? new Set(own.issues.filter((issue) => issue.level === "Conflict" && (view.by === "class" ? issue.sectionId === view.section : issue.teacherId === view.teacher)).map((issue) => issue.slot));
    const most = Math.max(...app.data.week.periodsPerDay);
    const cell = (day, period) => {
      const slot = app.slot(day, period);
      const [found] = at.get(slot) ?? [];
      if (!found && !open.has(slot)) return h("div", { class: "sp-cell sp-empty closed" }, h("strong", {}, t("Time.Closed")));
      const place = `${app.data.week.days[day]}, ${t("Week.Period", period)}`;
      const moving = view.picked;
      const put = () => { const { assignmentId, from } = moving ?? dragged; view.picked = null; change("Timetable", "move", { assignmentId, from: from ?? null, to: slot }); };
      const canPut = () => view.by === "class" || !found;
      if (!found) {
        const node = h(edit ? "button" : "div", { class: `sp-cell sp-empty ${trouble.has(slot) ? "trouble flash" : ""}`, type: edit ? "button" : null, "data-keep": `slot-${slot}`, "aria-label": edit ? `${place}: ${t("Time.Free")}` : null, onclick: edit ? () => moving && put() : null }, h("strong", {}, t("Time.Free")));
        if (edit) dropTarget(node, () => Boolean(dragged?.assignmentId), put);
        return node;
      }
      const { lesson, course } = found;
      const subject = app.subjectOf(course.subjectId);
      const second = view.by === "class" ? app.name("teachers", course.teacherId) : app.name("sections", course.sectionId);
      const isPicked = moving && moving.assignmentId === lesson.assignmentId && moving.from === slot;
      const difference = against.length > 0 && !other.has(key(lesson));
      const node = h(edit ? "button" : "div", {
        class: ["sp-cell", trouble.has(slot) && "trouble", view.trouble?.has(slot) && "flash", difference && (lessons === own.before ? "gone" : "moved")].filter(Boolean).join(" "),
        type: edit ? "button" : null, draggable: edit && !lesson.locked ? "true" : null, "aria-pressed": edit ? String(Boolean(isPicked)) : null, "data-keep": `slot-${slot}`, "data-move": lessons === own.lessons ? lessonKey(mine, lesson) : null,
        "aria-label": [place, subject, second, lesson.locked && t("Lock"), difference && t("Time.Moved")].filter(Boolean).join(", "),
        onclick: edit ? () => { if (isPicked) view.picked = null; else if (moving && canPut()) { put(); return; } else view.picked = { assignmentId: lesson.assignmentId, from: slot }; app.render(); } : null
      }, h("strong", {}, subject), h("small", {}, second), lesson.locked && h("span", { class: "ss-cell-lock" }, icon("lock")));
      if (edit) { dropTarget(node, () => dragged?.assignmentId && canPut() && !lesson.locked && !(dragged.assignmentId === lesson.assignmentId && dragged.from === slot), put); if (!lesson.locked) dragSource(node, { assignmentId: lesson.assignmentId, from: slot }); }
      return node;
    };
    const chosen = edit && view.picked && view.picked.from !== undefined && own.lessons.find((lesson) => lesson.assignmentId === view.picked.assignmentId && lesson.slot === view.picked.from);
    const rows = [];
    for (const period of range(1, most)) {
      rows.push(h("tr", {}, h("th", { scope: "row" }, period), app.data.week.days.map((_, day) => h("td", { "data-day": day, class: day === view.day ? "on" : "" }, cell(day, period)))));
      if (app.data.week.breakAfter === period && period < most) rows.push(h("tr", { class: "ss-break", "aria-hidden": "true" }, h("td", { colspan: 6 })));
    }
    return h("div", { class: "ss-stack" },
      chosen && h("div", { class: "ss-row" }, button(t(chosen.locked ? "Unlock" : "Lock"), (event) => { view.picked = null; change("Timetable", "lock", { assignmentId: chosen.assignmentId, slot: chosen.slot, locked: !chosen.locked }, event.currentTarget); }, "secondary sm", "lock"),
        !chosen.locked && button(t("Time.TakeOut"), (event) => { view.picked = null; change("Timetable", "move", { assignmentId: chosen.assignmentId, from: chosen.slot, to: null }, event.currentTarget); }, "secondary sm", "x")),
      h("div", { class: "sp-grid-wrap ss-grid" }, h("table", { class: "sp-grid" },
        h("thead", {}, h("tr", {}, h("th", {}, h("span", { class: "o-sr-only" }, t("Rules.Periods"))), app.data.week.days.map((name, day) => h("th", { scope: "col", "data-day": day, class: day === view.day ? "on" : "" }, name)))), h("tbody", {}, rows))));
  }
  /** Lessons of one subject are alike. The first stays the first, so a move shows one lesson travelling and not all of them. */
  function lessonKey(mine, lesson) {
    const before = app.previous?.lessons.filter((old) => old.assignmentId === lesson.assignmentId).map((old) => old.slot) ?? [];
    const now = mine.filter((row) => row.lesson.assignmentId === lesson.assignmentId).map((row) => row.lesson.slot);
    if (before.includes(lesson.slot) || !before.length) return key(lesson);
    const [left, added] = [before.filter((slot) => !now.includes(slot)), now.filter((slot) => !before.includes(slot))];
    const from = left[added.indexOf(lesson.slot)];
    return from === undefined ? key(lesson) : `${lesson.assignmentId} ${from}`;
  }

  function tray(own) {
    const waiting = own.courses.filter((course) => course.sectionId === view.section).map((course) => ({ course, left: course.periods - own.lessons.filter((lesson) => lesson.assignmentId === course.assignmentId).length })).filter(({ left }) => left > 0);
    return h("div", { class: "ss-stack" }, h("h3", {}, t("Time.Tray")), waiting.length === 0 ? h("p", { class: "ss-note" }, t("Time.TrayDone")) : h("div", { class: "ss-tray" }, waiting.map(({ course, left }) => {
      const picked = view.picked?.assignmentId === course.assignmentId && view.picked.from === undefined;
      const node = h("button", { type: "button", class: "tt-lesson", draggable: "true", "data-keep": `tray-${course.assignmentId}`, "aria-pressed": String(picked), onclick: () => { view.picked = picked ? null : { assignmentId: course.assignmentId }; app.render(); } },
        h("strong", {}, app.subjectOf(course.subjectId)), h("small", {}, app.name("teachers", course.teacherId)), h("span", { class: "tt-count o-num" }, left));
      dragSource(node, { assignmentId: course.assignmentId });
      return node;
    })));
  }
  document.addEventListener("keydown", (event) => { if (event.key === "Escape" && view.picked && app.tab === "review" && !document.querySelector("dialog[open]")) { view.picked = null; app.render(); } });

  // ---- Findings ------------------------------------------------------------------------------------------------------------------------------
  const levels = ["Conflict", "Incomplete", "Wish"];
  function findings(issues, canShow) {
    return levels.map((level) => {
      const own = issues.filter((issue) => issue.level === level);
      return own.length > 0 && h("div", { class: "ss-stack" }, h("h4", {}, `${t(`Issues.${level}`)} (${own.length})`), h("ul", { class: `ss-issues ${level}` }, own.slice(0, 40).map((issue) => h("li", {}, icon(level === "Wish" ? "info" : "alert"), h("span", {}, issue.text),
        canShow && (issue.sectionId || issue.teacherId) && button(t("Issues.Show"), () => show(issue), "ghost sm")))), own.length > 40 && h("p", { class: "ss-note" }, t("Issues.More", own.length - 40)));
    });
  }
  function show(issue) {
    view.compare = false;
    view.by = issue.sectionId ? "class" : "teacher";
    if (issue.sectionId) view.section = issue.sectionId; else view.teacher = issue.teacherId;
    if (Number.isInteger(issue.slot)) { view.day = Math.floor(issue.slot / PERIODS); view.trouble = new Set([issue.slot]); setTimeout(() => { view.trouble = null; app.render(); }, 2600); }
    app.render();
    app.panel.querySelector(".ss-grid")?.scrollIntoView({ block: "center", behavior: app.reduce.matches ? "auto" : "smooth" });
  }

  // ---- Review ------------------------------------------------------------------------------------------------------------------------------------
  const count = (own, level) => own.issues.filter((issue) => issue.level === level).length;
  function verdict(own) {
    if (own.head.status === "Published") return null;
    const [conflicts, missing] = [count(own, "Conflict"), count(own, "Incomplete")];
    return h("div", { class: `o-alert ${conflicts ? "danger" : missing ? "warning" : "success"}` }, icon(conflicts || missing ? "alert" : "check"),
      h("div", { class: "ss-row" }, h("span", {}, conflicts ? t("Review.Blocked", conflicts) : missing ? `${t("Issues.Incomplete")}: ${missing}` : t("Review.Ready"))));
  }
  const discard = (own) => app.canEdit() && own.head.status === "Draft" && button(t("Review.Discard"), async (event) => {
    const control = event.currentTarget;
    if (!await window.OrbitUI.confirm({ message: t("Review.DiscardAsk"), ok: t("Review.Discard"), tone: "danger" })) return;
    run(control, async () => { await request(`/plans/${own.head.id}/discard`, { version: own.head.version }); app.plans[own.head.kind] = null; await app.load(); toast(t("Review.Discarded"), "info"); });
  }, "ghost", "trash");

  /** Asks, sends the decision, and asks once more when the server names something that the manager must accept knowingly. */
  async function decide(control, own, action, ask, ok, done, body = {}) {
    if (!await window.OrbitUI.confirm({ title: ok, message: ask, ok })) return;
    const missing = count(own, "Incomplete");
    if (missing && !body.publish) {
      if (!await window.OrbitUI.confirm({ title: t("Review.Incomplete", missing), message: t("Review.IncompleteText"), ok: t("Review.ContinueAnyway") })) return;
      body = { ...body, acceptIncomplete: true };
    }
    const send = (extra) => request(`/plans/${own.head.id}/${action}`, { version: own.head.version, confirmed: true, ...body, ...extra });
    run(control, async () => {
      let answer;
      try { answer = await send({}); }
      catch (error) {
        if (error.code !== "ChangedByHand" || !await window.OrbitUI.confirm({ title: t("Review.Replace"), message: error.message, ok: t("Review.Replace"), tone: "danger" })) throw error;
        answer = await send({ replaceChanged: true });
      }
      app.plans[own.head.kind] = answer;
      await app.load();
      toast(done);
    });
  }

  function reviewTimetable(own) {
    const [conflicts, missing, size] = [count(own, "Conflict"), count(own, "Incomplete"), own.sections.length];
    const decidable = app.canEdit() && ["Draft", "Applied"].includes(own.head.status);
    return h("section", { class: "o-card ss-card ss-stack" }, h("div", { class: "ss-row" }, h("h3", {}, t("Review.Time")), status(own), h("span", { class: "ss-note" }, own.sections.slice(0, 8).map((id) => app.name("sections", id)).join(" · "), size > 8 && ` ${t("Issues.More", size - 8)}`)),
      verdict(own), quality(own),
      explain(own.explanation),
      decidable && !app.data.canPublish && h("p", { class: "ss-note" }, t("Review.OnlyActive")),
      decidable && conflicts === 0 && missing > 0 && h("p", { class: "ss-note" }, t("Review.CannotPublish", missing)),
      decidable && h("div", { class: "ss-row" }, discard(own), h("div", { class: "ss-row ss-push" },
        own.head.status === "Draft" && button(t("Review.Draft"), (event) => decide(event.currentTarget, own, "apply", t("Review.DraftAsk", size), t("Review.Draft"), t("Review.DraftDone")), "secondary", "check", { disabled: conflicts > 0 }),
        button(t("Review.Publish"), (event) => decide(event.currentTarget, own, "apply", t("Review.PublishAsk", size), t("Review.Publish"), t("Review.Published"), { publish: true }), "", "send", { disabled: conflicts > 0 || missing > 0 || !app.data.canPublish }))));
  }
})();
