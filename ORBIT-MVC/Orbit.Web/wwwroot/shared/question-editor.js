/* The question editor of videos and assignments (Views/Shared/Channel/_QuestionEditor.cshtml).
   The hidden field holds the questions as JSON: [{ id, type: "mcq" | "tf" | "short", prompt, options, answer, explanation }]. For multiple choice the
   answer is the number of the right option. Every change is written back to the field at once; the server checks the questions again.
   Other scripts use window.QuestionEditor.add(root, questions) to bring in questions from a lesson or an AI draft. */
(function () {
  "use strict";
  const state = new WeakMap();
  const make = (tag, className, props = {}) => Object.assign(document.createElement(tag), { className }, props);

  function setup(root) {
    if (state.has(root)) return;
    let questions = [];
    try { questions = JSON.parse(root.querySelector("[data-qe-value]").value || "[]"); } catch { /* an unreadable value starts empty */ }
    state.set(root, questions);
    draw(root);
  }

  function write(root) {
    const questions = state.get(root);
    root.querySelector("[data-qe-value]").value = questions.length ? JSON.stringify(questions) : "";
    root.querySelectorAll("[data-qe-add]").forEach((button) => { button.disabled = questions.length >= Number(root.dataset.max); });
    const count = root.closest("details")?.querySelector("[data-qe-count]");
    if (count) { count.textContent = questions.length; count.hidden = questions.length === 0; }
    root.dispatchEvent(new CustomEvent("qe:change", { bubbles: true, detail: { count: questions.length } }));
  }

  function icon(root, name) {
    const found = root.querySelector("[data-qe-icons]").content.querySelector(`[data-${name}] svg`);
    return found ? found.cloneNode(true) : document.createTextNode("");
  }
  function button(root, action, name, label, className = "o-iconbtn") {
    const made = make("button", className, { type: "button", title: label });
    made.setAttribute("aria-label", label); made.dataset.qeDo = action; made.append(icon(root, name));
    return made;
  }

  function draw(root) {
    const text = root.dataset, questions = state.get(root), list = root.querySelector("[data-qe-list]");
    list.replaceChildren(...questions.map((question, index) => {
      const item = make("li", "qe-item");
      item.dataset.qeIndex = index;
      const head = make("div", "qe-head");
      const type = make("span", "o-badge", { textContent: text["t" + question.type[0].toUpperCase() + question.type.slice(1)] });
      const up = button(root, "up", "up", text.tUp, "o-iconbtn qe-up"), down = button(root, "down", "up", text.tDown, "o-iconbtn qe-down");
      up.disabled = index === 0; down.disabled = index === questions.length - 1;
      head.append(make("span", "qe-number", { textContent: index + 1 }), type, make("span", "o-grow"), up, down, button(root, "remove", "trash", text.tRemove, "o-iconbtn qe-remove"));
      const prompt = make("textarea", "o-textarea", { value: question.prompt, rows: 2, maxLength: Number(text.maxPrompt), required: true, placeholder: text.tPrompt, dir: "auto" });
      prompt.dataset.requiredMessage = text.mPrompt;
      prompt.setAttribute("aria-label", `${text.tPrompt} ${index + 1}`); prompt.dataset.qeField = "prompt";
      item.append(head, prompt, answers(root, question, index));
      // An AI key that a second check did not confirm. The note goes away when the teacher decides the answer.
      if (question.doubt) { const note = make("p", "qe-doubt"); note.append(icon(root, "alert"), text.tDoubt); note.dataset.qeDoubt = ""; item.append(note); }
      if (question.explanation) item.append(make("p", "o-hint", { textContent: question.explanation, dir: "auto" }));
      return item;
    }));
    write(root);
  }

  function answers(root, question, index) {
    const text = root.dataset, name = `${root.id}-right-${index}`;
    const box = make("div", "qe-answers");
    const right = (value, label) => {
      const radio = make("input", "", { type: "radio", name, value, checked: question.answer === value, required: true });
      radio.dataset.qeField = "answer"; radio.dataset.requiredMessage = text.mRight; if (label) radio.setAttribute("aria-label", label);
      return radio;
    };
    if (question.type === "short") {
      const model = make("textarea", "o-textarea", { value: question.answer, rows: 2, maxLength: Number(text.maxAnswer), required: true, placeholder: text.tModel, dir: "auto" });
      model.setAttribute("aria-label", text.tModel); model.dataset.qeField = "answer"; model.dataset.requiredMessage = text.mModel;
      box.append(model);
    } else if (question.type === "tf") {
      box.classList.add("is-row");
      [["true", text.tTrue], ["false", text.tFalse]].forEach(([value, label]) => { const line = make("label", "qe-choice"); line.append(right(value), make("span", "", { textContent: label })); box.append(line); });
    } else {
      question.options.forEach((option, number) => {
        const line = make("div", "qe-option"), label = text.tOption.replace("{0}", number + 1);
        const field = make("input", "o-input", { type: "text", value: option, maxLength: Number(text.maxOption), required: true, placeholder: label, dir: "auto", autocomplete: "off" });
        field.setAttribute("aria-label", label); field.dataset.qeOption = number; field.dataset.requiredMessage = text.mOption;
        line.append(right(String(number + 1), `${text.tRight}: ${label}`), field);
        if (question.options.length > 2) { const remove = button(root, "option-remove", "x", text.tRemoveOption); remove.dataset.qeOption = number; line.append(remove); }
        box.append(line);
      });
      if (question.options.length < 4) { const more = button(root, "option-add", "plus", text.tAddOption, "o-btn ghost sm"); more.append(" " + text.tAddOption); box.append(more); }
    }
    return box;
  }

  function add(root, incoming) {
    setup(root);
    const questions = state.get(root), taken = new Set(questions.map((question) => question.id));
    let added = 0;
    for (const given of incoming) {
      if (questions.length >= Number(root.dataset.max)) break;
      if (given.type === "short" && root.dataset.written !== "true") continue;
      // The same question is not added twice, for example when a lesson is imported again.
      if (given.prompt && questions.some((question) => question.prompt.trim() === given.prompt.trim())) continue;
      let id = /^[A-Za-z0-9]{1,32}$/.test(given.id || "") && !taken.has(given.id) ? given.id : "";
      while (!id || taken.has(id)) id = "q" + Math.random().toString(36).slice(2, 10);
      taken.add(id);
      questions.push({ id, type: given.type, prompt: given.prompt || "", options: [...(given.options || [])], answer: given.answer || "", explanation: given.explanation || null, doubt: given.doubt === true });
      added++;
    }
    draw(root);
    return added;
  }

  const rootOf = (element) => element.closest?.("[data-qe]");
  document.addEventListener("input", (event) => {
    const root = rootOf(event.target);
    if (!root || !state.has(root)) return;
    const question = state.get(root)[Number(event.target.closest("[data-qe-index]")?.dataset.qeIndex)];
    if (!question) return;
    if (event.target.dataset.qeField === "answer") { question.doubt = false; event.target.closest("[data-qe-index]").querySelector("[data-qe-doubt]")?.remove(); }
    if (event.target.dataset.qeField) question[event.target.dataset.qeField] = event.target.value;
    else if (event.target.dataset.qeOption) question.options[Number(event.target.dataset.qeOption)] = event.target.value;
    write(root);
  });
  document.addEventListener("click", (event) => {
    const root = rootOf(event.target);
    if (!root) return;
    const adding = event.target.closest("[data-qe-add]");
    if (adding) {
      setup(root);
      add(root, [{ type: adding.dataset.qeAdd, options: adding.dataset.qeAdd === "mcq" ? ["", "", "", ""] : [] }]);
      root.querySelector("[data-qe-list] > li:last-child textarea")?.focus();
      return;
    }
    const doing = event.target.closest("[data-qe-do]");
    if (!doing) return;
    const questions = state.get(root), index = Number(doing.closest("[data-qe-index]").dataset.qeIndex), question = questions[index];
    if (doing.dataset.qeDo === "remove") questions.splice(index, 1);
    if (doing.dataset.qeDo === "up") questions.splice(index - 1, 0, questions.splice(index, 1)[0]);
    if (doing.dataset.qeDo === "down") questions.splice(index + 1, 0, questions.splice(index, 1)[0]);
    if (doing.dataset.qeDo === "option-add") question.options.push("");
    if (doing.dataset.qeDo === "option-remove") {
      const gone = Number(doing.dataset.qeOption), right = Number(question.answer) - 1;
      question.options.splice(gone, 1);
      question.answer = right === gone || !question.answer ? "" : String(right > gone ? right : right + 1);
    }
    draw(root);
    (root.querySelectorAll("[data-qe-index]")[Math.min(index, questions.length - 1)]?.querySelector("textarea") || root.querySelector("[data-qe-add]"))?.focus();
  });
  // A field that is not complete may be in a closed section, where the browser cannot show its message.
  document.addEventListener("invalid", (event) => { const fold = event.target.closest?.("details:not([open])"); if (fold) fold.open = true; }, true);

  const prepare = (from) => from.querySelectorAll("[data-qe]").forEach(setup);
  document.addEventListener("orbit:loaded", (event) => prepare(event.target));
  window.QuestionEditor = { setup, add };
  if (document.readyState === "loading") document.addEventListener("DOMContentLoaded", () => prepare(document)); else prepare(document);
})();
