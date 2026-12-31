/* Assignments: the filter of the list, the dialog (AI draft and import from a lesson), the counter of a student's answers, and the marking of a teacher.
   The dialog is loaded when it opens, so its events are handled on the document. The server checks every value again. */
(function () {
  "use strict";
  const all = (root, selector) => [...root.querySelectorAll(selector)];

  // ---- The list -------------------------------------------------------------------------------------------------------------
  document.addEventListener("click", (event) => {
    const chip = event.target.closest("[data-aw-filter]");
    if (!chip) return;
    all(document, "[data-aw-filter]").forEach((other) => other.setAttribute("aria-pressed", String(other === chip)));
    all(document, "[data-aw-group]").forEach((group) => { group.hidden = chip.dataset.awFilter !== "" && group.dataset.awGroup !== chip.dataset.awFilter; });
  });
  // A lesson page sent the teacher here with the questions it picked. The address is cleaned, so a reload does not open the dialog again.
  const asked = document.querySelector("[data-aw-open]");
  if (asked) window.addEventListener("load", () => { history.replaceState(history.state, "", location.pathname); asked.click(); });

  // ---- The dialog -----------------------------------------------------------------------------------------------------------
  const formOf = (element) => element.closest?.("[data-aw-form]");
  const editorOf = (form) => form.querySelector("[data-qe]");

  const questionsOf = (form) => { try { return JSON.parse(form.querySelector("[data-qe-value]")?.value || "[]"); } catch { return []; } };
  const textOf = (element) => element.textContent.trim();
  const comma = () => (document.documentElement.lang === "ar" ? "، " : ", ");

  document.addEventListener("orbit:loaded", (event) => {
    const form = event.target.querySelector?.("[data-aw-form]");
    if (!form) return;
    if (editorOf(form)) window.QuestionEditor?.setup(editorOf(form));
    const ai = form.querySelector("[data-aw-choose=ai]");
    if (ai) ai.hidden = !window.ClassroomAi;
    sync(form);
  });

  // Manual, AI or import: only the controls of the chosen way are shown. The questions stay, whatever way they came from.
  function choose(form, mode) {
    form.dataset.awMode = mode;
    sync(form);
    form.querySelector(`[data-aw-panel][data-aw-only="${mode}"]`)?.scrollIntoView({ block: "nearest" });
  }

  // Shows what belongs to the state of the form, and writes the review. Called after every change.
  function sync(form) {
    const mode = form.dataset.awMode, questions = questionsOf(form), count = questions.length;
    all(form, "[data-aw-choose]").forEach((button) => button.setAttribute("aria-pressed", String(button.dataset.awChoose === mode)));
    all(form, "[data-aw-only]").forEach((part) => { part.hidden = part.dataset.awOnly !== mode; });
    const editor = form.querySelector("[data-aw-editor]"), ways = form.querySelector("[data-aw-ways]");
    if (editor) {
      editor.hidden = mode !== "manual" && count === 0;
      editor.querySelector("[data-aw-empty]").hidden = count > 0;
      const total = form.querySelector("[data-aw-total]");
      total.textContent = count; total.hidden = count === 0;
      form.querySelector("[data-aw-also]").hidden = count === 0;
      // A disabled fieldset sends nothing, which the server reads as "not accepted".
      ways.hidden = ways.disabled = count > 0 && !form.querySelector("[data-aw-other]").checked;
      form.querySelector("[data-aw-chosen]").textContent = all(form, "[data-aw-count]").filter((select) => select.value !== "0").map((select) => `${select.dataset.label}: ${select.value}`).join(" · ");
    }
    review(form, questions, ways);
  }

  function review(form, questions, ways) {
    const field = form.elements, names = editorOf(form)?.dataset;
    const show = (name, text, ltr = false) => {
      const place = form.querySelector(`[data-aw-show="${name}"]`);
      if (!place) return;
      const value = document.createElement("bdi");
      value.textContent = text || form.dataset.tNotSet;
      if (ltr && text) value.dir = "ltr";
      place.classList.toggle("is-missing", !text);
      place.replaceChildren(value);
    };
    const time = (value) => value.replaceAll("-", "/").replace("T", " ");
    const labels = (boxes) => boxes.filter((box) => box.checked).map((box) => textOf(box.closest("label")));
    const kinds = ["mcq", "tf", "short"].map((type) => [type, questions.filter((question) => question.type === type).length]).filter(([, number]) => number > 0);
    show("title", field.Title.value.trim());
    show("sections", labels(all(form, "[name=SectionIds]")).join(comma()));
    show("deadline", time(field.Deadline.value), true);
    show("score", field.MaximumScore.value, true);
    if (!names) return;
    show("questions", questions.length ? kinds.map(([type, number]) => `${names["t" + type[0].toUpperCase() + type.slice(1)]}: ${number}`).join(" · ") : "0");
    show("ways", [...(questions.length ? [textOf(document.getElementById("aw-part-questions").firstChild)] : []), ...(ways.disabled ? [] : labels(all(ways, "input")))].join(comma()));
    show("publish", field.PublishAt.value ? time(field.PublishAt.value) : form.dataset.tNow, Boolean(field.PublishAt.value));
  }

  // The rules that need more than one field. The shared form-validation.js shows each message beside its field; the server checks everything again.
  function check(form, operation) {
    const field = form.elements, text = form.dataset, sections = all(form, "[name=SectionIds]"), ways = form.querySelector("[data-aw-ways]");
    // The fields hold the local time of the school, so "now" is compared in the same zone as on the server.
    const now = new Intl.DateTimeFormat("sv-SE", { timeZone: "Asia/Amman", dateStyle: "short", timeStyle: "short" }).format(new Date()).replace(" ", "T");
    const publishAt = field.PublishAt?.value || "", due = field.Deadline.value;
    sections[0]?.setCustomValidity(sections.some((box) => box.checked) ? "" : text.mSections);
    field.Deadline.setCustomValidity(!due || operation !== "publish" ? "" : publishAt && due <= publishAt ? text.mOrder : due <= now ? text.mPast : "");
    if (!ways) return;
    field.PublishAt.setCustomValidity(publishAt && publishAt <= now ? text.mPublish : "");
    field.Instructions.setCustomValidity(field.Instructions.value.trim() || questionsOf(form).length ? "" : text.mText);
    field.AcceptsText.setCustomValidity(ways.disabled || field.AcceptsText.checked || field.AcceptsFiles.checked ? "" : text.mWay);
  }

  // The preview reads the form as it is now. Nothing is saved, and the editor stays open behind it.
  async function preview(form, button) {
    check(form, "preview");
    if (all(form, "[data-aw-part=info], [data-aw-part=questions]").some((part) => !window.OrbitValidation.validate(form, part))) return;
    const dialog = document.getElementById("assignment-preview");
    const fail = (message) => window.OrbitValidation.show(form, { "": [message || document.getElementById("assignment-editor").dataset.oFailed] });
    button.setAttribute("aria-busy", "true"); button.disabled = true;
    try {
      const response = await fetch(`/school-channels/${form.dataset.channel}/assignments/preview`, { method: "POST", body: new FormData(form), headers: { "X-Requested-With": "XMLHttpRequest", "X-Orbit-Validation": "fields" } });
      if (!response.ok || response.redirected) {
        if (!await window.OrbitValidation.response(form, response)) fail(response.status === 400 ? await response.text() : "");
        return;
      }
      dialog.innerHTML = await response.text();
      all(dialog, "[data-o-picker]").forEach(window.OrbitUI.setupPicker);
      countAnswers(dialog.querySelector("[data-aw-answer]"));
      button.disabled = false;
      window.OrbitUI.open(dialog, button);
    } catch { fail(); }
    finally { button.removeAttribute("aria-busy"); button.disabled = false; }
  }

  // Text is added below what the teacher already wrote. Nothing of theirs is replaced.
  function addText(field, text) {
    if (!text || field.value.includes(text)) return;
    field.value = (field.value.trim() ? field.value.trimEnd() + "\n\n" : "") + text;
    if (field.tagName === "TEXTAREA") field.rows = Math.min(10, Math.max(field.rows, field.value.split("\n").length + 1));
  }
  // The teacher reads the new questions from the first one.
  function addQuestions(form, questions) {
    const first = questionsOf(form).length;
    window.QuestionEditor.add(editorOf(form), questions);
    sync(form);
    editorOf(form).querySelector(`[data-qe-index="${first}"]`)?.scrollIntoView({ block: "start" });
  }
  // An activity is answered with a text or files, also when the assignment has questions.
  function acceptOther(form) {
    form.querySelector("[data-aw-other]").checked = true;
    sync(form);
  }

  async function generate(form, button) {
    const panel = button.closest("[data-aw-panel]"), state = panel.querySelector("[data-aw-state]"), setup = panel.querySelector("[data-aw-setup]");
    const count = (name) => Number(panel.querySelector(`[data-aw-count="${name}"]`).value);
    const input = { channelId: form.dataset.channel, topic: form.elements.Title.value.trim(), language: panel.querySelector("[data-aw-language]").value, wish: panel.querySelector("[data-aw-wish]").value.trim(),
      choice: count("choice"), trueFalse: count("trueFalse"), written: count("written"), activity: panel.querySelector("[data-aw-activity]").checked,
      unit: form.elements.TopicId?.value ? form.elements.TopicId.selectedOptions[0].textContent.trim() : "" };
    const total = input.choice + input.trueFalse + input.written;
    state.textContent = "";
    window.OrbitValidation.clear(form);
    if (input.topic.length < 3) { window.OrbitValidation.show(form, { Title: form.dataset.mTopic }); return; }
    if (total > 15 || total === 0 && !input.activity) { window.OrbitValidation.show(form, { "Ai.choice": total ? button.dataset.many : button.dataset.none }); return; }
    button.disabled = true;
    button.setAttribute("aria-busy", "true");
    try {
      const draft = await window.ClassroomAi.run("AssignmentDraft", input, (text) => { state.textContent = text; });
      addText(form.elements.Instructions, draft.instructions);
      if (input.activity) acceptOther(form);
      // The settings have done their work: they close, and the questions take their place.
      setup.open = false;
      setup.querySelector("summary").focus({ preventScroll: true });
      addQuestions(form, draft.questions);
      if (draft.rubric) { addText(form.elements.Rubric, draft.rubric); form.querySelector("[data-aw-more]").open = true; }
      state.textContent = button.dataset.done;
    } catch (error) { state.textContent = error.message; }
    finally { button.disabled = false; button.removeAttribute("aria-busy"); sync(form); }
  }

  // ---- Import from one of the teacher's lessons
  const lessons = new WeakMap();
  async function loadLesson(form, select) {
    const panel = select.closest("[data-aw-panel]"), picks = panel.querySelector("[data-aw-picks]"), add = panel.querySelector("[data-aw-add]"), state = panel.querySelector("[data-aw-state]");
    picks.replaceChildren(); add.hidden = true; state.textContent = "";
    const wanted = select.value;
    if (!wanted) return;
    picks.setAttribute("aria-busy", "true");
    try {
      const response = await fetch(`/school-channels/${form.dataset.channel}/assignments/lessons/${wanted}`, { headers: { Accept: "application/json" } });
      if (!response.ok) throw new Error();
      const lesson = await response.json();
      if (select.value !== wanted) return;
      lessons.set(form, lesson);
      const names = editorOf(form).dataset;
      const line = (kind, index, title, note) => {
        const label = document.createElement("label"), box = Object.assign(document.createElement("input"), { type: "checkbox", checked: true }), words = document.createElement("span");
        label.className = "o-check"; box.dataset.awPick = kind; box.value = index;
        words.dir = "auto"; words.append(title, Object.assign(document.createElement("small"), { textContent: note }));
        label.append(box, words);
        return label;
      };
      picks.append(...lesson.questions.map((question, i) => line("question", i, question.prompt, names["t" + question.type[0].toUpperCase() + question.type.slice(1)])),
        ...lesson.activities.map((activity, i) => line("activity", i, activity.title, activity.text.slice(0, 120))));
      add.hidden = picks.children.length === 0;
    } catch { state.textContent = panel.dataset.tFailed; }
    finally { picks.removeAttribute("aria-busy"); }
  }
  function addPicked(form, panel) {
    const lesson = lessons.get(form), state = panel.querySelector("[data-aw-state]");
    const picked = (kind) => all(panel, `[data-aw-pick="${kind}"]:checked`).map((box) => lesson[kind === "question" ? "questions" : "activities"][Number(box.value)]);
    const questions = picked("question"), activities = picked("activity");
    if (!questions.length && !activities.length) { state.textContent = panel.dataset.tNone; return; }
    if (!form.elements.Title.value.trim()) form.elements.Title.value = lesson.title.slice(0, 160);
    addQuestions(form, questions);
    activities.forEach((activity) => addText(form.elements.Instructions, activity.title + "\n" + activity.text));
    if (activities.length) acceptOther(form);
    sync(form);
    state.textContent = panel.dataset.tDone;
  }

  document.addEventListener("click", (event) => {
    const form = formOf(event.target);
    if (!form) return;
    const found = (selector) => event.target.closest(selector);
    if (found("[data-aw-choose]")) choose(form, found("[data-aw-choose]").dataset.awChoose);
    if (found("[data-aw-preview]")) preview(form, found("[data-aw-preview]"));
    if (found("[data-aw-generate]")) generate(form, found("[data-aw-generate]"));
    if (found("[data-aw-add]")) addPicked(form, found("[data-aw-panel]"));
    if (found("[data-aw-all]")) { const boxes = all(form, "[name=SectionIds]"), on = boxes.some((box) => !box.checked); boxes.forEach((box) => { box.checked = on; }); boxes[0].dispatchEvent(new Event("input", { bubbles: true })); }
    // A click on a submit button comes before the form is checked.
    if (found("button[name=Operation]")) check(form, found("button[name=Operation]").value);
    // "Now" and "Later" change the publish time without an event of their own.
    if (found("[data-cr-when]")) queueMicrotask(() => sync(form));
  });
  document.addEventListener("change", (event) => {
    const form = formOf(event.target);
    if (!form) return;
    if (event.target.matches("[data-aw-lesson]")) loadLesson(form, event.target);
    if (event.target.matches("[data-aw-other]") && event.target.checked) {
      // Asking for other answers without naming one means both.
      const ways = all(form, "[data-aw-ways] input");
      if (!ways.some((box) => box.checked)) ways.forEach((box) => { box.checked = true; });
    }
    // Text and files answer one question together, so a change of one also clears the message of the other.
    if (event.target.name === "AcceptsFiles") form.elements.AcceptsText.dispatchEvent(new Event("input", { bubbles: true }));
    sync(form);
  });
  for (const type of ["input", "qe:change"]) document.addEventListener(type, (event) => { const form = formOf(event.target); if (form) sync(form); });
  // Enter inside a tool must not send the whole assignment.
  document.addEventListener("keydown", (event) => {
    if (event.key === "Enter" && event.target.matches?.("[data-aw-panel] input")) event.preventDefault();
  });

  // ---- A student's answers ---------------------------------------------------------------------------------------------------
  function countAnswers(answer) {
    const line = answer?.querySelector("[data-aw-count-line]");
    if (!line) return;
    const count = () => {
      const done = all(answer, "[data-question]").filter((item) => item.querySelector("input:checked") || item.querySelector("textarea")?.value.trim()).length;
      line.textContent = line.dataset.awCountLine.replace("{0}", done).replace("{1}", line.dataset.total);
    };
    answer.addEventListener("input", count);
    count();
  }
  countAnswers(document.querySelector("[data-aw-answer]"));

  // ---- Marking ---------------------------------------------------------------------------------------------------------------
  const marking = document.querySelector("[data-aw-marking]"), suggest = document.querySelector("[data-aw-suggest]");
  if (!marking) return;
  const items = all(marking, ".aw-mark"), levelOf = (item) => item.querySelector("[data-aw-level][aria-pressed=true]")?.dataset.awLevel;
  let score = null;
  function total() {
    if (!suggest) return;
    const levels = items.map(levelOf), open = levels.filter((level) => level === undefined).length, use = suggest.querySelector("[data-aw-use]");
    score = open ? null : Math.round(100 * Number(suggest.dataset.max) * levels.reduce((sum, level) => sum + Number(level), 0) / levels.length) / 100;
    suggest.querySelector("[data-aw-suggested]").textContent = open ? suggest.dataset.tOpen.replace("{0}", open) : suggest.dataset.tScore.replace("{0}", score);
    use.disabled = open > 0;
  }
  marking.addEventListener("click", (event) => {
    const button = event.target.closest("[data-aw-level]");
    if (!button) return;
    all(button.parentElement, "[data-aw-level]").forEach((other) => other.setAttribute("aria-pressed", String(other === button)));
    total();
  });
  // The feedback names only the numbers of the questions, so it never gives an answer away. The teacher can change every word.
  suggest?.querySelector("[data-aw-use]").addEventListener("click", () => {
    const text = suggest.dataset, comma = document.documentElement.lang === "ar" ? "، " : ", ";
    const numbers = (level) => items.map((item, i) => (levelOf(item) === level ? i + 1 : 0)).filter(Boolean).join(comma);
    const lines = [text.fGood.replace("{0}", items.filter((item) => levelOf(item) === "1").length).replace("{1}", items.length)];
    if (numbers("0.5")) lines.push(text.fPart.replace("{0}", numbers("0.5")));
    if (numbers("0")) lines.push(text.fWrong.replace("{0}", numbers("0")));
    document.getElementById("evaluation-score").value = score;
    const feedback = document.getElementById("evaluation-feedback");
    if (!feedback.value.trim() || feedback.dataset.made === feedback.value) feedback.value = feedback.dataset.made = lines.join(" ");
    feedback.focus();
  });
  total();

  // The written answers are compared with the model answers on ORBIT's own computer. The result says how near they are, never whether they are right.
  const hints = marking.querySelector("[data-aw-hints]");
  if (hints && window.ClassroomAi) hints.hidden = false;
  hints?.addEventListener("click", async () => {
    const state = marking.querySelector("[data-aw-state]"), note = state.textContent;
    hints.disabled = true;
    try {
      const found = await window.ClassroomAi.run("AnswerReview", { submissionId: marking.dataset.submission }, (text) => { state.textContent = text; });
      for (const hint of found.answers) {
        const place = marking.querySelector(`[data-question="${CSS.escape(hint.id)}"] [data-aw-hint]`);
        if (!place) continue;
        place.textContent = marking.dataset["t" + hint.level[0].toUpperCase() + hint.level.slice(1)];
        place.hidden = false;
      }
      state.textContent = note;
    } catch (error) { state.textContent = error.message; hints.disabled = false; }
  });
})();
