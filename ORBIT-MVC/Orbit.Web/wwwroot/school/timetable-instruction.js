/* Change a timetable by a sentence. The server reads it, checks it and makes a separate proposal; this file only asks and shows. */
(() => {
  "use strict";
  const app = window.OrbitPlanning;
  if (!app) return;
  const { t, h, icon, button, request } = app;
  // Survives a redraw: what is typed, and the last answer.
  const state = { text: "", busy: false, questions: [], refused: null, error: null };

  async function send() {
    const own = app.plans.Timetable, draft = own?.weeklyOnly && own.head.status === "Draft" ? own : null;
    if (state.busy || app.job || state.text.trim().length < 4) return;
    Object.assign(state, { busy: true, questions: [], refused: null, error: null });
    app.render();
    app.say(t("Ask.Reading"));
    try {
      const answer = await request("/adjust", { text: state.text.trim(), planId: draft?.head.id ?? null, version: draft?.head.version ?? null });
      state.busy = false;
      state.questions = answer.questions;
      if (answer.job) { app.follow(answer.job); app.render(); return; }
      app.render();
      app.say(t("Ask.Unclear"));
    } catch (error) {
      Object.assign(state, { busy: false, error: error.message });
      app.render();
    }
  }

  /** The end of a change that the solver worked on. The page stays here, because the current timetable is still the one that is shown. */
  app.adjusted = (job) => {
    if (job.state === "Done") state.text = "";
    else state.refused = job.explanation ?? { title: t(`Job.${job.state}`), facts: [], steps: [] };
  };

  app.instruction = () => {
    if (!app.canEdit()) return null;
    const on = app.data.ai, working = state.busy || app.job?.adjusts, blocked = !on || working || Boolean(app.job) || app.reviewDirty;
    const go = button(t("Ask.Send"), send, "", "send", { disabled: blocked || state.text.trim().length < 4, "data-keep": "ask-send" });
    const input = h("textarea", { id: "ss-ask", class: "o-input", rows: 2, maxlength: 600, placeholder: t("Ask.Placeholder"), disabled: blocked, "data-keep": "ask", "aria-describedby": "ss-ask-note",
      oninput: (event) => { state.text = event.target.value; go.disabled = blocked || state.text.trim().length < 4; },
      onkeydown: (event) => { if (event.key === "Enter" && !event.shiftKey && !event.isComposing) { event.preventDefault(); send(); } } });
    input.value = state.text;
    const lines = (rows) => rows.length > 0 && h("ul", {}, rows.map((row) => h("li", {}, row)));
    return h("section", { class: `o-card ss-card ss-stack ss-ask${working ? " is-busy" : ""}`, "aria-busy": String(Boolean(working)) },
      h("label", { for: "ss-ask" }, h("h3", {}, t("Ask.Title"))),
      input,
      h("div", { class: "ss-row" },
        working ? h("span", { class: "ss-ask-busy", role: "status" }, h("i"), h("i"), h("i"), h("span", {}, t(state.busy ? "Ask.Reading" : "Ask.Arranging")))
          : h("span", { id: "ss-ask-note", class: "ss-note" }, t(!on ? "Ask.Off" : app.reviewDirty ? "Ask.SaveFirst" : "Ask.Note")),
        h("span", { class: "ss-push" }, go)),
      state.error && h("div", { class: "o-alert warning", role: "alert" }, icon("alert"), h("span", {}, state.error)),
      state.questions.length > 0 && h("div", { class: "o-alert info", role: "status", "data-ask": "questions" }, icon("info"), h("div", {}, h("strong", {}, t("Ask.Unclear")), lines(state.questions))),
      state.refused && h("div", { class: "o-alert warning", role: "status", "data-ask": "refused" }, icon("alert"), h("div", {}, h("strong", {}, state.refused.title), lines([...state.refused.facts, ...state.refused.steps]))));
  };

  /** What a proposal from an instruction changes: the rule, the figures, and each lesson with its old and its new period. */
  app.changes = (own) => {
    if (!own.away?.length) return null;
    const key = (lesson) => `${lesson.assignmentId}/${lesson.slot}`;
    const [was, now] = [new Set(own.before.map(key)), new Set(own.lessons.map(key))];
    const courses = new Map(own.courses.map((course) => [course.assignmentId, course]));
    const left = new Map();
    for (const lesson of own.before) if (!now.has(key(lesson))) left.set(lesson.assignmentId, [...(left.get(lesson.assignmentId) ?? []), lesson]);
    const moved = own.lessons.filter((lesson) => !was.has(key(lesson)) && courses.has(lesson.assignmentId)).map((lesson) => ({ ...courses.get(lesson.assignmentId), from: left.get(lesson.assignmentId)?.shift()?.slot, to: lesson.slot }))
      .sort((a, b) => app.name("teachers", a.teacherId).localeCompare(app.name("teachers", b.teacherId)) || a.to - b.to);
    const at = (slot) => slot === undefined ? t("Ask.New") : `${app.data.week.days[Math.floor(slot / 7)]} · ${t("Week.Period", slot % 7 + 1)}`;
    const count = (name) => new Set(moved.map((row) => row[name])).size;
    const figure = (label, before, after) => h("div", {}, h("dt", {}, t(label)), h("dd", {}, before === undefined ? after : [h("span", { class: "ss-was" }, before), " ", h("span", { "aria-hidden": "true" }, "→"), " ", after]));
    const rows = (list) => list.map((row) => h("li", {}, h("span", {}, h("strong", {}, app.subjectOf(row.subjectId)), ` · ${app.name("sections", row.sectionId)} · ${app.name("teachers", row.teacherId)}`),
      h("span", { class: "ss-from-to" }, h("span", { class: "ss-was" }, at(row.from)), h("span", { "aria-hidden": "true" }, "→"), h("strong", {}, at(row.to)))));
    return h("section", { class: "o-card ss-card ss-stack", "data-changes": moved.length },
      h("h3", {}, t("Ask.Changes")),
      h("ul", { class: "ss-away" }, own.away.map((row) => h("li", {}, icon("lock"), h("span", {}, row.text)))),
      h("dl", { class: "ss-quality" }, figure("Ask.Moved", undefined, moved.length), figure("Ask.Classes", undefined, count("sectionId")),
        figure("Ask.Lessons", own.before.length, own.lessons.length), own.qualityBefore && figure("Ask.ClassGaps", own.qualityBefore.classGaps, own.quality.classGaps), own.qualityBefore && figure("Ask.TeacherGaps", own.qualityBefore.teacherGaps, own.quality.teacherGaps)),
      moved.length === 0 ? h("p", { class: "ss-note" }, t("Ask.Nothing")) : h("ul", { class: "ss-moves" }, rows(moved.slice(0, 10))),
      moved.length > 10 && h("details", {}, h("summary", {}, t("Issues.More", moved.length - 10)), h("ul", { class: "ss-moves" }, rows(moved.slice(10)))),
      h("p", { class: "ss-note" }, t("Ask.Kept")));
  };
})();
