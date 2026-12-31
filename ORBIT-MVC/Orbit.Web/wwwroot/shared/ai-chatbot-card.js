/* The card of an action in the ORBIT assistant: its details, what will happen, and the buttons that are possible now.
   - Every word and every choice comes from the server. This file draws them as text and sends back what was chosen; it decides nothing.
   - Known details are one line each with an Edit button. Only what is missing, wrong or being edited is a field, so the card stays short.
   - Confirm sends the revision that is on the screen. If anything changed on the server since, the card comes back instead of running.
   - What was typed is kept while the server answers, so quick typing is never lost. */
(() => {
  "use strict";
  const FEW = 4, SEARCH_FROM = 13, WAIT_MANY = 600, POLL = 3000, NEW_LINE = "\n";

  const make = (tag, className, text) => {
    const element = document.createElement(tag);
    if (className) element.className = className;
    if (text !== undefined && text !== null) element.textContent = text;
    return element;
  };
  const button = (className, text, action) => {
    const element = make("button", className, text);
    element.type = "button";
    element.addEventListener("click", action);
    return element;
  };
  const isOpen = (state) => state === "asking" || state === "ready" || state === "failed";

  /** Searchable lists are used only where a list is long; their files are loaded with the first one. */
  let comboFiles = null;
  function searchable(select) {
    comboFiles ??= new Promise((resolve) => {
      if (![...document.styleSheets].some((sheet) => sheet.href?.includes("/shared/orbit-combo.css"))) {
        const style = make("link");
        style.rel = "stylesheet"; style.href = "/shared/orbit-combo.css";
        document.head.append(style);
      }
      if (window.OrbitCombo) return resolve();
      const script = make("script");
      script.src = "/shared/orbit-combo.js";
      script.onload = resolve;
      document.head.append(script);
    });
    comboFiles.then(() => { if (select.isConnected) window.OrbitCombo?.enhance(select); });
  }

  /**
   * @param ui       the words of the assistant
   * @param request  (path, body) => the answer of the server; without a body it only reads. Throws an Error with a message to show.
   * @param upload   (file, plan id) => the same answer
   * @param links    (links) => an element with links that were checked, or null
   */
  window.OrbitActionCard = function OrbitActionCard({ ui, request, upload, links, changed }) {
    const element = make("section", "oc-card");
    let card = null, status = "", error = false, gone = false;
    let queued = {}, timer = 0, busy = false, drawing = false, poll = 0;
    const editing = new Set();
    const path = (end = "") => "/" + encodeURIComponent(card.id) + end;

    function show(data) {
      const step = card && card.id === data.action.id ? card.step : data.action.step;
      card = data.action;
      if (step !== card.step) { editing.clear(); queued = {}; }
      status = data.text ?? ""; error = card.state === "failed";
      draw();
      clearTimeout(poll);
      if (card.state === "running") poll = setTimeout(look, POLL);
    }

    async function look() {
      if (!element.isConnected) return;
      if (document.hidden) { poll = setTimeout(look, POLL); return; }
      try { take(await request(path())); }
      catch { poll = setTimeout(look, POLL * 2); }
    }

    /** A card that the server no longer has: everything that could be pressed goes away. */
    function take(data) {
      if (data?.action) return show(data);
      gone = true; status = ui.ActionExpired; error = true;
      draw();
    }

    async function run(work) {
      if (busy) return;
      busy = true;
      draw();
      let data;
      try { data = await work(); }
      catch (problem) { busy = false; status = problem.message || ui.NetworkError; error = true; return draw(); }
      busy = false;
      take(data);
      if (Object.keys(queued).length) send();
    }

    /* ---------- values ---------- */
    function change(name, value, wait = 0) {
      queued[name] = value;
      clearTimeout(timer);
      timer = setTimeout(send, wait);
      element.querySelector(".oc-confirm")?.setAttribute("disabled", "");
    }
    async function send() {
      clearTimeout(timer);
      if (busy || !Object.keys(queued).length) return;
      const values = queued;
      queued = {};
      busy = true;
      element.setAttribute("aria-busy", "true");
      try {
        const data = await request(path(), { values });
        busy = false;
        for (const name of Object.keys(values)) if (!data?.action?.fields.find((field) => field.name === name)?.problem) editing.delete(name);
        take(data);
      } catch (problem) {
        busy = false;
        queued = { ...values, ...queued };   // nothing typed is lost; the next change or Confirm sends it again
        status = problem.message || ui.NetworkError; error = true;
        draw();
        return;
      }
      if (Object.keys(queued).length) send();
    }
    const valueOf = (field) => queued[field.name] ?? field.value ?? "";

    /* ---------- one field ---------- */
    function control(field, id) {
      const value = valueOf(field);
      const describe = (input) => {
        input.id = id; input.name = field.name;
        if (field.problem || field.hint) input.setAttribute("aria-describedby", id + "-note");
        if (field.problem) input.setAttribute("aria-invalid", "true");
        if (field.required) input.setAttribute("aria-required", "true");
        return input;
      };
      if (field.kind === "file") {
        // The button of the browser speaks the language of the browser, so ORBIT shows its own.
        const box = make("div", "oc-file"), input = make("input");
        input.type = "file"; input.accept = ".xlsx"; input.hidden = true;
        input.addEventListener("change", () => { const file = input.files[0]; if (file) run(() => upload(file, card.id)); });
        box.append(describe(button("oc-attach-file", ui.Attach, () => input.click())), input);
        if (field.shown) box.append(make("span", "", field.shown));
        return box;
      }
      if (field.kind === "choice" || field.kind === "choices") {
        const many = field.kind === "choices";
        if (!field.options.length) return describe(Object.assign(make("p", "oc-waiting", ui.ChooseAbove), { tabIndex: -1 }));
        if (many || field.options.length <= FEW) {
          const chosen = new Set(value.split(NEW_LINE));
          const box = describe(make("div", "oc-options"));
          box.setAttribute("role", many ? "group" : "radiogroup");
          box.setAttribute("aria-labelledby", id + "-label");
          for (const option of field.options) {
            const label = make("label", "oc-option"), input = make("input");
            input.type = many ? "checkbox" : "radio"; input.name = id + "-option"; input.value = option.value; input.checked = chosen.has(option.value);
            input.addEventListener("change", () => change(field.name, [...box.querySelectorAll("input:checked")].map((one) => one.value).join(NEW_LINE), many ? WAIT_MANY : 0));
            label.append(input, make("bdi", "", option.label));
            box.append(label);
          }
          return box;
        }
        const select = describe(make("select", "o-select"));
        select.append(new Option(ui.Choose, ""));
        for (const option of field.options) select.append(new Option(option.label, option.value));
        select.value = field.options.some((option) => option.value === value) ? value : "";
        select.addEventListener("change", () => change(field.name, select.value));
        if (field.options.length >= SEARCH_FROM) { select.dataset.oCombo = ""; queueMicrotask(() => searchable(select)); }
        return select;
      }
      const input = describe(make(field.kind === "long" ? "textarea" : "input", field.kind === "long" ? "o-textarea" : "o-input"));
      if (field.kind === "long") input.rows = 3;
      else input.type = { email: "email", url: "url", number: "number", time: "datetime-local" }[field.kind] ?? "text";
      if (["email", "url", "number", "time"].includes(field.kind)) input.dir = "ltr"; else input.dir = "auto";
      if (field.max > 0 && ["text", "long"].includes(field.kind)) input.maxLength = field.max;
      input.autocomplete = "off";
      input.value = value;
      // Sent when the person leaves the field. A redraw also takes the field away, but that is not leaving it.
      input.addEventListener("blur", () => { if (!drawing && input.value !== valueOf(field)) change(field.name, input.value); });
      input.addEventListener("keydown", (event) => { if (event.key === "Enter" && field.kind !== "long" && !event.isComposing) { event.preventDefault(); input.blur(); } });
      return input;
    }

    function fieldBlock(field) {
      const id = `oc-f-${card.id.slice(0, 8)}-${field.name}`;
      const block = make("div", "oc-field");
      const label = make(field.kind === "choices" || field.kind === "choice" && field.options.length <= FEW ? "span" : "label", "oc-label", field.label);
      label.id = id + "-label";
      if (label.tagName === "LABEL") label.htmlFor = id;
      if (!field.required) label.append(" ", make("small", "", ui.Optional));
      block.append(label, control(field, id));
      if (field.problem || field.hint) {
        const note = make("p", field.problem ? "oc-field-note problem" : "oc-field-note", field.problem || field.hint);
        note.id = id + "-note";
        block.append(note);
      }
      return block;
    }

    function row(label, value, edit) {
      const line = make("div", "oc-line");
      line.append(make("dt", "", label));
      const text = make("dd");
      text.append(make("bdi", "", value));
      line.append(text);
      if (edit) line.append(edit);
      return line;
    }

    /* ---------- the whole card ---------- */
    function draw() {
      const active = element.contains(document.activeElement) ? document.activeElement : null;
      const focused = active && { name: active.closest(".oc-field")?.querySelector("[name]")?.name, id: active.id, value: active.value, start: active.selectionStart, end: active.selectionEnd, typing: active.matches("input:not([type=radio],[type=checkbox],[type=file],.o-combo-input), textarea") };
      const open = !gone && isOpen(card.state);
      element.dataset.state = gone ? "cancelled" : card.state;
      element.setAttribute("aria-busy", String(busy || card.state === "running"));
      const titleId = "oc-card-" + card.id.slice(0, 8);
      element.setAttribute("aria-labelledby", titleId);
      const parts = [];

      const head = make("header", "oc-card-head");
      const title = make("h3", "", card.title);
      title.id = titleId;
      title.tabIndex = -1;
      head.append(title);
      if (card.steps.length > 1) head.append(make("span", "oc-step", ui.StepOf.replace("{0}", card.step + 1).replace("{1}", card.steps.length)));
      parts.push(head);

      // What an earlier step of the same request did.
      const done = card.steps.filter((step, index) => step.state === "done" && index !== card.step);
      if (done.length) {
        const list = make("ul", "oc-steps");
        for (const step of done) {
          const item = make("li");
          item.append(make("strong", "", step.title), make("span", "", step.message ?? ""));
          extras(item, step);
          list.append(item);
        }
        parts.push(list);
      }

      const line = make("p", "oc-status" + (error ? " problem" : ""), busy && !open ? ui.Working : status);
      line.setAttribute("role", "status");
      parts.push(line);
      if (card.state === "running" && !gone) {
        const progress = make("progress", "oc-progress");
        progress.max = 100;
        if (card.progress > 0) progress.value = card.progress;
        progress.setAttribute("aria-label", ui.Working);
        parts.push(progress);
      }

      const isField = (field) => open && (field.kind === "file" || editing.has(field.name) || field.name in queued || field.problem || field.required && !field.shown);
      const asked = card.fields.filter(isField);
      const known = card.fields.filter((field) => !isField(field) && field.shown);
      const extra = open ? card.fields.filter((field) => !isField(field) && !field.shown) : [];
      if (known.length || card.facts.length) {
        const rows = make("dl", "oc-lines");
        for (const field of known) {
          const edit = open ? button("oc-edit", ui.Edit, () => { editing.add(field.name); draw(); focusField(field.name); }) : null;
          edit?.setAttribute("aria-label", ui.Edit + ": " + field.label);
          rows.append(row(field.label, field.shown, edit));
        }
        for (const fact of card.facts) rows.append(row(fact.label, fact.value));
        parts.push(rows);
      }
      if (asked.length) {
        const fields = make("div", "oc-fields");
        fields.append(...asked.map(fieldBlock));
        parts.push(fields);
      }
      if (extra.length) {
        const more = make("div", "oc-more");
        for (const field of extra) more.append(button("oc-add", "+ " + field.label, () => { editing.add(field.name); draw(); focusField(field.name); }));
        parts.push(more);
      }
      if (open) {
        // The problem that stops the card is already the status line.
        for (const problem of card.problems) if (problem !== status) parts.push(make("p", "oc-alert problem", problem));
        for (const notice of card.notices) parts.push(make("p", "oc-alert", notice));
        const more = links(card.links);
        if (more) parts.push(more);
      }
      const now = card.steps[card.step];
      if (now && !gone && (now.state === "done" || now.state === "failed")) { const box = make("div", "oc-result"); extras(box, now); if (box.childElementCount) parts.push(box); }

      if (open) {
        const actions = make("footer", "oc-card-actions");
        const confirm = button("oc-confirm", busy ? ui.Working : card.state === "failed" ? ui.Retry : card.confirm, () => {
          if (Object.keys(queued).length) return send();
          run(() => request(path("/confirm"), { revision: card.revision, step: card.step }));
        });
        // After a failed request the button sends the waiting details again.
        confirm.disabled = busy || (Object.keys(queued).length ? !error : card.state === "asking");
        const cancel = button("oc-cancel", ui.CancelAction, () => run(() => request(path("/cancel"), {})));
        cancel.disabled = busy;
        actions.append(confirm, cancel);
        parts.push(actions);
      }
      drawing = true;
      element.replaceChildren(...parts);
      drawing = false;

      // The person goes on where they were, with what they had typed.
      if (focused?.name) {
        const same = document.getElementById(focused.id) ?? element.querySelector(`[name="${CSS.escape(focused.name)}"]`);
        if (same && element.contains(same)) {
          if (focused.typing && "value" in same && same.value !== focused.value && same.type !== "file") { same.value = focused.value; }
          (same.matches(".oc-options") ? same.querySelector("input:checked") ?? same.querySelector("input") : same)?.focus({ preventScroll: true });
          if (focused.typing && focused.start !== null) try { same.setSelectionRange(focused.start, focused.end); } catch { /* not every field has a cursor */ }
        } else focusNext();
      } else if (active) focusNext();
      changed?.(element);
    }

    function extras(box, step) {
      if (step.once) {
        const once = make("div", "oc-once");
        if (step.once.text) once.append(make("bdi", "", step.once.text));
        if (typeof step.once.href === "string" && step.once.href.startsWith("/") && !step.once.href.startsWith("//")) {
          const file = make("a", "oc-confirm", step.once.label);
          file.href = step.once.href;
          file.setAttribute("download", "");
          once.append(file);
        }
        once.append(make("small", "", ui.OnlyHere));
        box.append(once);
      }
      const found = links(step.links);
      if (found) box.append(found);
    }

    const focusField = (name) => { const target = element.querySelector(`[name="${CSS.escape(name)}"]`); (target?.matches(".oc-options") ? target.querySelector("input") : target)?.focus(); };
    // The first missing detail, otherwise the title of the card. Never the confirm button: a second Enter must not confirm anything.
    function focusNext() {
      const next = element.querySelector(".oc-field [name]") ?? element.querySelector(".oc-card-head h3");
      (next?.matches(".oc-options") ? next.querySelector("input") : next)?.focus({ preventScroll: true });
    }

    return {
      element, show,
      get id() { return card?.id; },
      get open() { return !gone && card !== null && (isOpen(card.state) || card.state === "running"); },
      focus: focusNext,
      /** Another request took its place. What was finished stays readable. */
      close() { clearTimeout(poll); clearTimeout(timer); if (this.open) element.remove(); }
    };
  };
})();
