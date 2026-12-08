/* Curriculum extraction review page.
   Draws the proposed units and lessons from the JSON in #cx-data and lets the admin edit titles and pages, add or remove rows and
   change their order. It only edits a copy: the server checks everything again when the draft is saved or published.
   Rows that already exist in the curriculum are shown read-only: an extraction never changes existing curriculum content. */
(function () {
  "use strict";
  var editor = document.getElementById("cx-editor");
  var dataElement = document.getElementById("cx-data");
  if (!editor || !dataElement) return;

  var state = JSON.parse(dataElement.textContent);
  var open = editor.getAttribute("data-cx-open") === "true";
  var arabicBook = (editor.getAttribute("data-cx-language") || "ar") === "ar";
  var text = function (name) { return editor.getAttribute("data-t-" + name) || ""; };

  function icon(name) {
    var template = document.getElementById("cx-icon-" + name);
    return template ? template.content.cloneNode(true) : document.createTextNode("");
  }

  function el(tag, className, attributes) {
    var node = document.createElement(tag);
    if (className) node.className = className;
    Object.keys(attributes || {}).forEach(function (key) { node.setAttribute(key, attributes[key]); });
    return node;
  }

  function newKey() { return Math.random().toString(36).slice(2, 14); }

  function toolButton(label, iconName, className, onClick, disabled) {
    var button = el("button", "o-iconbtn " + (className || ""), { type: "button", "aria-label": label, title: label });
    button.appendChild(icon(iconName));
    button.disabled = !!disabled;
    button.addEventListener("click", onClick);
    return button;
  }

  // A text box bound to one field of one row. Typing never redraws the page, so focus is never lost.
  function textBox(row, field, label, direction, max) {
    var input = el("input", "o-input", { type: "text", maxlength: String(max || 160), "aria-label": label, dir: direction });
    input.value = row[field] || "";
    input.placeholder = label;
    input.addEventListener("input", function () { row[field] = input.value; input.removeAttribute("aria-invalid"); });
    return input;
  }

  function pageBox(row, field, label) {
    var input = el("input", "o-input", { type: "number", min: "1", max: "9999", inputmode: "numeric", "aria-label": label, dir: "ltr" });
    input.value = row[field] == null ? "" : row[field];
    input.placeholder = label;
    input.addEventListener("input", function () {
      var value = parseInt(input.value, 10);
      row[field] = isNaN(value) ? null : value;
    });
    return input;
  }

  function move(list, index, offset) {
    var target = index + offset;
    if (target < 0 || target >= list.length) return;
    var item = list.splice(index, 1)[0];
    list.splice(target, 0, item);
    render();
  }

  function remove(list, index) { list.splice(index, 1); render(); }

  // The tools of one row: up, down, remove.
  function tools(list, index) {
    var box = el("div", "cx-tools");
    box.appendChild(toolButton(text("up"), "down", "cx-up", function () { move(list, index, -1); }, index === 0));
    box.appendChild(toolButton(text("down"), "down", "", function () { move(list, index, 1); }, index === list.length - 1));
    box.appendChild(toolButton(text("remove"), "trash", "", function () { remove(list, index); }));
    return box;
  }

  function titles(row) {
    var box = el("div", "cx-titles");
    // The language of the book comes first, because that is the title as it is printed.
    var fields = arabicBook ? [["titleAr", text("title-ar"), "rtl"], ["titleEn", text("title-en"), "ltr"]]
                            : [["titleEn", text("title-en"), "ltr"], ["titleAr", text("title-ar"), "rtl"]];
    fields.forEach(function (field) { box.appendChild(textBox(row, field[0], field[1], field[2])); });
    return box;
  }

  function pages(row) {
    var box = el("div", "cx-pages");
    box.appendChild(pageBox(row, "pageStart", text("page-start")));
    box.appendChild(pageBox(row, "pageEnd", text("page-end")));
    return box;
  }

  // A row that is already in the curriculum: shown, not editable.
  function fixed(row) {
    var box = el("div", "cx-fixed");
    var main = el("strong", "", { dir: "auto" });
    main.textContent = arabicBook ? row.titleAr : row.titleEn;
    box.appendChild(main);
    var note = el("small");
    note.textContent = text("existing");
    box.appendChild(note);
    return box;
  }

  function lessonRow(unit, index) {
    var lesson = unit.lessons[index];
    var item = el("li", "cx-row", { "data-key": lesson.key });
    if (open && !lesson.existingNodeId) {
      item.appendChild(titles(lesson));
      item.appendChild(pages(lesson));
      item.appendChild(tools(unit.lessons, index));
    } else {
      item.appendChild(fixed(lesson));
    }
    return item;
  }

  function addButton(label, onClick) {
    var button = el("button", "o-btn soft sm cx-add", { type: "button" });
    button.appendChild(icon("plus"));
    button.appendChild(document.createTextNode(label));
    button.addEventListener("click", onClick);
    return button;
  }

  function unitCard(index) {
    var unit = state.units[index];
    var card = el("section", "o-card cx-unit", { "data-key": unit.key });
    var head = el("div", "cx-row");
    var badge = el("span", "o-badge cx-kind");
    badge.textContent = text("unit") + " " + (index + 1);
    head.appendChild(badge);
    if (open && !unit.existingNodeId) {
      head.appendChild(titles(unit));
      head.appendChild(pages(unit));
      head.appendChild(tools(state.units, index));
    } else {
      head.appendChild(fixed(unit));
    }
    card.appendChild(head);

    if (unit.lessons.length === 0) {
      var none = el("p", "cx-empty");
      none.textContent = text("no-lessons");
      card.appendChild(none);
    } else {
      var list = el("ol", "cx-lessons", { "aria-label": text("lessons") });
      unit.lessons.forEach(function (_, lessonIndex) { list.appendChild(lessonRow(unit, lessonIndex)); });
      card.appendChild(list);
    }
    if (open) {
      card.appendChild(addButton(text("add-lesson"), function () {
        unit.lessons.push({ key: newKey(), titleAr: "", titleEn: "", pageStart: null, pageEnd: null, existingNodeId: null });
        render(unit.key + ":" + (unit.lessons.length - 1));
      }));
    }
    return card;
  }

  // Redraws the whole list. "focusKey" (unit key, or "unitKey:lessonIndex") puts the cursor in a row that was just added.
  function render(focusKey) {
    var templates = [].slice.call(editor.querySelectorAll("template"));
    editor.textContent = "";
    templates.forEach(function (template) { editor.appendChild(template); });
    state.units.forEach(function (_, index) { editor.appendChild(unitCard(index)); });
    if (open) {
      editor.appendChild(addButton(text("add-unit"), function () {
        state.units.push({ key: newKey(), titleAr: "", titleEn: "", pageStart: null, pageEnd: null, existingNodeId: null, lessons: [] });
        render(state.units[state.units.length - 1].key);
      }));
    }
    if (focusKey) {
      var parts = focusKey.split(":");
      var card = editor.querySelector('.cx-unit[data-key="' + parts[0] + '"]');
      var target = card && (parts.length > 1 ? card.querySelectorAll(".cx-lessons > li")[parseInt(parts[1], 10)] : card.querySelector(".cx-row"));
      var input = target && target.querySelector("input");
      if (input) input.focus();
    }
  }

  // ---- Saving: both forms get the current JSON just before they are sent ------------------------------------
  function firstProblem() {
    if (state.units.length === 0) return { message: text("need-units"), control: null };
    var bad = null;
    var all = [].slice.call(editor.querySelectorAll(".cx-row"));
    all.forEach(function (row) {
      var inputs = [].slice.call(row.querySelectorAll(".cx-titles input"));
      if (inputs.length === 0) return;
      // Both titles may stay empty only when the other one is filled (the server copies it), so one empty pair is the problem.
      if (!inputs[0].value.trim() && !inputs[1].value.trim()) {
        inputs[0].setAttribute("aria-invalid", "true");
        if (!bad) bad = inputs[0];
      }
    });
    return bad ? { message: text("need-title"), control: bad } : null;
  }

  [].slice.call(document.querySelectorAll("form[data-cx-form]")).forEach(function (form) {
    form.addEventListener("submit", function (event) {
      var problem = firstProblem();
      if (problem) {
        event.preventDefault();
        event.stopImmediatePropagation();
        if (window.OrbitUI && window.OrbitUI.toast) window.OrbitUI.toast(problem.message, { tone: "danger" });
        if (problem.control) problem.control.focus();
        return;
      }
      form.querySelector('input[name="draftJson"]').value = JSON.stringify(state);
    });
  });

  render();
})();
