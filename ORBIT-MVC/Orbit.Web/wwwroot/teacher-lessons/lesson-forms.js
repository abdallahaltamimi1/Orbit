/* Create Lesson pages (entry, Create Lesson Content, Prepare Lesson): behaviour of the two forms.
   - Fills the dependent curriculum lists (subject > grade > unit > lesson) from the JSON in #tl-catalog, which the server built from the real
     curriculum and the teacher's own teaching assignments. Nothing is hardcoded here.
   - The official unit and lesson are the default. When the official list has no match (or no entries) the teacher can type a unit and
     lesson title instead; those two boxes are only shown then. The server checks everything again.
   - Chips (duration, format, language) and the strategy switch, validation before handing off to the shared job tracker.
   The server validates everything again; this script only makes choosing easy. */
(function () {
  "use strict";
  var form = document.getElementById("tl-form");
  var catalogElement = document.getElementById("tl-catalog");
  if (!form || !catalogElement) return;

  var catalog = JSON.parse(catalogElement.textContent);
  var arabic = (document.documentElement.lang || "").toLowerCase().indexOf("ar") === 0;
  function text(row) { return arabic ? row.ar : row.en; }
  function $(id) { return document.getElementById(id); }

  // orbit-combo.js moves each select's id to its visible input (the select becomes "<id>-native"), so lists are found through that name.
  function list(id) { return document.getElementById(id + "-native") || document.getElementById(id); }
  var chooseText = list("tl-subject").options[0].textContent;   // "Choose"
  var assignment = list("tl-assignment"), subject = list("tl-subject"), grade = list("tl-grade"), unit = list("tl-unit"), lesson = list("tl-lesson");

  function refreshCombo(select) { if (window.OrbitCombo) window.OrbitCombo.refresh(select); }

  // Replaces the options of a list. "placeholder" is the first (empty) option and doubles as the combo's placeholder text.
  function setOptions(select, rows, keyOf, labelOf, placeholder) {
    select.textContent = "";
    var first = document.createElement("option");
    first.value = "";
    first.textContent = placeholder;
    select.appendChild(first);
    rows.forEach(function (row) {
      var option = document.createElement("option");
      option.value = keyOf(row);
      option.textContent = labelOf(row);
      select.appendChild(option);
    });
    select.value = "";
    refreshCombo(select);
  }

  function choose(select, value) {
    select.value = value;
    select.dispatchEvent(new Event("change", { bubbles: true }));
  }

  // One dependent list: shown disabled with a hint until its parent is chosen; chosen automatically when there is only one entry.
  function fillDependent(select, parentValue, rows, keyOf, labelOf, autoSelect) {
    var needText = select.getAttribute("data-need");
    var emptyText = select.getAttribute("data-o-combo-empty");
    setOptions(select, parentValue ? rows : [], keyOf, labelOf, !parentValue ? needText : rows.length === 0 ? emptyText : chooseText);
    select.disabled = !parentValue || rows.length === 0;
    refreshCombo(select);
    if (parentValue && autoSelect && rows.length === 1) choose(select, keyOf(rows[0]));
  }

  var CUSTOM = "__custom";
  var customBox = $("tl-custom"), customNote = $("tl-custom-note"), customUnitField = $("tl-custom-unit-field"), customLessonField = $("tl-custom-lesson-field");
  var customUnit = $("tl-custom-unit"), customLesson = $("tl-custom-lesson");
  var unitField = unit.closest(".o-field"), lessonField = lesson.closest(".o-field");

  // The unit list: official units, then (when a grade is chosen) the option to type one. A unit's semester is added to its name only
  // when the grade has units from more than one semester, so a single-semester book stays uncluttered.
  function unitRows(gradeId) { return catalog.units.filter(function (row) { return row.parent === gradeId; }); }
  function lessonRows(unitId) { return catalog.lessons.filter(function (row) { return row.parent === unitId; }); }
  function semesterName(code) { return unit.getAttribute("data-sem-" + String(code || "").toLowerCase()) || ""; }
  function unitLabel(rows) {
    var semesters = {};
    rows.forEach(function (row) { if (row.semester) semesters[row.semester] = true; });
    var several = Object.keys(semesters).length > 1;
    return function (row) { return text(row) + (several && row.semester ? " · " + semesterName(row.semester) : ""); };
  }

  function addCustomOption(select) {
    var option = document.createElement("option");
    option.value = CUSTOM;
    option.textContent = select.getAttribute("data-custom");
    select.appendChild(option);
    refreshCombo(select);
  }

  // Shows exactly the boxes that are needed: the official lists while they have entries, the typing boxes when they do not.
  function syncCustom() {
    var hasGrade = !!grade.value;
    var units = hasGrade ? unitRows(grade.value) : [];
    var noOfficialUnits = hasGrade && units.length === 0;
    var unitIsCustom = hasGrade && (noOfficialUnits || unit.value === CUSTOM);
    var officialUnit = hasGrade && !unitIsCustom && !!unit.value;
    var noOfficialLessons = officialUnit && lessonRows(unit.value).length === 0;
    var lessonIsCustom = unitIsCustom || noOfficialLessons || lesson.value === CUSTOM;

    unitField.hidden = noOfficialUnits;
    lessonField.hidden = unitIsCustom || noOfficialLessons;
    customUnitField.hidden = !unitIsCustom;
    customLessonField.hidden = !lessonIsCustom;
    customBox.hidden = !lessonIsCustom;
    unit.required = !noOfficialUnits;
    lesson.required = !(unitIsCustom || noOfficialLessons);
    if (lessonIsCustom) {
      var key = noOfficialUnits || noOfficialLessons ? "data-note-empty" : "data-note-pick";
      customNote.querySelector("span").textContent = customNote.getAttribute(key);
    }
    // A hidden official list never posts a stale choice.
    if (unitIsCustom && lesson.value) { lesson.value = ""; refreshCombo(lesson); }
  }

  function onSubject() {
    var code = subject.value;
    var rows = catalog.grades.filter(function (row) { return row.subject === code; });
    fillDependent(grade, code, rows, function (row) { return row.id; }, text, true);
    if (!grade.value) onGrade();
  }
  function onGrade() {
    var id = grade.value;
    var rows = unitRows(id);
    fillDependent(unit, id, rows, function (row) { return row.id; }, unitLabel(rows), true);
    if (id && rows.length > 0) addCustomOption(unit);
    if (!unit.value) onUnit();
    else syncCustom();
  }
  function onUnit() {
    var id = unit.value;
    var official = id && id !== CUSTOM;
    var rows = official ? lessonRows(id) : [];
    fillDependent(lesson, official ? id : "", rows, function (row) { return row.id; }, text, false);
    if (official && rows.length > 0) addCustomOption(lesson);
    syncCustom();
  }

  setOptions(subject, catalog.subjects, function (row) { return row.code; }, text, subject.options[0].textContent);
  subject.addEventListener("change", onSubject);
  grade.addEventListener("change", function () { clearError("tl-grade"); onGrade(); });
  unit.addEventListener("change", onUnit);
  lesson.addEventListener("change", function () { clearError("tl-lesson"); syncCustom(); });
  customLesson.addEventListener("input", function () { clearError("tl-custom-lesson"); });
  // A teacher with a single subject does not have to choose it.
  if (catalog.subjects.length === 1) choose(subject, catalog.subjects[0].code); else onSubject();

  // The teaching assignment (optional) fills subject and grade from the curriculum entry that matches it by catalog subject and grade
  // level. When only the subject matches the teacher chooses the grade; when nothing matches the teacher chooses both.
  // Hide only an exact match. Keep the real controls enabled so the same values post to MVC.
  var matched = $("tl-matched");
  function showAssignmentSummary() {
    if (!matched) return;
    var row = catalog.assignments.find(function (item) { return item.id === assignment.value; });
    var exact = row && row.gradeId && catalog.grades.find(function (item) {
      return item.id === row.gradeId && item.id === grade.value && item.subject === subject.value;
    });
    var compact = !!exact && $("tl-grade-error").hidden;
    subject.closest(".o-field").hidden = compact;
    grade.closest(".o-field").hidden = compact;
    matched.hidden = !compact;
    if (compact) matched.querySelector("span").textContent =
      subject.selectedOptions[0].textContent + " · " + grade.selectedOptions[0].textContent;
  }
  if (matched) {
    matched.querySelector("button").addEventListener("click", function () {
      matched.hidden = true;
      subject.closest(".o-field").hidden = false;
      grade.closest(".o-field").hidden = false;
      $("tl-subject").focus();
    });
  }
  if (assignment) {
    var note = $("tl-assignment-note");
    setOptions(assignment, catalog.assignments, function (row) { return row.id; }, function (row) { return row.label; }, assignment.options[0].textContent);
    assignment.addEventListener("change", function () {
      var row = catalog.assignments.filter(function (item) { return item.id === assignment.value; })[0];
      note.hidden = true;
      if (!row) return;
      var match = row.gradeId && catalog.grades.filter(function (item) { return item.id === row.gradeId; })[0];
      if (match) { choose(subject, match.subject); choose(grade, match.id); return; }
      if (row.subjectCode) {
        choose(subject, row.subjectCode);
        // The only grade the curriculum has may have been picked for the teacher; it is not the grade of this assignment, so clear it.
        if (grade.value) choose(grade, "");
      }
      note.textContent = row.subjectCode ? note.getAttribute("data-subject-only") : note.getAttribute("data-no-match");
      note.hidden = false;
    });
    assignment.addEventListener("change", showAssignmentSummary);
    // Only the preparation page works for a class. A new lesson starts without one, and the teacher may add it.
    if (matched && catalog.assignments.length === 1 && !assignment.getAttribute("data-selected"))
      choose(assignment, catalog.assignments[0].id);
  }

  // After a failed submission the choices come back from the server: select them again, top to bottom.
  var chosenLesson = lesson.getAttribute("data-selected");
  var chosenGrade = grade.getAttribute("data-selected");
  var chosenUnit = unit.getAttribute("data-selected");
  var typedLesson = (customLesson.value || "").trim(), typedUnit = (customUnit.value || "").trim();
  if (chosenLesson) {
    var lessonRow = catalog.lessons.filter(function (row) { return row.id === chosenLesson; })[0];
    var unitRow = lessonRow && catalog.units.filter(function (row) { return row.id === lessonRow.parent; })[0];
    var gradeRow = unitRow && catalog.grades.filter(function (row) { return row.id === unitRow.parent; })[0];
    if (gradeRow) {
      choose(subject, gradeRow.subject);
      choose(grade, gradeRow.id);
      choose(unit, unitRow.id);
      choose(lesson, lessonRow.id);
    }
  } else if (chosenGrade && (typedLesson || typedUnit)) {
    var customGrade = catalog.grades.filter(function (row) { return row.id === chosenGrade; })[0];
    if (customGrade) {
      choose(subject, customGrade.subject);
      choose(grade, customGrade.id);
      var officialUnit = chosenUnit && catalog.units.filter(function (row) { return row.id === chosenUnit; })[0];
      if (officialUnit) choose(unit, officialUnit.id); else if (unitRows(customGrade.id).length > 0) choose(unit, CUSTOM);
      if (lesson.querySelector('option[value="' + CUSTOM + '"]')) choose(lesson, CUSTOM);
    }
  }
  if (assignment && assignment.getAttribute("data-selected")) {
    assignment.value = assignment.getAttribute("data-selected");
    refreshCombo(assignment);
  }
  syncCustom();
  showAssignmentSummary();

  // ---- Chips: one value per group, kept in a hidden input -------------------------------------------------
  var duration = $("tl-duration"), customWrap = $("tl-custom-wrap"), customInput = $("tl-custom-minutes");
  document.querySelectorAll("[data-tl-chips]").forEach(function (group) {
    var kind = group.getAttribute("data-tl-chips");
    group.addEventListener("click", function (event) {
      var chip = event.target.closest(".o-chip");
      if (!chip || !group.contains(chip)) return;
      group.querySelectorAll(".o-chip").forEach(function (other) { other.setAttribute("aria-pressed", other === chip ? "true" : "false"); });
      var value = chip.getAttribute("data-value");
      if (kind === "duration") {
        var custom = value === "custom";
        customWrap.hidden = !custom;
        duration.value = custom ? customInput.value : value;
        clearError("tl-duration");
        if (custom) customInput.focus();
      } else if (kind === "format") {
        $("tl-format").value = value;
        $("tl-pdf-hint").hidden = value !== "pdf";
      } else if (kind === "language") {
        $("tl-language").value = value;
        showTemplateFor(value);
      }
    });
  });
  if (customInput) customInput.addEventListener("input", function () { duration.value = customInput.value; clearError("tl-duration"); });

  // Prepare Lesson (Phase 2C): each language has its own official template. Show the chosen language's template state and allow
  // generating only when that template is ready (the server checks this again).
  function showTemplateFor(language) {
    var blocks = document.querySelectorAll("[data-tl-template-lang]");
    if (!blocks.length) return;
    var ready = false;
    blocks.forEach(function (block) {
      var mine = block.getAttribute("data-tl-template-lang") === language;
      block.hidden = !mine;
      if (mine) ready = block.getAttribute("data-ready") === "true";
    });
    var submit = $("tl-submit");
    if (submit) submit.disabled = !ready || submit.getAttribute("data-tl-has-grades") !== "true";
  }

  // ---- Teaching strategy: ORBIT AI recommends, or the teacher chooses --------------------------------------
  var manual = $("tl-manual");
  document.querySelectorAll('input[name="StrategyMode"]').forEach(function (radio) {
    radio.addEventListener("change", function () {
      manual.hidden = form.querySelector('input[name="StrategyMode"]:checked').value !== "manual";
      var strategyError = $("tl-strategy-error");
      if (strategyError) strategyError.hidden = true;
    });
  });

  // ---- Validation: the same rules as the server, with the message next to the field -------------------------
  function showError(id, controlId) {
    var error = $(id + "-error");
    if (error) { error.textContent = error.getAttribute("data-message"); error.hidden = false; }
    var control = controlId && $(controlId);
    if (control) control.setAttribute("aria-invalid", "true");
  }
  function clearError(id) {
    var error = $(id + "-error");
    if (error) error.hidden = true;
    var control = $(id === "tl-duration" ? "tl-custom-minutes" : id);
    if (control) control.setAttribute("aria-invalid", "false");
  }

  form.addEventListener("submit", function (event) {
    var firstInvalid = null;
    if (!customLessonField.hidden) {
      // A typed lesson: a grade must be chosen and the title needs at least two characters.
      if (!grade.value) { showError("tl-grade", "tl-grade"); firstInvalid = $("tl-grade"); }
      if (customLesson.value.trim().length < 2) { showError("tl-custom-lesson", "tl-custom-lesson"); firstInvalid = firstInvalid || customLesson; }
    } else if (!lesson.value || lesson.value === CUSTOM) {
      showError("tl-lesson", "tl-lesson");
      // Focus the first list that still needs a choice (subject, grade, unit, then lesson).
      var firstEmpty = [subject, grade, unit, lesson].filter(function (select) { return !select.value && !select.disabled; })[0] || subject;
      firstInvalid = $(firstEmpty.id.replace(/-native$/, ""));
    }
    var minutes = parseInt(duration.value, 10);
    if (!(minutes >= 10 && minutes <= 240)) {
      showError("tl-duration", "tl-custom-minutes");
      customWrap.hidden = false;
      firstInvalid = firstInvalid || customInput;
    }
    var modeChecked = form.querySelector('input[name="StrategyMode"]:checked');
    if (modeChecked && modeChecked.value === "manual") {
      var anyPicked = form.querySelector('input[name="Strategies"]:checked') || ($("tl-custom-strategy").value || "").trim();
      if (!anyPicked) { showError("tl-strategy", null); firstInvalid = firstInvalid || form.querySelector('input[name="Strategies"]'); }
    }
    if (firstInvalid) {
      event.preventDefault();
      // On the Create page some fields are in a dialog: open it, so the field and its message are visible.
      var dialog = firstInvalid.closest("dialog");
      if (dialog && window.OrbitUI) window.OrbitUI.open(dialog);
      firstInvalid.focus();
      return;
    }
  });
})();
